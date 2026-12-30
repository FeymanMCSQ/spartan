using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Spartan;

// Only connects to the Chrome child created here. Two anonymous inherited
// handles carry commands and events. No TCP debugging listener is opened.
internal sealed class ChromePane(bool gpt, string root, Session? activeSession = null) : IDisposable
{
    public string Home => gpt?"https://chatgpt.com/":"https://gemini.google.com/app";
    string Profile => Path.Combine(root,gpt?"ChatGPT":"Gemini");
    internal static string Browser => new[]{Environment.SpecialFolder.ProgramFiles,Environment.SpecialFolder.ProgramFilesX86,
        Environment.SpecialFolder.LocalApplicationData}.Select(d=>Path.Combine(Environment.GetFolderPath(d),
        @"Google\Chrome\Application\chrome.exe")).FirstOrDefault(File.Exists)
        ?? throw new FileNotFoundException("Install Google Chrome to use ChatGPT and Gemini.");
    string Flags=>$"--user-data-dir=\"{Profile}\" --no-first-run --no-default-browser-check --disable-background-mode";
    public Process Login(){
        Directory.CreateDirectory(Profile);
        return Native.Spawn($"{Flags} --new-window {Home}",exe:Browser);
    }

    readonly AnonymousPipeServerStream send=new(PipeDirection.Out,HandleInheritability.Inheritable);
    readonly AnonymousPipeServerStream receive=new(PipeDirection.In,HandleInheritability.Inheritable);
    readonly ConcurrentDictionary<int,TaskCompletionSource<JsonElement>> pending=new();
    static readonly object launch=new();
    Mutex? hostedClaim;
    int counter;
    public Process? Process {get;private set;}
    public IntPtr Window {get;private set;}
    string? session,target,frame;
    volatile bool navigating;
    int top;
    volatile bool disposed;
    public bool Running=>!disposed && Process is {HasExited:false};
    public event Action? Closed;
    public event Action? SignInRequested;
    public event Action? FocusRequested;
    public Func<bool,string[]>? ChooseFiles {get;set;}
    SynchronizationContext? ui;
    int choosing;
    readonly NetworkTiming? timing=Environment.GetCommandLineArgs().Contains("--network-timing") ? new(gpt):null;
    bool QuietGemini=>!gpt && timing==null;
    int documentId;
    const string SetupWorld="SpartanSetup";

