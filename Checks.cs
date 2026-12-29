#if DEBUG
using System.Diagnostics;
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
    public static int Run(bool signInOnly=false){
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
            foreach(string raw in new[]{"https://chatgpt.com.evil.com/","file:///foo","chrome://settings","https://gemini.google.com/app?temporary-chat=true",
                "https://chatgpt.com/?%74emporary-chat=true","https://gemini.google.com/settings","http://chatgpt.com/","https://chatgpt.com:81/","https://chatgpt.com@evil.com/"}){
                Assert(!a.Allowed(raw)&&!b.Allowed(raw),"Denied "+raw);
            }
            using var first=item.Signal("stop");using var second=item.Signal("stop");
            first.Set();Assert(second.WaitOne(100),"Emergency signal");
            string name="SpartanTest-"+Guid.NewGuid().ToString("N");
            desk=Native.StudyDesktop(name);
            var job=Native.WorkspaceJob();
            try{
                using var p=Native.Spawn($"--exercise \"{root}\" {name}"+(signInOnly?" signin":""),name,job:job);
                if(!p.WaitForExit(175000))throw new TimeoutException("Hidden test desktop timeout");
                Assert(p.ExitCode==0,"Hidden Win32 desktop child");
            }finally{Native.CloseHandle(job);}
            if(signInOnly)return 0;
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
            Assert(guard.WaitForExit(24000)&&guard.ExitCode==0&&!File.Exists(file),"Guard cleaned up");
            Assert(emergency?DateTimeOffset.UtcNow<s.End:DateTimeOffset.UtcNow>=s.End,emergency?"Emergency release":"Automatic expiry");
        }finally{stop.Set();guard.WaitForExit(5000);}
    }
    public static int Exercise(string root,string desktop,bool signInOnly=false){
        int exit=1;
        if(!desktop.StartsWith("SpartanTest-") || !Guid.TryParse(desktop["SpartanTest-".Length..],out _) ||
           StudyDesktop.Current(desktop)==0)return 1;
        using var monitor=new System.Windows.Forms.Timer{Interval=100};
        monitor.Tick+=(_,_)=>StudyDesktop.MinimizeBrowsers(StudyDesktop.Current(desktop));
        monitor.Start();
        using var form=new Shell(null,root);
        form.Shown+=async(_,_)=>{
            try{
                if(signInOnly){
                    monitor.Stop();
                    for(int i=0;i<2;i++){
                        var service=i==0?"ChatGPT":"Gemini";
                        form.Choose(i);
                        var initial=form.Browser(i)!;
                        await WaitUntil(()=>initial.Window!=0 && Native.GetParent(initial.Window)==form.Pane(i).Handle,service+" initial pane");
                        await WaitUntil(()=>!form.Busy(i),service+" setup ready");
                        var login=form.Login(i);
                        await WaitUntil(()=>form.LoginWindow(i)!=0,service+" standard Chrome window");
                        Assert(!initial.Running,service+" study browser released its profile");
                        // Close our disposable window without touching any authentication controls.
                        Native.PostMessage(form.LoginWindow(i),0x10,0,0);
                        await login.WaitAsync(TimeSpan.FromSeconds(50));
                        var resumed=form.Browser(i);
                        Assert(resumed!=null && resumed!=initial && resumed.Running && resumed.Window!=0 &&
                            Native.GetParent(resumed.Window)==form.Pane(i).Handle,service+" returned to hosted pane");
                    }
                    exit=0;
                    return;
                }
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
                                    status[2].GetString()!="loading" && status[5].GetBoolean()){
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
