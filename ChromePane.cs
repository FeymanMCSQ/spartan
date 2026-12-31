using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Spartan;

// Owns one Chrome browser process on Spartan's dedicated ChatGPT profile and
// hosts up to two independent ChatGPT app windows sharing that sign-in session.
// Two anonymous inherited handles carry CDP commands and events; no TCP port opens.
internal sealed class ChromeHost(string root, Session? activeSession = null) : IDisposable
{
    public const string Home = "https://chatgpt.com/";
    string Profile => Path.Combine(root, "ChatGPT");
    internal static string Browser => new[]{Environment.SpecialFolder.ProgramFiles,Environment.SpecialFolder.ProgramFilesX86,
        Environment.SpecialFolder.LocalApplicationData}.Select(d=>Path.Combine(Environment.GetFolderPath(d),
        @"Google\Chrome\Application\chrome.exe")).FirstOrDefault(File.Exists)
        ?? throw new FileNotFoundException("Install Google Chrome to use ChatGPT.");
    string Flags=>$"--user-data-dir=\"{Profile}\" --no-first-run --no-default-browser-check --disable-background-mode";
    public Process Login(){
        Directory.CreateDirectory(Profile);
        return Native.Spawn($"{Flags} --new-window {Home}",exe:Browser);
    }

    static readonly object launch=new();
    readonly SemaphoreSlim gate=new(1,1);
    readonly ConcurrentDictionary<int,TaskCompletionSource<JsonElement>> pending=new();
    readonly ConcurrentDictionary<string,ChromePane> sessions=new();
    readonly ConcurrentDictionary<string,byte> knownTargets=new();
    readonly ConcurrentDictionary<IntPtr,byte> claimedWindows=new();
    AnonymousPipeServerStream? send,receive;
    Mutex? hostedClaim;
    TaskCompletionSource<(string targetId,string sessionId,bool waiting)>? awaitingTarget;
    int counter;
    volatile bool disposed;
    public Process? Process {get;private set;}
    public bool Running=>!disposed && Process is {HasExited:false};
    public event Action? Closed;
    internal string Root=>root;
    internal Session? ActiveSession=>activeSession;

    internal async Task<JsonElement> Send(string method,object? args=null,string? sessionId=null){
        ObjectDisposedException.ThrowIf(disposed,this);
        var pipe=send??throw new IOException("Chrome is not running.");
        int id=Interlocked.Increment(ref counter);
        var reply=new TaskCompletionSource<JsonElement>(TaskCreationOptions.RunContinuationsAsynchronously);
        pending[id]=reply;
        try{
            var payload=new Dictionary<string,object?>{{"id",id},{"method",method},{"params",args??new{}}};
            if(sessionId!=null)payload["sessionId"]=sessionId;
            var bytes=Encoding.UTF8.GetBytes(JsonSerializer.Serialize(payload)+"\0");
            await Task.Run(()=>{lock(pipe)pipe.Write(bytes);}).WaitAsync(TimeSpan.FromSeconds(6));
            return await reply.Task.WaitAsync(TimeSpan.FromSeconds(method is "Runtime.evaluate" or "Page.navigate"?30:12));
        }catch(TimeoutException ex){
            throw new TimeoutException($"Chrome did not respond to {method}.",ex);
        }finally{pending.TryRemove(id,out _);}
    }