    public bool Allowed(string raw){
        if(!Uri.TryCreate(raw,UriKind.Absolute,out var url)||url.Scheme!="https"||!url.IsDefaultPort||
           url.Host!=(gpt?"chatgpt.com":"gemini.google.com")||url.UserInfo!="")return false;
        var path=Uri.UnescapeDataString(url.PathAndQuery+url.Fragment);
        if(Regex.IsMatch(path,@"temporary|temp[-_]?chat|incognito|ephemeral|/(settings|auth|logout)([/?#]|$)|%[a-fA-F0-9]{2}",RegexOptions.IgnoreCase))return false;
        return Regex.IsMatch(url.AbsolutePath,gpt?@"^/(?:$|(?:c|g|project|share|library|search|canvas)(?:/|$))"
            :@"^/(?:u/\d+/)?(?:$|(?:app|gem|share)(?:/|$))");
    }
    internal bool DocumentAllowed(string raw,bool main){
        if(Allowed(raw))return true;
        if(main || !Uri.TryCreate(raw,UriKind.Absolute,out var u) || u.Scheme!="https" ||
           !u.IsDefaultPort || u.UserInfo!="")return false;
        // The verification widget can also load an iframe on the site's own
        // origin. It must never become a top-level destination.
        return (!gpt && u.Host=="gemini.google.com" && Regex.IsMatch(u.AbsolutePath,@"^/(?:u/\d+/)?_/bscframe$"))
            // ChatGPT draws even plain text replies in a versioned runner.
            || (gpt && u.Host=="cdn.platform.openai.com" &&
                Regex.IsMatch(u.AbsolutePath,@"^/deployments/dil/(?:[a-zA-Z0-9_-]+/)*runner\.html$"))
            || (gpt && u.Host=="chatgpt.com" && u.AbsolutePath.StartsWith("/cdn-cgi/challenge-platform/",StringComparison.Ordinal))
            || (!gpt && u.Host is "ogs.google.com" or "apis.google.com" or "clients6.google.com" or "waa-pa.googleapis.com")
            || u.Host is "accounts.google.com" or "challenges.cloudflare.com" or "www.google.com"
            || u.Host.EndsWith(".googleusercontent.com") || u.Host.EndsWith(".oaiusercontent.com");
    }
    static readonly Lazy<string> chatStatusScript=new(()=>File.ReadAllText(Path.Combine(AppContext.BaseDirectory,"web","chatgpt-state.js")));
    public async Task<string> ChatStatus(){
        if(!gpt)throw new InvalidOperationException();
        return (await Evaluate(chatStatusScript.Value)).GetString()??"loading";
    }
    public async Task<string> StartVoice(bool checkOnly=false){
        var world=await Send("Page.createIsolatedWorld",new{frameId=frame,worldName=checkOnly?"SpartanVoiceStatus":"SpartanVoice"},true);
        int contextId=world.GetProperty("executionContextId").GetInt32();
        var expression=File.ReadAllText(Path.Combine(AppContext.BaseDirectory,"web","voice.js"));
        if(checkOnly)expression="globalThis.spartanCheckOnly=true;"+expression;
        var response=await Send("Runtime.evaluate",new{contextId,expression,userGesture=!checkOnly,awaitPromise=true,returnByValue=true},true);
        return response.GetProperty("result").GetProperty("value").GetString()??"unavailable";
    }
    async Task<JsonElement> Send(string method,object? args=null,bool page=false,bool waitForInput=false){
        ObjectDisposedException.ThrowIf(disposed,this);
        int id=Interlocked.Increment(ref counter);
        var reply=new TaskCompletionSource<JsonElement>(TaskCreationOptions.RunContinuationsAsynchronously);
        pending[id]=reply;
        try{
            var payload=new Dictionary<string,object?>{{"id",id},{"method",method},{"params",args??new{}}};
            if(page)payload["sessionId"]=session;
            var bytes=Encoding.UTF8.GetBytes(JsonSerializer.Serialize(payload)+"\0");
            await Task.Run(()=>{lock(send)send.Write(bytes);}).WaitAsync(TimeSpan.FromSeconds(6));
            // The isolated inbox sleeps until a user action, navigation or pipe closure.
            if(waitForInput)return await reply.Task;
            return await reply.Task.WaitAsync(TimeSpan.FromSeconds(method is "Runtime.evaluate" or "Page.navigate"?30:12));
        }catch(TimeoutException ex){
            throw new TimeoutException($"Chrome did not respond to {method}.",ex);
        }finally{pending.TryRemove(id,out _);}
    }
    // One outstanding promise per Gemini document replaces the subscription to
    // all console, exception and context events. Only two fixed signals cross it.
    async Task ListenForInput(string frameId,int generation){
        bool Current()=>!disposed && generation==Volatile.Read(ref documentId);
        while(Current()){
            try{
                var world=await Send("Page.createIsolatedWorld",new{frameId,worldName=SetupWorld},true);
                var contextId=world.GetProperty("executionContextId").GetInt32();
                while(Current()){
                    var response=await Send("Runtime.evaluate",new{contextId,
                        expression="globalThis.spartanNext?.()",awaitPromise=true,returnByValue=true},true,waitForInput:true);
                    if(!Current())return;
                    if(!response.GetProperty("result").TryGetProperty("value",out var value))break;
                    var signal=value.GetString();
                    if(signal is "focus" or "login")ui!.Post(_=>{
                        if(!Current() || !Running)return;
                        if(signal=="focus")FocusRequested?.Invoke();
                        else SignInRequested?.Invoke();
                    },null);
                }
            }catch(Exception e) when(e is IOException or TimeoutException or ObjectDisposedException){
                if(!Current() || !Running)return;
            }
            // During a document swap the frame can exist before its scripts run.
            await Task.Delay(300);
        }
    }
    void Listen(){
        try{
            var data=new byte[65536];
            using var message=new MemoryStream();
            while(!disposed){
                int n=receive.Read(data,0,data.Length);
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
                    }else if(packet.TryGetProperty("method",out var name))Handle(name.GetString(),packet.GetProperty("params").Clone());
                    message.SetLength(0);pos=end+1;
                }
            }
        }catch(Exception e){if(!disposed)Program.Log(e);}
        finally{
            Interlocked.Increment(ref documentId);
            foreach(var p in pending.Values)p.TrySetException(new IOException("Chrome closed. Close any remaining Spartan sign-in windows and retry."));
            if(!disposed)Closed?.Invoke();
        }
    }
    async void Handle(string? method,JsonElement args){
        try{
            if(method=="Runtime.bindingCalled" && timing!=null && args.GetProperty("name").GetString()=="spartanPerf"){
                var label=args.GetProperty("payload").GetString();
                if(label is "send" or "busy" or "answer" or "paint" or "idle" or "hidden" or "visible" or "frame-gap" or "response-node")
                    timing.Note("ui "+label);
                return;
            }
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
            }else if(method=="Target.attachedToTarget"){
                var info=args.GetProperty("targetInfo");
                var id=info.GetProperty("targetId").GetString();
                if(id!=target)await Send("Target.closeTarget",new{targetId=id});
                else if(args.TryGetProperty("waitingForDebugger",out var waiting) && waiting.GetBoolean() &&
                    args.TryGetProperty("sessionId",out var sid)){
                    await Send("Runtime.runIfWaitingForDebugger",new{},page:true);
                }
            }else if(method=="Fetch.requestPaused"){
                var requestId=args.GetProperty("requestId").GetString();
                var raw=args.GetProperty("request").GetProperty("url").GetString()!;
                bool main=args.GetProperty("frameId").GetString()==frame;
#if DEBUG
                if(main && raw==streamFixture && root==Checks.IsolatedRoot && !navigating){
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
                    var host=Uri.TryCreate(raw,UriKind.Absolute,out var blockedUrl)?blockedUrl.Host:"unknown";
                    timing?.Note((main?"blocked page ":"blocked frame ")+host);
                    await Send("Fetch.failRequest",new{requestId,errorReason="BlockedByClient"},true);
                }
            }else if(method=="Page.navigatedWithinDocument" && args.GetProperty("frameId").GetString()==frame &&
                     !Allowed(args.GetProperty("url").GetString()!))await Navigate(Home);
            else if(method=="Page.frameNavigated"){
                var f=args.GetProperty("frame");
#if DEBUG
                if(!gpt && f.TryGetProperty("parentId",out _) && !f.TryGetProperty("unreachableUrl",out _) &&
                    Uri.TryCreate(f.GetProperty("url").GetString(),UriKind.Absolute,out var loaded) &&
                    loaded.GetLeftPart(UriPartial.Path)=="https://gemini.google.com/_/bscframe")
                    GeminiFrameLoaded=true;
#endif
                if(!f.TryGetProperty("parentId",out _)){
                    frame=f.GetProperty("id").GetString();
                    if(QuietGemini)_=ListenForInput(frame!,Interlocked.Increment(ref documentId));
                    string url=f.GetProperty("url").GetString()!;
                    if(navigating && !Allowed(url) && url!="about:blank" && !url.StartsWith("chrome-error:"))await Navigate(Home);
                }
            }
        }catch(Exception e){if(Running)Program.Log(e);}
    }
    public Task<JsonElement> Navigate(string url)=>Send("Page.navigate",new{url},true);
