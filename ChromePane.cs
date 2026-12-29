using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Spartan;

// Only connects to the Chrome child created here. Two anonymous inherited
// handles carry commands and events. No TCP debugging listener is opened.
internal sealed class ChromePane(bool gpt, string root) : IDisposable
{
    public string Home => gpt?"https://chatgpt.com/":"https://gemini.google.com/app";
    string Profile => Path.Combine(root,gpt?"ChatGPT":"Gemini");
    internal static string Browser => new[]{Environment.SpecialFolder.ProgramFiles,Environment.SpecialFolder.ProgramFilesX86,
        Environment.SpecialFolder.LocalApplicationData}.Select(d=>Path.Combine(Environment.GetFolderPath(d),
        @"Google\Chrome\Application\chrome.exe")).FirstOrDefault(File.Exists)
        ?? throw new FileNotFoundException("Install Google Chrome to use ChatGPT and Gemini.");
    string Flags=>$"--user-data-dir=\"{Profile}\" --no-first-run --no-default-browser-check --disable-background-mode";
    public Process Login()=>Native.Spawn($"{Flags} --new-window {Home}",exe:Browser);

    readonly AnonymousPipeServerStream send=new(PipeDirection.Out,HandleInheritability.Inheritable);
    readonly AnonymousPipeServerStream receive=new(PipeDirection.In,HandleInheritability.Inheritable);
    readonly ConcurrentDictionary<int,TaskCompletionSource<JsonElement>> pending=new();
    static readonly object launch=new();
    int counter;
    public Process? Process {get;private set;}
    public IntPtr Window {get;private set;}
    string? session,target,frame;
    int top;
    volatile bool disposed;
    public bool Running=>!disposed && Process is {HasExited:false};
    public event Action? Closed;
    public event Action? SignInRequested;
    public Func<bool,string[]>? ChooseFiles {get;set;}
    SynchronizationContext? ui;
    int choosing;

    public bool Allowed(string raw){
        if(!Uri.TryCreate(raw,UriKind.Absolute,out var url)||url.Scheme!="https"||!url.IsDefaultPort||
           url.Host!=(gpt?"chatgpt.com":"gemini.google.com")||url.UserInfo!="")return false;
        var path=Uri.UnescapeDataString(url.PathAndQuery+url.Fragment);
        if(Regex.IsMatch(path,@"temporary|temp[-_]?chat|incognito|ephemeral|/(settings|auth|logout)([/?#]|$)|%[a-fA-F0-9]{2}",RegexOptions.IgnoreCase))return false;
        return Regex.IsMatch(url.AbsolutePath,gpt?@"^/(?:$|(?:c|g|project|share|library|search|canvas)(?:/|$))"
            :@"^/(?:u/\d+/)?(?:$|(?:app|gem|share)(?:/|$))");
    }
    async Task<JsonElement> Send(string method,object? args=null,bool page=false){
        ObjectDisposedException.ThrowIf(disposed,this);
        int id=Interlocked.Increment(ref counter);
        var reply=new TaskCompletionSource<JsonElement>(TaskCreationOptions.RunContinuationsAsynchronously);
        pending[id]=reply;
        try{
            var payload=new Dictionary<string,object?>{{"id",id},{"method",method},{"params",args??new{}}};
            if(page)payload["sessionId"]=session;
            var bytes=Encoding.UTF8.GetBytes(JsonSerializer.Serialize(payload)+"\0");
            await Task.Run(()=>{lock(send)send.Write(bytes);}).WaitAsync(TimeSpan.FromSeconds(6));
            return await reply.Task.WaitAsync(TimeSpan.FromSeconds(method is "Runtime.evaluate" or "Page.navigate"?30:12));
        }catch(TimeoutException ex){
            throw new TimeoutException($"Chrome did not respond to {method}.",ex);
        }finally{pending.TryRemove(id,out _);}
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
                    using var json=JsonDocument.Parse(message.GetBuffer().AsMemory(0,(int)message.Length));
                    var packet=json.RootElement;
                    if(packet.TryGetProperty("id",out var id)){
                        if(pending.TryGetValue(id.GetInt32(),out var wait)){
                            if(packet.TryGetProperty("result",out var result))wait.TrySetResult(result.Clone());
                            else wait.TrySetException(new IOException(packet.GetProperty("error").GetProperty("message").GetString()));
                        }
                    }else if(packet.TryGetProperty("method",out var name))Handle(name.GetString(),packet.GetProperty("params"));
                    message.SetLength(0);pos=end+1;
                }
            }
        }catch(Exception e){if(!disposed)Program.Log(e);}
        finally{
            foreach(var p in pending.Values)p.TrySetException(new IOException("Chrome closed. Close any remaining Spartan sign-in windows and retry."));
            if(!disposed)Closed?.Invoke();
        }
    }
    async void Handle(string? method,JsonElement args){
        try{
            if(method=="Runtime.bindingCalled" && SignInRequested!=null &&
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
            }else if(method=="Fetch.requestPaused"){
                var requestId=args.GetProperty("requestId").GetString();
                var raw=args.GetProperty("request").GetProperty("url").GetString()!;
                bool main=args.GetProperty("frameId").GetString()==frame;
                // Secondary frames cannot replace the primary study page.
                bool permitted=Allowed(raw)||(!main && Uri.TryCreate(raw,UriKind.Absolute,out var u) && u.Scheme=="https"
                    && (u.Host is "accounts.google.com" or "challenges.cloudflare.com" or "www.google.com" ||
                        u.Host.EndsWith(".googleusercontent.com")||u.Host.EndsWith(".oaiusercontent.com")));
                if(permitted)await Send("Fetch.continueRequest",new{requestId},true);
                else await Send("Fetch.failRequest",new{requestId,errorReason="BlockedByClient"},true);
            }else if(method=="Page.navigatedWithinDocument" && args.GetProperty("frameId").GetString()==frame &&
                     !Allowed(args.GetProperty("url").GetString()!))await Navigate(Home);
            else if(method=="Page.frameNavigated"){
                var f=args.GetProperty("frame");
                if(!f.TryGetProperty("parentId",out _)){
                    frame=f.GetProperty("id").GetString();
                    string url=f.GetProperty("url").GetString()!;
                    if(!Allowed(url) && url!="about:blank" && !url.StartsWith("chrome-error:"))await Navigate(Home);
                }
            }
        }catch(Exception e){if(Running)Program.Log(e);}
    }
    public Task<JsonElement> Navigate(string url)=>Send("Page.navigate",new{url},true);