    void Listen(AnonymousPipeServerStream pipe){
        try{
            var data=new byte[65536];
            using var message=new MemoryStream();
            while(!disposed){
                int n=pipe.Read(data,0,data.Length);
                if(n==0)break;
                for(int pos=0;pos<n;){
                    int end=Array.IndexOf(data,(byte)0,pos,n-pos);
                    if(end<0){message.Write(data,pos,n-pos);break;}
                    message.Write(data,pos,end-pos);
                    var bytes=message.GetBuffer().AsMemory(0,(int)message.Length);
                    // Avoid parsing unrelated page logs and exception stacks.
                    if(bytes.Span.StartsWith("{\"method\":\"Runtime.consoleAPICalled\""u8) ||
                       bytes.Span.StartsWith("{\"method\":\"Runtime.exceptionThrown\""u8)){
                        message.SetLength(0);pos=end+1;continue;
                    }
                    using var json=JsonDocument.Parse(bytes);
                    var packet=json.RootElement;
                    if(packet.TryGetProperty("id",out var id)){
                        if(pending.TryGetValue(id.GetInt32(),out var wait)){
                            if(packet.TryGetProperty("result",out var result))wait.TrySetResult(result.Clone());
                            else wait.TrySetException(new IOException(packet.GetProperty("error").GetProperty("message").GetString()));
                        }
                    }else if(packet.TryGetProperty("method",out var name)){
                        var sid=packet.TryGetProperty("sessionId",out var s)?s.GetString():null;
                        Handle(name.GetString(),sid,packet.GetProperty("params").Clone());
                    }
                    message.SetLength(0);pos=end+1;
                }
            }
        }catch(Exception e){if(!disposed)Program.Log(e);}
        finally{
            awaitingTarget?.TrySetException(new IOException("Chrome closed before opening the second tab."));
            foreach(var p in pending.Values)p.TrySetException(new IOException("Chrome closed. Close any remaining Spartan sign-in windows and retry."));
            if(!disposed){
                Closed?.Invoke();
                foreach(var pane in sessions.Values)pane.NotifyClosed();
            }
        }
    }

    async void Handle(string? method,string? sessionId,JsonElement args){
        try{
            if(method=="Target.attachedToTarget"){
                var info=args.GetProperty("targetInfo");
                var id=info.GetProperty("targetId").GetString()!;
                var attachedSession=args.GetProperty("sessionId").GetString()!;
                bool waiting=args.TryGetProperty("waitingForDebugger",out var w) && w.GetBoolean();
                var waiter=Volatile.Read(ref awaitingTarget);
                if(waiter!=null && !knownTargets.ContainsKey(id) &&
                   Interlocked.CompareExchange(ref awaitingTarget,null,waiter)==waiter){
                    knownTargets[id]=0;
                    waiter.TrySetResult((id,attachedSession,waiting));
                    return;
                }
                if(!knownTargets.ContainsKey(id)){
                    await Send("Target.closeTarget",new{targetId=id});
                }else if(waiting){
                    await Send("Runtime.runIfWaitingForDebugger",new{},attachedSession);
                }
                return;
            }
            if(sessionId!=null && sessions.TryGetValue(sessionId,out var pane)){
                pane.HandleEvent(method,args);
            }
        }catch(Exception e){if(Running)Program.Log(e);}
    }

    IntPtr FindNewWindow(int pid){
        IntPtr found=0;
        var desktop=Native.CurrentDesktop();
        Native.EnumDesktopWindows(desktop,(hwnd,_)=>{
            if(claimedWindows.ContainsKey(hwnd) || !Native.IsWindowVisible(hwnd) || Native.GetParent(hwnd)!=0)return true;
            Native.GetWindowThreadProcessId(hwnd,out int owner);
            if(owner!=pid)return true;
            if(!Native.ClassName(hwnd).StartsWith("Chrome_WidgetWin_",StringComparison.Ordinal))return true;
            found=hwnd;
            return false;
        },0);
        return found;
    }

