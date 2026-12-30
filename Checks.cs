#if DEBUG
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace Spartan;
internal static class Checks
{
    public static string? IsolatedRoot=>Guid.TryParse(Environment.GetEnvironmentVariable("SPARTAN_CHECK_ID"),out var guid)
        ?Path.Combine(Path.GetTempPath(),"Spartan-tests-"+guid.ToString("N")):null;
    static string Report=>Path.Combine(AppContext.BaseDirectory,"checks.txt");
    static void Note(string text)=>File.AppendAllText(Report,text+Environment.NewLine);
    static void Assert(bool ok,string text){
        if(!ok)throw new InvalidOperationException(text);
        Note("OK "+text);
    }
    public static int Run(bool signInOnly=false,bool inputOnly=false){
        File.WriteAllText(Report,"Spartan development checks\n");
        var root=Path.Combine(Path.GetTempPath(),"Spartan-tests-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        IntPtr desk=0;
        try{
            var now=DateTimeOffset.UtcNow;
            var item=new Session(Guid.NewGuid(),now,now.AddSeconds(10));
            var file=Path.Combine(root,"session.json");
            File.WriteAllText(file,JsonSerializer.Serialize(item));
            Assert(Session.Read(file,now.AddSeconds(6))==item,"Reopen keeps absolute deadline");
            Assert(Session.Read(file,item.End)==null && Session.Read(file,now.AddSeconds(-1))==null,"Expiry and clock rollback");
            Assert(!(item with{End=now.AddMinutes(51)}).Active(now),"Reject excessive duration");
            File.WriteAllText(file,"{");Assert(Session.Read(file,now)==null,"Invalid state fails open");
            using var a=new ChromePane(true,root);
            using var b=new ChromePane(false,root);
            Assert(a.Allowed("https://chatgpt.com/c/123")&&b.Allowed("https://gemini.google.com/u/0/app/abc"),"Conversation URLs");
            const string widget="https://chatgpt.com/cdn-cgi/challenge-platform/widget";
            Assert(a.DocumentAllowed(widget,false) && !a.DocumentAllowed(widget,true) && !b.DocumentAllowed(widget,false)
                && !a.DocumentAllowed("https://chatgpt.com/cdn-cgi/other",false)
                && !a.DocumentAllowed("https://challenges.cloudflare.com/",true),"Verification documents limited to permitted frames");
            const string helper="https://gemini.google.com/_/bscframe";
            const string runner="https://cdn.platform.openai.com/deployments/dil/v1/runner.html";
            Assert(a.DocumentAllowed(runner,false) && !a.DocumentAllowed(runner,true) &&
                !b.DocumentAllowed(runner,false) &&
                !a.DocumentAllowed(runner.Replace("cdn.platform.openai.com","evil.openai.com"),false) &&
                !a.DocumentAllowed(runner.Replace("runner.html","other.html"),false) &&
                !a.DocumentAllowed(runner.Replace("https:","http:"),false),
                "ChatGPT renderer limited to the exact HTTPS frame host and runner");
            Assert(b.DocumentAllowed(helper+"?test=1",false) &&
                b.DocumentAllowed("https://gemini.google.com/u/0/_/bscframe?test=1",false) &&
                !b.DocumentAllowed(helper,true) &&
                !b.DocumentAllowed("https://gemini.google.com/u/0/_/bscframe",true) &&
                b.DocumentAllowed("https://ogs.google.com/u/0/widget/app",false) &&
                !b.DocumentAllowed("https://ogs.google.com/u/0/widget/app",true) &&
                !a.DocumentAllowed("https://ogs.google.com/u/0/widget/app",false) &&
                !a.DocumentAllowed(helper,false) && !b.DocumentAllowed(helper+"/other",false) &&
                !b.DocumentAllowed("https://gemini.google.com/_/other",false) &&
                !b.DocumentAllowed("https://gemini.google.com:8443/_/bscframe",false) &&
                !b.DocumentAllowed("http://gemini.google.com/_/bscframe",false),
                "Gemini helper is restricted to the exact HTTPS subframe path");
            foreach(string raw in new[]{"https://chatgpt.com.evil.com/","file:///foo","chrome://settings","https://gemini.google.com/app?temporary-chat=true",
                "https://chatgpt.com/?%74emporary-chat=true","https://gemini.google.com/settings","http://chatgpt.com/","https://chatgpt.com:81/","https://chatgpt.com@evil.com/"}){
                Assert(!a.Allowed(raw)&&!b.Allowed(raw),"Denied "+raw);
            }
            using var first=item.Signal("stop");using var second=item.Signal("stop");
            first.Set();Assert(second.WaitOne(100),"Emergency signal");
            string name="SpartanTest-"+Guid.NewGuid().ToString("N");
            if(inputOnly){
                Environment.SetEnvironmentVariable("SPARTAN_CHECK_ID",Path.GetFileName(root)["Spartan-tests-".Length..]);
                File.WriteAllText(Path.Combine(root,"input.test"),"");
                File.WriteAllText(Path.Combine(root,"layout.json"),JsonSerializer.Serialize(new LayoutState(0,1,true)));
            }
            desk=Native.StudyDesktop(name);
            var job=Native.WorkspaceJob();
            try{
                using var p=Native.Spawn($"--exercise \"{root}\" {name}"+(signInOnly?" signin":""),name,job:job);
                if(!p.WaitForExit(175000))throw new TimeoutException("Hidden test desktop timeout");
                Assert(p.ExitCode==0,"Hidden Win32 desktop child");
            }finally{Native.CloseHandle(job);}
            if(signInOnly || inputOnly)return 0;
            File.WriteAllText(Path.Combine(root,"layout.json"),JsonSerializer.Serialize(new LayoutState()));
            Environment.SetEnvironmentVariable("SPARTAN_CHECK_ID",Path.GetFileName(root)["Spartan-tests-".Length..]);
            CheckGuard(root,false);
            CheckGuard(root,true);
            return 0;
        }catch(Exception e){Note(e.ToString());return 1;}
        finally{
            if(desk!=0)Native.CloseDesktop(desk);
            for(int i=0;i<30;i++){
                try{Directory.Delete(root,true);break;}
                catch(IOException){Thread.Sleep(300);}
                catch(UnauthorizedAccessException){Thread.Sleep(300);}
            }
            if(Directory.Exists(root))Note("Temporary test profile still in use: "+root);
        }
    }
    // --resume, --lifeline and --study are the actual three processes. No Run registration,
    // no input desktop switch and no access to the regular application profile.
    static void CheckGuard(string root,bool emergency){
        var file=Path.Combine(root,"session.json");
        var ready=Path.Combine(root,"ready.txt");
        File.WriteAllText(ready,"");
        var now=DateTimeOffset.UtcNow;
        var s=new Session(Guid.NewGuid(),now,now.AddSeconds(emergency?60:16));
        File.WriteAllText(file,JsonSerializer.Serialize(s));
        using var stop=s.Signal("stop");
        using var guard=Native.Spawn("--resume");
        try{
            int[] Children(){
                try{return File.ReadAllLines(ready).Select(int.Parse).ToArray();}catch(IOException){return [];}
            }
            Assert(SpinWait.SpinUntil(()=>Children().Length==1,10000),"Resumed in isolated desktop");
            if(emergency)stop.Set();
            else{
                using var shell=Process.GetProcessById(Children()[0]);
                Assert(shell.ProcessName=="Spartan" && shell.MainModule!.FileName==Environment.ProcessPath,"Test shell identity");
                shell.Kill();
                Assert(SpinWait.SpinUntil(()=>Children().Length==2,7500),"Automatically relaunched test shell");
                Assert(Session.Read(file,DateTimeOffset.UtcNow)==s,"Original deadline unchanged");
            }
            var finished=guard.WaitForExit(24000);
            Assert(finished && guard.ExitCode==0 && !File.Exists(file),
                $"Guard cleaned up (exit {(finished?guard.ExitCode.ToString():"timeout")}, session file present: {File.Exists(file)})");
            Assert(emergency?DateTimeOffset.UtcNow<s.End:DateTimeOffset.UtcNow>=s.End,emergency?"Emergency release":"Automatic expiry");
        }finally{stop.Set();guard.WaitForExit(5000);}
    }
    public static int FocusSites(){
        File.WriteAllText(Report,"Setup to focus on separate hidden desktops\n");
        Environment.SetEnvironmentVariable("SPARTAN_CHECK_ID",Guid.NewGuid().ToString());
        var root=IsolatedRoot!;
        Directory.CreateDirectory(root);
        var name="SpartanTest-"+Guid.NewGuid().ToString("N");
        var desktop=Native.StudyDesktop(name);
        try{
            File.WriteAllText(Path.Combine(root,"sites.test"),"");
            File.WriteAllText(Path.Combine(root,"layout.json"),JsonSerializer.Serialize(new LayoutState(0,1,true)));
            var job=Native.WorkspaceJob();
            try{
                using var setup=Native.Spawn($"--exercise \"{root}\" {name}",name,job:job);
                Assert(setup.WaitForExit(100000) && setup.ExitCode==0,"Setup closed");
            }finally{Native.CloseHandle(job);}
            var now=DateTimeOffset.UtcNow;
            var session=new Session(Guid.NewGuid(),now,now.AddMinutes(5));
            File.WriteAllText(Path.Combine(root,"session.json"),JsonSerializer.Serialize(session));
            using var stop=session.Signal("stop");
            using var guard=Native.Spawn("--resume");
            try{
                var finished=guard.WaitForExit(140000);
                var passed=File.Exists(Path.Combine(root,"passed"));
                Assert(finished && guard.ExitCode==0 && passed,$"Both sites responsive during focus (finished={finished}, exit={(finished?guard.ExitCode.ToString("X"):"timeout")}, passed={passed})");
            }finally{stop.Set();guard.WaitForExit(10000);}
            return 0;
        }catch(Exception e){Note(e.ToString());return 1;}
        finally{
            Native.CloseDesktop(desktop);
            var log=Path.Combine(root,"errors.log");
            if(File.Exists(log))Note(File.ReadAllText(log));
            for(int i=0;i<30;i++){
                try{Directory.Delete(root,true);break;}
                catch(Exception e) when(e is IOException or UnauthorizedAccessException){Thread.Sleep(300);}
            }
        }
    }
    public static void Probe(Shell form,Session session){
        form.Shown+=async(_,_)=>{
            try{
                await ProbeSites(form,true);
                File.WriteAllText(Path.Combine(Session.Root,"passed"),"");
            }catch(Exception e){Note(e.ToString());}
            finally{using var stop=session.Signal("stop");stop.Set();}
        };
    }
    static async Task ProbeSites(Shell form,bool focus){
        Note(focus?"Focus":"Setup");
        async Task Check(int i){
            var name=i==0?"ChatGPT":"Gemini";
            await WaitUntil(()=>!form.Busy(i),name+" loaded");
            var pane=form.Pane(i);
            var browser=form.Browser(i)??throw new IOException(name+" "+pane.Controls[0].Text);
            for(int n=0;n<100;n++){
                var status=await browser.Evaluate("[location.origin,document.readyState,document.visibilityState,innerWidth,innerHeight,!!document.querySelector('button,input,textarea,[contenteditable]')]");
                if(i==0 && n%15==5)Note("ChatGPT composer status: "+await browser.ChatStatus());
                if(n%15==0)Note(name+" "+status+" minimized before/after hosting="+browser.MinimizedBeforeHosting+"/"+Native.IsIconic(browser.Window));
                if(status[0].GetString()==new Uri(browser.Home).GetLeftPart(UriPartial.Authority) &&
                   status[1].GetString()!="loading" && status[5].GetBoolean() && (i!=0 || await browser.ChatStatus()=="ready")){
                    Note($"{name} host {browser.BeforeNavigationMs} ms, initial {browser.InitialScheme}, ready {browser.Started.ElapsedMilliseconds} ms; navigation start to first byte, DOM ready, now (ms) "+
                        await browser.Evaluate("(()=>{let n=performance.getEntriesByType('navigation')[0];return [n?.responseStart,n?.domInteractive,performance.now()].map(Math.round)})()"));
                    Assert(!browser.MinimizedBeforeHosting,name+" was not minimized during focus startup");
                    Assert(Native.GetParent(browser.Window)==pane.Handle && Native.IsWindowVisible(browser.Window) &&
                        !Native.IsIconic(browser.Window) && status[2].GetString()=="visible" && status[3].GetInt32()>100 &&
                        status[4].GetInt32()>100,name+" visible "+status);
                    await browser.Evaluate("window.__spartanFrame=false; requestAnimationFrame(()=>window.__spartanFrame=true)");
                    for(int j=0;j<30;j++){
                        await Task.Delay(150);
                        if((await browser.Evaluate("!!window.__spartanFrame")).GetBoolean()){Note(name+" frame rendered");return;}
                    }
                    throw new IOException(name+" did not render an animation frame");
                }
                await Task.Delay(300);
            }
            throw new IOException(name+" did not render controls");
        }
        async Task CheckPdf(){
            await WaitUntil(()=>!form.Busy(2),"PDF ready");
            Assert(form.Pane(2).Visible && form.Pane(2).Controls[0] is LocalPane,"PDF loaded");
        }
        if(focus){
            await Task.WhenAll(Check(0),CheckPdf());
            form.Choose(2);form.Choose(1);
        }
        await Task.WhenAll(Check(0),Check(1));
        await WaitUntil(()=>form.Browser(1)?.GeminiFrameLoaded==true,"Gemini internal frame loaded");
        form.Choose(1);form.Choose(2);
        await CheckPdf();
        if(!focus)return;
        form.Choose(1);
        await Task.Delay(600);
        await Check(1);
    }
    static void CheckSnip(Form owner,string root){
        Assert(Shell.SnipShortcut(Keys.PrintScreen,false,false) && Shell.SnipShortcut(Keys.S,true,true)
            && !Shell.SnipShortcut(Keys.S,false,true) && !Shell.SnipShortcut(Keys.S,true,false),"Screenshot shortcuts isolated from Windows Search");
        using var test=new Bitmap(640,320);
        using(var g=Graphics.FromImage(test))g.Clear(Color.Gold);
        test.SetPixel(20,30,Color.Blue);
        using var snip=new Snip(test,owner.Location);
        using var timeout=new System.Windows.Forms.Timer{Interval=4000};
        timeout.Tick+=(_,_)=>snip.Close();
        snip.Shown+=(_,_)=>{
            timeout.Start();
            Native.PostMessage(snip.Handle,0x201,1,(140<<16)|240);
            Native.PostMessage(snip.Handle,0x200,1,(30<<16)|20);
            Native.PostMessage(snip.Handle,0x202,0,(30<<16)|20);
        };
        Assert(snip.ShowDialog(owner)==DialogResult.OK,"Reverse drag accepted");
        timeout.Stop();
        using var crop=snip.Crop();
        using var png=new MemoryStream();
        var transfer=Snip.ClipboardImage(crop,png);
        using var decoded=new Bitmap((Stream)transfer.GetData("PNG",false)!);
        Assert(transfer.ContainsImage() && decoded.Size==crop.Size,"Clipboard payload includes a bitmap and decodable PNG");
        Assert(crop.Size==new Size(220,110) && crop.GetPixel(0,0).ToArgb()==Color.Blue.ToArgb()
            && crop.GetPixel(120,40).ToArgb()==Color.Gold.ToArgb(),"Screenshot preserves selected pixels without overlay");
        var path=Snip.SavePng(crop,root);
        using var saved=new Bitmap(path);
        Assert(saved.Size==crop.Size && StudyFiles.Eligible(path),"Screenshot PNG can be attached");
        Assert(Snip.RegionOf(new(-12,-8),new(100,999),test.Size)==new Rectangle(0,0,100,320),"Crop limited to workspace");
    }
    [DllImport("user32.dll")] static extern IntPtr GetLastActivePopup(IntPtr owner);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int GetWindowText(IntPtr window,System.Text.StringBuilder title,int capacity);
    [DllImport("user32.dll")] static extern IntPtr GetDlgItem(IntPtr dialog,int id);
    static async Task CheckStartPrompt(Shell form){
        // about:blank deliberately reports "loading" even with a usable editor.
        var chat=form.Browser(0)!;
        Assert(form.Pane(0).Visible && await chat.ChatStatus()=="loading","Unknown editor in visible ChatGPT pane");
        var start=form.Controls.OfType<Panel>().SelectMany(p=>p.Controls.OfType<Button>()).Single(b=>b.Text=="Start focus");
        using var cancel=new System.Windows.Forms.Timer{Interval=75};
        var closed=new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        cancel.Tick+=(_,_)=>{
            var dialog=GetLastActivePopup(form.Handle);
            if(dialog==0 || dialog==form.Handle || Native.GetParent(dialog)!=form.Handle || !Native.IsWindowVisible(dialog))return;
            var title=new System.Text.StringBuilder(100);
            GetWindowText(dialog,title,title.Capacity);
            // Only click Cancel or No, never confirm a session or browser handoff.
            var button=GetDlgItem(dialog,2);
            if(button==0)button=GetDlgItem(dialog,7);
            if(button!=0 && Native.PostMessage(button,0x00F5,0,0)){
                cancel.Stop();
                closed.TrySetResult(title.ToString());
            }
        };
        cancel.Start();
        form.BeginInvoke(start.PerformClick);
        var caption=await closed.Task.WaitAsync(TimeSpan.FromSeconds(8));
        await Task.Delay(150);
        Assert(caption=="Start focus" && form.Enabled && form.LoginWindow(0)==0 && chat.Running &&
            form.Browser(0)==chat && Session.Current()==null,
            $"{Session.Duration.TotalMinutes} min: Start focus shows timer confirmation, Cancel preserves ChatGPT without opening Chrome (dialog '{caption}')");
    }
    static void CheckToolbar(Shell form){
        var original=form.ClientSize;
        try{
            foreach(int width in new[]{704,860,1099,1100,1209,1210,1440}){
                form.ClientSize=new Size(width,original.Height);
                var bar=form.Controls.OfType<Panel>().Single(p=>p.Controls.OfType<ToolButton>().Any());
                var items=bar.Controls.Cast<Control>().Where(b=>b.Visible).OrderBy(b=>b.Left).ToArray();
                Assert(items.Length==10 && items.All(b=>bar.ClientRectangle.Contains(b.Bounds))
                    && items.Zip(items.Skip(1)).All(pair=>pair.First.Right<=pair.Second.Left),
                    $"Toolbar controls fit without overlap at {form.ClientSize.Width}px");
            }
        }finally{form.ClientSize=original;}
    }
    static async Task CheckInput(Shell form){
        await WaitUntil(()=>!form.Busy(0) && !form.Busy(1),"Both offline editors loaded");
        CheckToolbar(form);
        // Let the newly created textarea and rich-text editor reach the compositor.
        await Task.Delay(350);
        int count=0;
        foreach(int i in new[]{0,1,0}){
            var chrome=form.Browser(i)??throw new IOException("Missing browser "+i+" "+form.Pane(i).Controls.Cast<Control>().FirstOrDefault()?.Text);
            if((await chrome.Evaluate("location.href")).GetString()!="about:blank")throw new IOException("Unexpected test document");
            var window=chrome.Window;
            Native.SetFocus(form.Handle);
            bool signaled=false;
            void PointerSignal()=>signaled=true;
            chrome.FocusRequested+=PointerSignal;
            var point=(200<<16)|120;
            Native.PostMessage(window,0x201,1,point);
            Native.PostMessage(window,0x202,0,point);
            await Task.Delay(450);
            chrome.FocusRequested-=PointerSignal;
            Assert(signaled,"Isolated pointer bridge "+i);
            var focus=Native.GetFocus();
            bool focused=focus==window || Native.IsChild(window,focus);
            Note($"Editor {i}: native focus {focused}, DOM "+await chrome.Evaluate("[document.hasFocus(),document.activeElement.tagName]"));
            if(!focused)continue;
            var size=await chrome.Evaluate("(document.activeElement.value ?? document.activeElement.textContent).length");
            Native.PostMessage(focus,0x100,(int)Keys.Q,0x100001);
            Native.PostMessage(focus,0x101,(int)Keys.Q,unchecked((int)0xc0100001));
            await Task.Delay(300);
            var length=await chrome.Evaluate("(document.activeElement.value ?? document.activeElement.textContent).length");
            if(length.GetInt32()==size.GetInt32()+1)count++;
        }
        Assert(count==3,"Native typing in both panes after toolbar focus and switching");
        form.Choose(1);
        var right=form.Browser(1)!.Window;
        Assert(Native.GetFocus()==right || Native.IsChild(right,Native.GetFocus()),"Toolbar selection returns keyboard focus to Chrome");
        await CheckStartPrompt(form);
        form.Choose(0);
        form.Toggle();
        await CheckStartPrompt(form);
        form.Toggle();
        await CheckStream(form.Browser(1)!);
        foreach(int i in new[]{0,1}){
            form.Choose(i);
            await CheckVoice(form.Browser(i)!);
        }
        var gemini=form.Browser(1)!;
        Assert(await gemini.CheckInputAfterNavigation(),"Gemini isolated focus and sign-in after two document changes");
        Assert(await gemini.CheckTab(),"Gemini closes an extra tab with reduced event traffic");
        var blocked=await gemini.Navigate("https://example.invalid/");
        Assert(blocked.TryGetProperty("errorText",out _),"Gemini rejects an outbound document");
    }
    static async Task CheckVoice(ChromePane chrome){
        await chrome.OpenStreamFixture();
        // The fake button on the locally fulfilled fixture exercises the real
        // isolated toolbar script. The browser uses a simulated audio device.
        if(!(await chrome.Evaluate("document.title==='Stream test'")).GetBoolean())
            throw new IOException("Missing simulated voice fixture");
        await chrome.Evaluate("""
            window.mic='pending';
            const voice=document.createElement('button');
            voice.ariaLabel=location.hostname==='chatgpt.com'?'Start Voice':'Use microphone';
            document.body.append(voice);
            voice.onclick=()=>navigator.mediaDevices.getUserMedia({audio:true,video:false}).then(stream=>{
              const track=stream.getAudioTracks()[0];
              const live=track?.readyState==='live';
              stream.getTracks().forEach(t=>t.stop());
              window.mic=live && track.readyState==='ended'?'ok':'failed';
              voice.ariaLabel='Stop voice';
            }).catch(e=>window.mic=e.name);
            true
            """);
        var status=await chrome.StartVoice();
        string? mic=null;
        for(int i=0;i<60;i++){
            await Task.Delay(100);
            mic=(await chrome.Evaluate("window.mic")).GetString();
            if(mic!="pending")break;
        }
        Assert(mic=="ok" && status=="changed",chrome.Home+" fixture opened and released a simulated microphone on the private desktop ("+mic+", "+status+")");
    }
    // Use only the isolated blank editor. Hold back chunk two until Chrome has
    // seen chunk one, so a browser buffering the entire reply would fail.
    static async Task CheckStream(ChromePane chrome){
        using var server=new TcpListener(IPAddress.Loopback,0);
        server.Start();
        var port=((IPEndPoint)server.LocalEndpoint).Port;
        using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var token=deadline.Token;
        var load=chrome.OpenStreamFixture(port);
        using(var page=await WithData(server,token)){
            using var conn=page.GetStream();
            using var headers=new StreamReader(conn);
            Assert(await headers.ReadLineAsync(token)=="GET /fixture HTTP/1.1","Local page requested");
            while(await headers.ReadLineAsync(token) is {Length:>0}){}
            await conn.WriteAsync("HTTP/1.1 200 OK\r\nContent-Type: text/html\r\nConnection: close\r\n\r\n<!doctype html><link rel=icon href=data:,><title>Stream test</title>"u8.ToArray(),token);
        }
        await load;
        await chrome.Evaluate("""
            window.reply='';
            (async()=>{
              const r=await fetch('/stream',{method:'POST',redirect:'error'});
              for await (const part of r.body.pipeThrough(new TextDecoderStream())) window.reply+=part;
              window.reply+='!';
            })().catch(()=>window.reply='failed');
            true
            """);
        using var client=await WithData(server,token);
        using var socket=client.GetStream();
        using var reader=new StreamReader(socket);
        var firstLine=await reader.ReadLineAsync(token);
        Assert(firstLine=="POST /stream HTTP/1.1",$"Gemini pane sent local POST ({firstLine})");
        while(await reader.ReadLineAsync(token) is {Length:>0}){}
        await socket.WriteAsync(System.Text.Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\n"+
            "Content-Type: text/event-stream\r\nTransfer-Encoding: chunked\r\nConnection: close\r\n\r\n3\r\none\r\n"),token);
        async Task Expect(string expected){
            while((await chrome.Evaluate("window.reply")).GetString()!=expected)await Task.Delay(50,token);
            Note("OK Gemini pane received "+expected);
        }
        await Expect("one");
        await socket.WriteAsync("3\r\ntwo\r\n0\r\n\r\n"u8.ToArray(),token);
        await Expect("onetwo!");
        // Exercise a long-lived cross-origin XHR separately from the POST.
        // The page must see partial text while the GET is still open.
        using var channel=new TcpListener(IPAddress.Loopback,0);
        channel.Start();
        var other=((IPEndPoint)channel.LocalEndpoint).Port;
        await chrome.Evaluate($$"""
            window.reply='';
            {
              const x=new XMLHttpRequest();
              x.open('GET','http://127.0.0.1:{{other}}/channel');
              x.onprogress=()=>window.reply=x.responseText;
              x.onload=()=>window.reply=x.responseText+'!';
              x.onerror=()=>window.reply='failed';
              x.send();
            }
            true
            """);
        // Chrome can preconnect an extra idle socket before the request.
        static async Task<TcpClient> WithData(TcpListener listener,CancellationToken token){
            var waiting=new List<TcpClient>();
            try{
                while(true){
                    if(listener.Pending())waiting.Add(await listener.AcceptTcpClientAsync(token));
                    if(waiting.Find(c=>c.Available>0) is {} ready){
                        waiting.Remove(ready);
                        return ready;
                    }
                    await Task.Delay(20,token);
                }
            }finally{foreach(var connection in waiting)connection.Dispose();}
        }
        using var back=await WithData(channel,token);
        using var stream=back.GetStream();
        using var request=new StreamReader(stream);
        Assert(await request.ReadLineAsync(token)=="GET /channel HTTP/1.1","Gemini cross-origin GET");
        while(await request.ReadLineAsync(token) is {Length:>0}){}
        await stream.WriteAsync(System.Text.Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\n"+
            $"Access-Control-Allow-Origin: http://127.0.0.1:{port}\r\nContent-Type: text/plain\r\n"+
            "X-Content-Type-Options: nosniff\r\nTransfer-Encoding: chunked\r\nConnection: close\r\n\r\n3\r\none\r\n"),token);
        await Expect("one");
        await stream.WriteAsync("3\r\ntwo\r\n0\r\n\r\n"u8.ToArray(),token);
        await Expect("onetwo!");
    }
    public static int Exercise(string root,string desktop,bool signInOnly=false){
        int exit=1;
        if(!desktop.StartsWith("SpartanTest-") || !Guid.TryParse(desktop["SpartanTest-".Length..],out _) ||
           StudyDesktop.Current(desktop)==0)return 1;
        using var monitor=new System.Windows.Forms.Timer{Interval=100};
        monitor.Tick+=(_,_)=>StudyDesktop.MinimizeBrowsers(StudyDesktop.Current(desktop));
        monitor.Start();
        using var form=new Shell(null,root,chatSetup:signInOnly);
        form.Shown+=async(_,_)=>{
            try{
                if(root==IsolatedRoot && File.Exists(Path.Combine(root,"input.test"))){
                    monitor.Stop();
                    await CheckInput(form);
                    exit=0;
                    return;
                }
                if(root==IsolatedRoot && File.Exists(Path.Combine(root,"sites.test"))){
                    monitor.Stop();
                    await ProbeSites(form,false);
                    exit=0;
                    return;
                }
                if(signInOnly){
                    monitor.Stop();
                    await WaitUntil(()=>form.LoginWindow(0)!=0 && form.Pane(0).Controls.OfType<TableLayoutPanel>()
                        .Any(panel=>panel.Controls.OfType<Button>().Any(b=>b.Text=="Show Chrome")),"Direct ChatGPT setup window opened");
                    Assert(form.Browser(0)==null && form.Pane(0).Visible,"Direct setup uses standard Chrome first");
                    Native.PostMessage(form.LoginWindow(0),0x10,0,0);
                    await WaitUntil(()=>!form.Busy(0) && form.Browser(0)?.Running==true,"Direct setup returned to hosted ChatGPT");
                    for(int i=0;i<2;i++){
                        var service=i==0?"ChatGPT":"Gemini";
                        form.Choose(i);
                        var initial=form.Browser(i)!;
                        await WaitUntil(()=>initial.Window!=0 && Native.GetParent(initial.Window)==form.Pane(i).Handle,service+" initial pane");
                        await WaitUntil(()=>!form.Busy(i),service+" setup ready");
                        Button? ActionButton()=>form.Pane(i).Controls.OfType<TableLayoutPanel>()
                            .SelectMany(p=>p.Controls.OfType<Button>()).SingleOrDefault();
                        if(i==0){
                            form.ShowChatVerification();
                            var verify=ActionButton()!;
                            Assert(verify.Visible && verify.AccessibleName=="Verify in Chrome" && form.LoginWindow(0)==0,
                                "Verification handoff waits for a user click");
                            verify.PerformClick();
                        }else _=form.Login(i);
                        await WaitUntil(()=>form.LoginWindow(i)!=0 && ActionButton()?.Text=="Show Chrome",service+" standard Chrome window");
                        Assert(!initial.Running,service+" study browser released its profile");
                        var window=form.LoginWindow(i);
                        Native.ShowWindowAsync(window,6);
                        await WaitUntil(()=>Native.IsIconic(window),service+" test sign-in window minimized");
                        ActionButton()!.PerformClick();
                        await WaitUntil(()=>!Native.IsIconic(window) && Native.IsWindowVisible(window) && form.LoginWindow(i)==window,
                            service+" Show Chrome restored the same sign-in window");
                        // Close our disposable window without touching any authentication controls.
                        Native.PostMessage(form.LoginWindow(i),0x10,0,0);
                        await WaitUntil(()=>!form.Busy(i),service+" sign-in window closed and pane reloaded");
                        var resumed=form.Browser(i);
                        Assert(resumed!=null && resumed!=initial && resumed.Running && resumed.Window!=0 &&
                            Native.GetParent(resumed.Window)==form.Pane(i).Handle,service+" returned to hosted pane");
                    }
                    exit=0;
                    return;
                }
                CheckSnip(form,root);
                form.Toggle();
                Assert(form.Pane(2).Visible&&form.Pane(3).Visible && form.Pane(2).Right<form.Pane(3).Left,"PDF and whiteboard split");
                int width=form.Pane(2).Width;
                form.Width+=120;
                Assert(form.Pane(2).Width>width,"Split layout resizes");
                for(int i=2;i<=3;i++){
                    string result="";
                    for(int n=0;n<80;n++){
                        await Task.Delay(150);
                        if(form.Pane(i).Controls[0] is not LocalPane pane)throw new IOException(form.Pane(i).Controls[0].Text);
                        if(pane.CoreWebView2==null)continue;
                        result=await pane.ExecuteScriptAsync("document.querySelector('#board,#files')?.id || document.body.innerText");
                        if(result is "\"board\"" or "\"files\"")break;
                    }
                    Assert(result==(i==2?"\"files\"":"\"board\""),"Local WebView2 "+result);
                    if(i==3){
                        var board=(LocalPane)form.Pane(3).Controls[0];
                        for(int n=0;n<40;n++){
                            if(await board.ExecuteScriptAsync("document.querySelector('#saved')?.textContent==='Saved'")=="true")break;
                            await Task.Delay(100);
                        }
                        await board.ExecuteScriptAsync("document.querySelector('#add-page').click()");
                        bool ready=false;
                        for(int n=0;n<40 && !ready;n++){
                            await Task.Delay(100);
                            ready=await board.ExecuteScriptAsync("document.querySelector('#page').value==='1' && document.querySelector('#saved').textContent==='Saved'")=="true";
                        }
                        Assert(ready,"Second whiteboard page saved in WebView2");
                    }
                }
                form.Choose(3);form.Toggle();
                Assert(form.Pane(3).Visible && !form.Pane(2).Visible,"Single pane");
                int passed=0;
                for(int i=0;i<2;i++){
                    try{
                        form.Choose(i);
                        await Task.Delay(3500);
                        for(int n=0;n<120;n++){
                            if(form.Pane(i).Controls.Count>0)throw new IOException(form.Pane(i).Controls[0].Text);
                            var browser=form.Browser(i);
                            if(browser?.Window!=0 && browser!=null){
                                JsonElement status;
                                try{
                                    status=await browser.Evaluate("[location.origin,document.title,document.readyState,innerWidth,innerHeight,!!document.querySelector('button,input,textarea,[contenteditable]')]");
                                }catch(IOException e) when(e.Message.Contains("navigated") && browser.Running && n<20){
                                    await Task.Delay(300);
                                    continue;
                                }catch(TimeoutException) when(n<5){
                                    Note("Browser busy during page load, retrying readiness check");
                                    continue;
                                }
                                if(n%10==0)Note(status.ToString());
                                if(status[0].GetString()==new Uri(browser.Home).GetLeftPart(UriPartial.Authority) &&
                                    status[2].GetString()!="loading" && status[5].GetBoolean() && (i!=0 || await browser.ChatStatus()=="ready")){
                                    Assert(Native.GetParent(browser.Window)==form.Pane(i).Handle,"Hosted "+status);
                                    Assert(!Native.IsIconic(browser.Window) && Native.IsWindowVisible(browser.Window),"Hosted window remains visible during browser checks");
                                    Assert((await browser.Evaluate("window.open('https://example.com')===null")).GetBoolean(),"New window blocked");
                                    Assert(await browser.CheckTab(),"Additional browser target closed");
                                    var blocked=await browser.Navigate("https://example.invalid/");
                                    Assert(blocked.TryGetProperty("errorText",out var error)&&error.GetString()!.Contains("BLOCKED_BY_CLIENT"),
                                        "Document intercepted "+blocked);
                                    Assert(await browser.CheckPicker(),"Study attachment interception on local blank page");
                                    passed++;break;
                                }
                            }
                            await Task.Delay(250);
                        }
                    }catch(Exception e){Note(e.ToString());}
                }
                Assert(passed==2,"Both sites rendered controls in clean profiles (no login)");
                exit=0;
            }catch(Exception e){Note(e.ToString());}
            finally{form.Close();}
        };
        Application.Run(form);
        return exit;
    }
    static async Task WaitUntil(Func<bool> ready,string label){
        var elapsed=Stopwatch.StartNew();
        while(!ready() && elapsed.Elapsed.TotalSeconds<35)await Task.Delay(150);
        Assert(ready(),label);
    }
}
#endif