#if DEBUG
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
    public async Task Start(Panel host,string? initial=null){
        ui=SynchronizationContext.Current;
        Directory.CreateDirectory(Profile);
        lock(launch){
            string pipes=send.GetClientHandleAsString()+","+receive.GetClientHandleAsString();
            Process=Native.Spawn($"{Flags} --remote-debugging-pipe --remote-debugging-io-pipes={pipes} "+
                "--disable-extensions --disable-session-crashed-bubble --window-size=1000,800 --app=about:blank",
                exe:Browser,inherit:true);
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
        await Send("Target.setAutoAttach",new{autoAttach=true,waitForDebuggerOnStart=true,flatten=true,
            filter=new[]{new{type="page",exclude=false}}});
        await Send("Browser.setDownloadBehavior",new{behavior="deny"});
        await Send("Page.enable",page:true);
        if(ChooseFiles!=null)
            await Send("Page.setInterceptFileChooserDialog",new{enabled=true},true);
        var tree=await Send("Page.getFrameTree",page:true);
        frame=tree.GetProperty("frameTree").GetProperty("frame").GetProperty("id").GetString();
        if(SignInRequested!=null){
            const string worldName="SpartanSetup";
            await Send("Runtime.enable",page:true);
            await Send("Runtime.addBinding",new{name="spartanSignIn",executionContextName=worldName},true);
            await Send("Page.addScriptToEvaluateOnNewDocument",new{worldName,
                source=File.ReadAllText(Path.Combine(AppContext.BaseDirectory,"web","signin.js"))},true);
        }
        await Send("Page.addScriptToEvaluateOnNewDocument",new{source=File.ReadAllText(Path.Combine(AppContext.BaseDirectory,"web","guard.js"))},true);
        await Send("Fetch.enable",new{patterns=new[]{new{resourceType="Document",requestStage="Request"}}},true);
        for(int i=0;i<80 && Running;i++){
            Process.Refresh();
            Window=Process.MainWindowHandle;
            if(Window!=0)break;
            await Task.Delay(100);
        }
        if(Window==0)throw new IOException("Chrome did not provide a workspace window.");
        top=Math.Clamp((await Evaluate("Math.ceil((outerHeight-innerHeight)*devicePixelRatio)")).GetInt32(),30,240);
        Native.ChangeStyle(Window,-16,(Native.Style(Window,-16)&~unchecked((int)0x80CF0000))|0x40000000);
        Native.SetParent(Window,host.Handle);
        if(Native.GetParent(Window)!=host.Handle)throw new IOException("Unable to attach Chrome.");
        Resize(host);
        Native.ShowWindow(Window,Native.IsIconic(Window)?9:4);
        await Task.Delay(200);
        var client=(await Evaluate("Math.round(innerHeight*devicePixelRatio)")).GetInt32();
        if(client>0)top=Math.Clamp(top+host.Height-client,24,250);
        Resize(host);
        var response=await Navigate(initial!=null && Allowed(initial)?initial:Home);
        if(response.TryGetProperty("errorText",out var err))throw new IOException(err.GetString());
    }
    public void Resize(Panel host){
        if(Window!=0 && Running)Native.SetWindowPos(Window,0,0,-top,host.ClientSize.Width,host.ClientSize.Height+top,0x34);
    }
    public async Task Shutdown(){
        if(Running)try{await Send("Browser.close").WaitAsync(TimeSpan.FromSeconds(2));}catch{}
        if(Running)try{await Process!.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(2));}catch{}
        Dispose();
    }
    public void Dispose(){
        if(disposed)return;
        disposed=true;
        try{if(Process is {HasExited:false})Process.Kill();}catch(Exception e){Program.Log(e);}
        send.Dispose();receive.Dispose();Process?.Dispose();
    }
}