    internal async Task<(string targetId,string sessionId,IntPtr hwnd)> OpenWindow(ChromePane pane,Func<string,Task> configureSession){
        await gate.WaitAsync();
        try{
            ObjectDisposedException.ThrowIf(disposed,this);
            Directory.CreateDirectory(Profile);
            string targetId,sessionId;
            bool waiting=false;
            if(!Running){
                send=new(PipeDirection.Out,HandleInheritability.Inheritable);
                receive=new(PipeDirection.In,HandleInheritability.Inheritable);
                string fixtureFlags="";
#if DEBUG
                if(root==Checks.IsolatedRoot && File.Exists(Path.Combine(root,"input.test")))
                    fixtureFlags="--use-fake-device-for-media-stream --use-fake-ui-for-media-stream ";
#endif
                lock(launch){
                    string pipes=send.GetClientHandleAsString()+","+receive.GetClientHandleAsString();
                    string options=fixtureFlags+"--disable-background-timer-throttling --disable-backgrounding-occluded-windows --disable-renderer-backgrounding "+
                        "--disable-features=CalculateNativeWinOcclusion,IntensiveWakeUpThrottling,UseEcoQoSForBackgroundProcess "+
                        "--disable-extensions --disable-session-crashed-bubble --window-size=1000,800 --app=about:blank";
                    Process=Native.Spawn($"{Flags} --remote-debugging-pipe --remote-debugging-io-pipes={pipes} "+options,
                        exe:Browser,inherit:true);
                    if(activeSession!=null)hostedClaim=new Mutex(true,activeSession.Key("chrome-"+Process.Id));
                    send.DisposeLocalCopyOfClientHandle();receive.DisposeLocalCopyOfClientHandle();
                }
                var reader=receive;
                // Receive uses blocking pipe reads for the lifetime of the host. Keep
                // these off the shared pool used by navigation and file chooser work.
                _=Task.Factory.StartNew(()=>Listen(reader),CancellationToken.None,TaskCreationOptions.LongRunning,TaskScheduler.Default);
                string? found=null;
                for(int i=0;i<100 && Running;i++){
                    var targets=(await Send("Target.getTargets")).GetProperty("targetInfos");
                    found=targets.EnumerateArray().Where(t=>t.GetProperty("type").GetString()=="page")
                        .Select(t=>t.GetProperty("targetId").GetString()).FirstOrDefault();
                    if(found!=null)break;
                    await Task.Delay(80);
                }
                if(found==null)throw new IOException("Close the Spartan sign-in window and try again.");
                targetId=found;
                knownTargets[targetId]=0;
                sessionId=(await Send("Target.attachToTarget",new{targetId,flatten=true})).GetProperty("sessionId").GetString()!;
                sessions[sessionId]=pane;
                await Task.WhenAll(
                    Send("Target.setAutoAttach",new{autoAttach=true,waitForDebuggerOnStart=true,flatten=true,
                        filter=new[]{new{type="page",exclude=false}}}),
                    Send("Browser.setDownloadBehavior",new{behavior="deny"}),
                    configureSession(sessionId));
            }else{
                var waiter=new TaskCompletionSource<(string targetId,string sessionId,bool waiting)>(TaskCreationOptions.RunContinuationsAsynchronously);
                Volatile.Write(ref awaitingTarget,waiter);
                try{
                    using var handoff=Native.Spawn($"{Flags} --window-size=1000,800 --app=about:blank",exe:Browser);
                    (targetId,sessionId,waiting)=await waiter.Task.WaitAsync(TimeSpan.FromSeconds(12));
                }finally{
                    Interlocked.CompareExchange(ref awaitingTarget,null,waiter);
                }
                sessions[sessionId]=pane;
                await configureSession(sessionId);
                if(waiting)await Send("Runtime.runIfWaitingForDebugger",new{},sessionId);
            }
            IntPtr hwnd=0;
            for(int i=0;i<80 && Running;i++){
                hwnd=FindNewWindow(Process!.Id);
                if(hwnd!=0)break;
                await Task.Delay(100);
            }
            if(hwnd==0)throw new IOException("Chrome did not provide a workspace window.");
            claimedWindows[hwnd]=0;
            return (targetId,sessionId,hwnd);
        }finally{gate.Release();}
    }

    internal void Release(string? targetId,string? sessionId,IntPtr hwnd){
        if(sessionId!=null)sessions.TryRemove(sessionId,out _);
        if(targetId!=null)knownTargets.TryRemove(targetId,out _);
        if(hwnd!=0)claimedWindows.TryRemove(hwnd,out _);
    }