#if DEBUG
    public bool MinimizedBeforeHosting {get;private set;}
    public volatile bool GeminiFrameLoaded;
    public async Task<bool> CheckInputAfterNavigation(){
        if(gpt || root!=Checks.IsolatedRoot || !File.Exists(Path.Combine(root,"input.test")))throw new InvalidOperationException();
        var previous=SignInRequested;
        var login=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        bool focused=false;
        void Mark()=>focused=true;
        FocusRequested+=Mark;
        SignInRequested=()=>login.TrySetResult(true);
        try{
            if(!(await Evaluate("document.title==='Stream test' && typeof spartanNext==='undefined'")).GetBoolean())return false;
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
        if(root!=Checks.IsolatedRoot || !File.Exists(Path.Combine(root,"input.test")))throw new InvalidOperationException();
        // Serve the local document over loopback so Chrome knows its address space.
        // The voice check needs the expected origin for the isolated-world guard.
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
    async Task StartTiming(){
        await Send("Network.enable",new{maxPostDataSize=0},true);
        if(gpt)return;
        const string worldName="SpartanTiming";
        await Send("Runtime.addBinding",new{name="spartanPerf",executionContextName=worldName},true);
        await Send("Page.addScriptToEvaluateOnNewDocument",new{worldName,source="""
            if (window===top && location.origin==='https://gemini.google.com') {
              const note=window.spartanPerf
              document.addEventListener('visibilitychange',()=>note(document.visibilityState))
              let active=false
              function start() {
                if(active)return
                active=true
                note('send')
                const begin=performance.now()
                const prior=new WeakSet(document.querySelectorAll('model-response'))
                let last=begin, busy=false, answer=false, node=false
                function tick(){
                  const now=performance.now()
                  if(now-last>500)note('frame-gap')
                  last=now
                  const stop=document.querySelector('button[aria-label*="stop response" i],button[aria-label*="stop generation" i],.stop-icon')
                  if(stop && !busy){ busy=true; note('busy') }
                  const latest=Array.from(document.querySelectorAll('model-response')).at(-1)
                  const reply=prior.has(latest)?null:latest
                  if(reply && !node){ node=true; note('response-node') }
                  if(reply && !answer && Array.from(reply.querySelectorAll('message-content,.markdown,.model-response-text')).some(e=>e.getClientRects().length && e.textContent.trim().length)){
                    answer=true
                    note('answer')
                    requestAnimationFrame(()=>note('paint'))
                  }
                  if((busy && !stop && now-begin>500) || now-begin>180000 || (answer && !busy)){
                    active=false;note('idle');return
                  }
                  setTimeout(()=>requestAnimationFrame(tick),75)
                }
                requestAnimationFrame(tick)
              }
              const composer='[contenteditable="true"][role="textbox"],rich-textarea [contenteditable="true"],textarea[aria-label*="gemini" i]'
              addEventListener('click',e=>{
                if(e.isTrusted && e.target.closest?.('button[aria-label*="send" i],button.send-button'))start()
              },true)
              addEventListener('keydown',e=>{
                if(e.isTrusted && e.key==='Enter' && !e.shiftKey && !e.isComposing && !e.repeat &&
                   e.target.closest?.(composer))start()
              },true)
            }
            """},true);
    }
    public async Task Start(Panel host,string? initial=null){
        ui=SynchronizationContext.Current;
        Directory.CreateDirectory(Profile);
        string fixtureFlags="";
#if DEBUG
        if(root==Checks.IsolatedRoot && File.Exists(Path.Combine(root,"input.test")))
            fixtureFlags="--use-fake-device-for-media-stream --use-fake-ui-for-media-stream ";
#endif
        lock(launch){
            string pipes=send.GetClientHandleAsString()+","+receive.GetClientHandleAsString();
            string options=fixtureFlags+"--disable-background-timer-throttling --disable-backgrounding-occluded-windows --disable-renderer-backgrounding "+
                "--disable-features=CalculateNativeWinOcclusion,IntensiveWakeUpThrottling "+
                "--disable-extensions --disable-session-crashed-bubble --window-size=1000,800 --app=about:blank";
            Process=Native.Spawn($"{Flags} --remote-debugging-pipe --remote-debugging-io-pipes={pipes} "+options,
                exe:Browser,inherit:true);
            if(activeSession!=null)hostedClaim=new Mutex(true,activeSession.Key("chrome-"+Process.Id));
            send.DisposeLocalCopyOfClientHandle();receive.DisposeLocalCopyOfClientHandle();
        }
        // Receive uses blocking pipe reads for the lifetime of the pane. Keep
        // these off the shared pool used by navigation and file chooser work.
        _=Task.Factory.StartNew(Listen,CancellationToken.None,TaskCreationOptions.LongRunning,TaskScheduler.Default);
        for(int i=0;i<100 && Running;i++){
            var targets=(await Send("Target.getTargets")).GetProperty("targetInfos");
            target=targets.EnumerateArray().Where(t=>t.GetProperty("type").GetString()=="page")
                .Select(t=>t.GetProperty("targetId").GetString()).FirstOrDefault();
            if(target!=null)break;
            await Task.Delay(80);
        }
        if(target==null)throw new IOException("Close the Spartan sign-in window and try again.");
        session=(await Send("Target.attachToTarget",new{targetId=target,flatten=true})).GetProperty("sessionId").GetString();
        await Task.WhenAll(
            Send("Target.setAutoAttach",new{autoAttach=true,waitForDebuggerOnStart=true,flatten=true,
                filter=new[]{new{type="page",exclude=false}}}),
            Send("Browser.setDownloadBehavior",new{behavior="deny"}),
            Send("Page.enable",page:true));
        const string worldName=SetupWorld;
        var tree=Send("Page.getFrameTree",page:true);
        var setup=new List<Task>{tree};
        if(QuietGemini){
            await Send("Page.addScriptToEvaluateOnNewDocument",new{worldName,source="""
                if (window===top) {
                  const queue=new Set()
                  let wake
                  const signal=name=>{
                    if(!wake){queue.add(name);return}
                    const resolve=wake
                    wake=null
                    resolve(name)
                  }
                  globalThis.spartanFocus=()=>signal('focus')
                  globalThis.spartanSignIn=()=>signal('login')
                  globalThis.spartanNext=()=>new Promise(resolve=>{
                    wake=resolve
                    for(const name of queue){queue.delete(name);signal(name);break}
                  })
                }
                """},true);
        }else{
            await Send("Runtime.enable",page:true);
            setup.Add(Send("Runtime.addBinding",new{name="spartanFocus",executionContextName=worldName},true));
        }
        if(timing!=null){
            timing.Note(activeSession!=null?"start pane focus":"start pane setup");
            setup.Add(StartTiming());
        }
        if(!gpt)setup.Add(Send("Page.addScriptToEvaluateOnNewDocument",new{worldName,
            source=File.ReadAllText(Path.Combine(AppContext.BaseDirectory,"web","gemini-recovery.js"))},true));
        if(ChooseFiles!=null)
            setup.Add(Send("Page.setInterceptFileChooserDialog",new{enabled=true},true));
        // A Chrome child can draw a caret without owning Windows keyboard focus.
        // Only signal a trusted pointer press. No keys or page contents cross here.
        setup.Add(Send("Page.addScriptToEvaluateOnNewDocument",new{worldName,source="""
            if (window === window.top) addEventListener('pointerdown', e => {
              if (e.isTrusted && e.isPrimary) window.spartanFocus('focus')
            }, true)
            """},true));
        if(SignInRequested!=null){
            if(!QuietGemini)setup.Add(Send("Runtime.addBinding",new{name="spartanSignIn",executionContextName=worldName},true));
            setup.Add(Send("Page.addScriptToEvaluateOnNewDocument",new{worldName,
                source=File.ReadAllText(Path.Combine(AppContext.BaseDirectory,"web","signin.js"))},true));
        }
        await Task.WhenAll(setup);
        frame=(await tree).GetProperty("frameTree").GetProperty("frame").GetProperty("id").GetString();
        // The setup sign-in listener must register before the navigation guard.
        await Task.WhenAll(
            Send("Page.addScriptToEvaluateOnNewDocument",new{source=File.ReadAllText(Path.Combine(AppContext.BaseDirectory,"web","guard.js"))},true),
            Send("Fetch.enable",new{patterns=new[]{new{resourceType="Document",requestStage="Request"}}},true));
        for(int i=0;i<80 && Running;i++){
            Process.Refresh();
            Window=Process.MainWindowHandle;
            if(Window!=0)break;
            await Task.Delay(100);
        }
        if(Window==0)throw new IOException("Chrome did not provide a workspace window.");
#if DEBUG
        MinimizedBeforeHosting=Native.IsIconic(Window);
#endif
        // Claim this blank app window before restoring it so the monitor
        // can't minimize it again. Chrome must see the restore before WS_CHILD.
        var owner=host.FindForm()!.Handle;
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
        Native.SetParent(Window,host.Handle);
        if(Native.GetParent(Window)!=host.Handle)throw new IOException("Unable to attach Chrome.");
        Native.SetWindowPos(Window,0,0,-top,host.ClientSize.Width,host.ClientSize.Height+top,0x34);
        Native.ShowWindow(Window,Native.IsIconic(Window)?9:4);
        // A cross-process resize may still report the original 1000x800
        // viewport. Treating that as the hosted size crops the site's header.
        // Only accept a small trim correction after the new bounds arrive.
        for(int i=0;i<12;i++){
            await Task.Delay(60);
            var bounds=await Evaluate("[Math.round(innerWidth*devicePixelRatio),Math.round(innerHeight*devicePixelRatio)]");
            int trim=host.ClientSize.Height-bounds[1].GetInt32();
            if(Math.Abs(host.ClientSize.Width-bounds[0].GetInt32())>32 || Math.Abs(trim)>32)continue;
            top=Math.Clamp(top+trim,24,250);
            break;
        }
        lastSize=Size.Empty;
        Resize(host);
#if DEBUG
        BeforeNavigationMs=Started.ElapsedMilliseconds;
        if(root==Checks.IsolatedRoot)InitialScheme=(await Evaluate("location.protocol")).GetString();
        if(root==Checks.IsolatedRoot && File.Exists(Path.Combine(root,"input.test"))){
            await Navigate("about:blank");
            for(int n=0;n<30 && (await Evaluate("location.href")).GetString()!="about:blank";n++)await Task.Delay(100);
            if((await Evaluate("location.href")).GetString()!="about:blank")throw new IOException("Expected a blank test pane.");
            await Evaluate(gpt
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
    public void Resize(Panel host){
        if(Window!=0 && host.ClientSize!=lastSize && Running && Native.GetParent(Window)==host.Handle &&
            Native.SetWindowPos(Window,0,0,-top,host.ClientSize.Width,host.ClientSize.Height+top,0x14))
            lastSize=host.ClientSize;
    }
    public void Wake(Panel host){
        if(Window==0 || !Running || Native.GetParent(Window)!=host.Handle)return;
        if(Native.IsIconic(Window))Native.ShowWindow(Window,9);
        else if(!Native.IsWindowVisible(Window))Native.ShowWindow(Window,4);
        Resize(host);
        _=WakeRenderer();
    }
    async Task WakeRenderer(){
        try{if(Running && session!=null)await Send("Page.bringToFront",page:true);}
        catch{}
    }
    public async Task Shutdown(){
        if(Running)try{await Send("Browser.close").WaitAsync(TimeSpan.FromSeconds(2));}catch{}
        try{
            if(Running){
                try{await Process!.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(4));}
                catch(TimeoutException) when(Running){
                    // Wait for this pane's process to actually release its profile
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
        send.Dispose();receive.Dispose();Process?.Dispose();hostedClaim?.Dispose();
    }
}