    public async Task Shutdown(){
        if(Running)try{await Send("Browser.close").WaitAsync(TimeSpan.FromSeconds(2));}catch{}
        try{
            if(Running){
                try{await Process!.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(4));}
                catch(TimeoutException) when(Running){
                    // Wait for this process to actually release its profile
                    // before a normal Chrome window tries to open the same one.
                    Process!.Kill();
                    await Process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(3));
                }
            }
        }catch(Exception e){if(!disposed)Program.Log(e);}
        finally{Dispose();}
    }

    public void Dispose(){
        if(disposed)return;
        disposed=true;
        try{if(Process is {HasExited:false})Process.Kill();}catch(Exception e){Program.Log(e);}
        send?.Dispose();receive?.Dispose();Process?.Dispose();hostedClaim?.Dispose();
    }
}

internal sealed class ChromePane(ChromeHost host) : IDisposable
{
    public string Home => ChromeHost.Home;
    internal static string Browser => ChromeHost.Browser;
    string? session,target,frame;
    volatile bool navigating;
    int top;
    volatile bool disposed;
    public IntPtr Window {get;private set;}
    public bool Running=>!disposed && host.Running && session!=null;
    public event Action? Closed;
    public event Action? SignInRequested;
    public event Action? FocusRequested;
    public Func<bool,string[]>? ChooseFiles {get;set;}
    SynchronizationContext? ui;
    int choosing;
    readonly NetworkTiming? timing=Environment.GetCommandLineArgs().Contains("--network-timing") ? new():null;
    const string SetupWorld="SpartanSetup";

    public static bool AllowedUrl(string raw){
        if(!Uri.TryCreate(raw,UriKind.Absolute,out var url)||url.Scheme!="https"||!url.IsDefaultPort||
           url.Host!="chatgpt.com"||url.UserInfo!="")return false;
        var path=Uri.UnescapeDataString(url.PathAndQuery+url.Fragment);
        if(Regex.IsMatch(path,@"temporary|temp[-_]?chat|incognito|ephemeral|/(settings|auth|logout)([/?#]|$)|%[a-fA-F0-9]{2}",RegexOptions.IgnoreCase))return false;
        return Regex.IsMatch(url.AbsolutePath,@"^/(?:$|(?:c|g|project|share|library|search|canvas)(?:/|$))");
    }
    public bool Allowed(string raw)=>AllowedUrl(raw);
    internal static bool DocumentAllowedUrl(string raw,bool main){
        if(AllowedUrl(raw))return true;
        if(main || !Uri.TryCreate(raw,UriKind.Absolute,out var u) || u.Scheme!="https" ||
           !u.IsDefaultPort || u.UserInfo!="")return false;
        // ChatGPT draws even plain text replies in a versioned runner, and
        // verification widgets can load an iframe on the site's own origin.
        return (u.Host=="cdn.platform.openai.com" &&
                Regex.IsMatch(u.AbsolutePath,@"^/deployments/dil/(?:[a-zA-Z0-9_-]+/)*runner\.html$"))
            || (u.Host=="chatgpt.com" && u.AbsolutePath.StartsWith("/cdn-cgi/challenge-platform/",StringComparison.Ordinal))
            || u.Host is "accounts.google.com" or "challenges.cloudflare.com" or "www.google.com"
            || u.Host.EndsWith(".googleusercontent.com") || u.Host.EndsWith(".oaiusercontent.com");
    }
    internal bool DocumentAllowed(string raw,bool main)=>DocumentAllowedUrl(raw,main);

    static readonly Lazy<string> chatStatusScript=new(()=>File.ReadAllText(Path.Combine(AppContext.BaseDirectory,"web","chatgpt-state.js")));
    public async Task<string> ChatStatus()=>(await Evaluate(chatStatusScript.Value)).GetString()??"loading";
    public async Task<string> StartVoice(bool checkOnly=false){
        var world=await Send("Page.createIsolatedWorld",new{frameId=frame,worldName=checkOnly?"SpartanVoiceStatus":"SpartanVoice"},true);
        int contextId=world.GetProperty("executionContextId").GetInt32();
        var expression=File.ReadAllText(Path.Combine(AppContext.BaseDirectory,"web","voice.js"));
        if(checkOnly)expression="globalThis.spartanCheckOnly=true;"+expression;
        var response=await Send("Runtime.evaluate",new{contextId,expression,userGesture=!checkOnly,awaitPromise=true,returnByValue=true},true);
        return response.GetProperty("result").GetProperty("value").GetString()??"unavailable";
    }
    Task<JsonElement> Send(string method,object? args=null,bool page=false)=>
        host.Send(method,args,page?session:null);
    internal void NotifyClosed(){
        if(!disposed)Closed?.Invoke();
    }
    internal async void HandleEvent(string? method,JsonElement args){
        try{
            if(method?.StartsWith("Network.",StringComparison.Ordinal)==true){
                timing?.Observe(method,args);
                return;
            }
            if(method=="Runtime.bindingCalled" && args.GetProperty("name").GetString()=="spartanFocus" &&
                args.GetProperty("payload").GetString()=="focus"){
                ui!.Post(_=>{if(Running)FocusRequested?.Invoke();},null);
            }else if(method=="Runtime.bindingCalled" && SignInRequested!=null &&
               args.GetProperty("name").GetString()=="spartanSignIn" && args.GetProperty("payload").GetString()=="login"){
                ui!.Post(_=>{if(Running)SignInRequested?.Invoke();},null);
            }else if(method=="Page.fileChooserOpened" && ChooseFiles!=null){
                if(!args.TryGetProperty("backendNodeId",out var node) || args.GetProperty("frameId").GetString()!=frame ||
                   Interlocked.Exchange(ref choosing,1)!=0)return;
                try{
                    var multiple=args.GetProperty("mode").GetString()=="selectMultiple";
                    var backendNodeId=node.GetInt32();
                    var selected=new TaskCompletionSource<string[]>(TaskCreationOptions.RunContinuationsAsynchronously);
                    ui!.Post(_=>{
                        try{selected.TrySetResult(Running?ChooseFiles(multiple):[]);}
                        catch(Exception e){selected.TrySetException(e);}
                    },null);
                    var files=await selected.Task;
                    if(Running && files.All(StudyFiles.Eligible))
                        await Send("DOM.setFileInputFiles",new{files,backendNodeId},true);
                }finally{Interlocked.Exchange(ref choosing,0);}
            }else if(method=="Fetch.requestPaused"){
                var requestId=args.GetProperty("requestId").GetString();
                var raw=args.GetProperty("request").GetProperty("url").GetString()!;
                bool main=args.GetProperty("frameId").GetString()==frame;
#if DEBUG
                if(main && raw==streamFixture && host.Root==Checks.IsolatedRoot && !navigating){
                    if(raw.StartsWith("http://127.0.0.1:")){
                        await Send("Fetch.continueRequest",new{requestId},true);
                        return;
                    }
                    await Send("Fetch.fulfillRequest",new{requestId,responseCode=200,
                        responseHeaders=new[]{new{name="Content-Type",value="text/html"}},
                        body=Convert.ToBase64String(Encoding.UTF8.GetBytes("<!doctype html><link rel=icon href=data:,><title>Stream test</title>"))},true);
                    return;
                }
#endif
                if(DocumentAllowed(raw,main))await Send("Fetch.continueRequest",new{requestId},true);
                else {
                    var blockedHost=Uri.TryCreate(raw,UriKind.Absolute,out var blockedUrl)?blockedUrl.Host:"unknown";
                    timing?.Note((main?"blocked page ":"blocked frame ")+blockedHost);
                    await Send("Fetch.failRequest",new{requestId,errorReason="BlockedByClient"},true);
                }
            }else if(method=="Page.navigatedWithinDocument" && args.GetProperty("frameId").GetString()==frame &&
                     !Allowed(args.GetProperty("url").GetString()!))await Navigate(Home);
            else if(method=="Page.frameNavigated"){
                var f=args.GetProperty("frame");
                if(!f.TryGetProperty("parentId",out _)){
                    frame=f.GetProperty("id").GetString();
                    string url=f.GetProperty("url").GetString()!;
                    if(navigating && !Allowed(url) && url!="about:blank" && !url.StartsWith("chrome-error:"))await Navigate(Home);
                }
            }
        }catch(Exception e){if(Running)Program.Log(e);}
    }
    public Task<JsonElement> Navigate(string url)=>Send("Page.navigate",new{url},true);
#if DEBUG
    public bool MinimizedBeforeHosting {get;private set;}
    public async Task<bool> CheckInputAfterNavigation(){
        if(host.Root!=Checks.IsolatedRoot || !File.Exists(Path.Combine(host.Root,"input.test")))throw new InvalidOperationException();
        var previous=SignInRequested;
        var login=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        bool focused=false;
        void Mark()=>focused=true;
        FocusRequested+=Mark;
        SignInRequested=()=>login.TrySetResult(true);
        try{
            if(!(await Evaluate("document.title==='Stream test'")).GetBoolean())return false;
            await Evaluate("""
                const b=document.createElement('button');
                b.style='position:fixed;inset:0;width:100%;height:100%';
                b.textContent='Sign in';
                document.body.append(b);
                true
                """);
            await Task.Delay(300);
            var point=(200<<16)|120;
            Native.PostMessage(Window,0x201,1,point);
            Native.PostMessage(Window,0x202,0,point);
            await login.Task.WaitAsync(TimeSpan.FromSeconds(5));
            return focused;
        }finally{
            FocusRequested-=Mark;
            SignInRequested=previous;
        }
    }
    string? streamFixture;
    public async Task OpenStreamFixture(int? port=null){
        if(host.Root!=Checks.IsolatedRoot || !File.Exists(Path.Combine(host.Root,"input.test")))throw new InvalidOperationException();
        streamFixture=port==null?Home:$"http://127.0.0.1:{port}/fixture";
        try{
            await Navigate(streamFixture);
            for(int i=0;i<50;i++){
                if((await Evaluate("location.href")).GetString()==streamFixture)return;
                await Task.Delay(100);
            }
            throw new IOException("Local streaming fixture did not load.");
        }finally{streamFixture=null;}
    }
    public readonly Stopwatch Started=Stopwatch.StartNew();
    public long BeforeNavigationMs;
    public string? InitialScheme;
    public async Task<bool> CheckPicker(){
        var invoked=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        ChooseFiles=multiple=>{invoked.TrySetResult(multiple);return [];};
        await Send("Page.setInterceptFileChooserDialog",new{enabled=true},true);
        await Navigate("about:blank");
        await Task.Delay(500);
        await Send("Runtime.evaluate",new{expression="if(location.href==='about:blank'){const f=document.createElement('input');f.type='file';f.multiple=true;document.body.append(f);f.click()}",userGesture=true},true);
        return await invoked.Task.WaitAsync(TimeSpan.FromSeconds(5));
    }
    public async Task<bool> CheckTab(){
        var result=await Send("Target.createTarget",new{url="about:blank"});
        var id=result.GetProperty("targetId").GetString();
        await Task.Delay(650);
        var targets=(await Send("Target.getTargets")).GetProperty("targetInfos");
        return targets.EnumerateArray().All(t=>t.GetProperty("targetId").GetString()!=id);
    }
#endif
    public async Task<JsonElement> Evaluate(string expression){
        var result=await Send("Runtime.evaluate",new{expression,returnByValue=true},true);
        return result.GetProperty("result").GetProperty("value");
    }
    public async Task Start(Panel hostPanel,string? initial=null,int slot=0){
        ui=SynchronizationContext.Current;
        var (tid,sid,hwnd)=await host.OpenWindow(this,async s=>{
            session=s;
            await Task.WhenAll(
                host.Send("Page.enable",sessionId:s),
                host.Send("Runtime.enable",sessionId:s));
            var tree=host.Send("Page.getFrameTree",sessionId:s);
            var setup=new List<Task>{
                tree,
                host.Send("Runtime.addBinding",new{name="spartanFocus",executionContextName=SetupWorld},s)
            };
            if(timing!=null){
                timing.Note(host.ActiveSession!=null?"start pane focus":"start pane setup");
                setup.Add(host.Send("Network.enable",new{maxPostDataSize=0},s));
            }
            if(ChooseFiles!=null)
                setup.Add(host.Send("Page.setInterceptFileChooserDialog",new{enabled=true},s));
            // A Chrome child can draw a caret without owning Windows keyboard focus.
            // Only signal a trusted pointer press. No keys or page contents cross here.
            setup.Add(host.Send("Page.addScriptToEvaluateOnNewDocument",new{worldName=SetupWorld,source="""
                if (window === window.top) addEventListener('pointerdown', e => {
                  if (e.isTrusted && e.isPrimary) window.spartanFocus('focus')
                }, true)
                """},s));
            if(SignInRequested!=null){
                setup.Add(host.Send("Runtime.addBinding",new{name="spartanSignIn",executionContextName=SetupWorld},s));
                setup.Add(host.Send("Page.addScriptToEvaluateOnNewDocument",new{worldName=SetupWorld,
                    source=File.ReadAllText(Path.Combine(AppContext.BaseDirectory,"web","signin.js"))},s));
            }
            await Task.WhenAll(setup);
            frame=(await tree).GetProperty("frameTree").GetProperty("frame").GetProperty("id").GetString();
            // The setup sign-in listener must register before the navigation guard.
            await Task.WhenAll(
                host.Send("Page.addScriptToEvaluateOnNewDocument",new{source=File.ReadAllText(Path.Combine(AppContext.BaseDirectory,"web","guard.js"))},s),
                host.Send("Fetch.enable",new{patterns=new[]{new{resourceType="Document",requestStage="Request"}}},s));
        });
        target=tid;
        session=sid;
        Window=hwnd;
#if DEBUG
        MinimizedBeforeHosting=Native.IsIconic(Window);
#endif
        // Claim this blank app window before restoring it so the monitor
        // can't minimize it again. Chrome must see the restore before WS_CHILD.
        var owner=hostPanel.FindForm()!.Handle;
        Native.ChangeStyle(Window,-16,Native.Style(Window,-16)|unchecked((int)0x80000000)); // WS_POPUP
        Native.SetWindowLongPtr(Window,-8,owner); // GWLP_HWNDPARENT for a top-level window
        if(Native.GetParent(Window)!=owner)throw new IOException("Unable to claim Chrome window.");
        for(int n=0;;n++){
            if(Native.IsIconic(Window))Native.ShowWindow(Window,9);
            if((await Evaluate("document.visibilityState==='visible'")).GetBoolean())break;
            if(n==3)await Send("Page.bringToFront",page:true);
            if(n==30)throw new IOException("Chrome did not restore the study window.");
            await Task.Delay(80);
        }
        top=Math.Clamp((await Evaluate("Math.ceil((outerHeight-innerHeight)*devicePixelRatio)")).GetInt32(),30,240);
        Native.ChangeStyle(Window,-16,(Native.Style(Window,-16)&~unchecked((int)0x80CF0000))|0x40000000);
        Native.SetParent(Window,hostPanel.Handle);
        if(Native.GetParent(Window)!=hostPanel.Handle)throw new IOException("Unable to attach Chrome.");
        Native.SetWindowPos(Window,0,0,-top,hostPanel.ClientSize.Width,hostPanel.ClientSize.Height+top,0x34);
        Native.ShowWindow(Window,Native.IsIconic(Window)?9:4);
        // A cross-process resize may still report the original 1000x800
        // viewport. Treating that as the hosted size crops the site's header.
        // Only accept a small trim correction after the new bounds arrive.
        for(int i=0;i<12;i++){
            await Task.Delay(60);
            var bounds=await Evaluate("[Math.round(innerWidth*devicePixelRatio),Math.round(innerHeight*devicePixelRatio)]");
            int trim=hostPanel.ClientSize.Height-bounds[1].GetInt32();
            if(Math.Abs(hostPanel.ClientSize.Width-bounds[0].GetInt32())>32 || Math.Abs(trim)>32)continue;
            top=Math.Clamp(top+trim,24,250);
            break;
        }
        lastSize=Size.Empty;
        Resize(hostPanel);
#if DEBUG
        BeforeNavigationMs=Started.ElapsedMilliseconds;
        if(host.Root==Checks.IsolatedRoot)InitialScheme=(await Evaluate("location.protocol")).GetString();
        if(host.Root==Checks.IsolatedRoot && File.Exists(Path.Combine(host.Root,"input.test"))){
            await Navigate("about:blank");
            for(int n=0;n<30 && (await Evaluate("location.href")).GetString()!="about:blank";n++)await Task.Delay(100);
            if((await Evaluate("location.href")).GetString()!="about:blank")throw new IOException("Expected a blank test pane.");
            await Evaluate(slot==0
                ? "document.body.innerHTML='<textarea id=prompt-textarea style=width:95vw;height:90vh></textarea>'"
                : "document.body.innerHTML='<div contenteditable=true role=textbox style=width:95vw;height:90vh></div>'");
            return;
        }
#endif
        navigating=true;
        if(timing!=null)_=CheckVoiceStatus();
        var destination=initial!=null && Allowed(initial)?initial:Home;
        for(int attempt=0;;attempt++){
            var response=await Navigate(destination);
            if(!response.TryGetProperty("errorText",out var err))break;
            if(attempt!=0 || err.GetString() is not ("net::ERR_NETWORK_CHANGED" or "net::ERR_NAME_NOT_RESOLVED" or "net::ERR_CONNECTION_RESET"))
                throw new IOException(err.GetString());
            await Task.Delay(800);
            if(!Running)return;
        }
    }
    async Task CheckVoiceStatus(){
        try{
            for(int i=0;i<4 && Running;i++){
                await Task.Delay(6500);
                if(!Running)return;
                var state=await StartVoice(true);
                timing!.Note("voice "+state);
                if(state=="available")break;
            }
        }catch(Exception){timing?.Note("voice check unavailable");}
    }
    Size lastSize;
    public void Resize(Panel hostPanel){
        if(Window!=0 && hostPanel.ClientSize!=lastSize && Running && Native.GetParent(Window)==hostPanel.Handle &&
            Native.SetWindowPos(Window,0,0,-top,hostPanel.ClientSize.Width,hostPanel.ClientSize.Height+top,0x14))
            lastSize=hostPanel.ClientSize;
    }
    public void Wake(Panel hostPanel){
        if(Window==0 || !Running || Native.GetParent(Window)!=hostPanel.Handle)return;
        if(Native.IsIconic(Window))Native.ShowWindow(Window,9);
        else if(!Native.IsWindowVisible(Window))Native.ShowWindow(Window,4);
        Resize(hostPanel);
        _=WakeRenderer();
    }
    async Task WakeRenderer(){
        try{if(Running && session!=null)await Send("Page.bringToFront",page:true);}
        catch{}
    }
    public async Task CloseTab(){
        if(Running && target!=null){
            try{await host.Send("Target.closeTarget",new{targetId=target}).WaitAsync(TimeSpan.FromSeconds(2));}catch{}
        }
        Dispose();
    }
    public void Dispose(){
        if(disposed)return;
        disposed=true;
        host.Release(target,session,Window);
        session=null;target=null;Window=0;
    }
}
