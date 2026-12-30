#if DEBUG
using System.Diagnostics;
using System.Text.Json;

namespace Spartan;

// Real study processes on a new desktop. Never activate it or register startup.
internal static class LockdownChecks
{
    static string Report=Path.Combine(AppContext.BaseDirectory,"lockdown.txt");
    static int failures;
    static void Record(bool passed,string label){
        File.AppendAllText(Report,(passed?"PASS ":"FAIL ")+label+Environment.NewLine);
        if(!passed)failures++;
    }
    public static int Run(bool exitOnly=false){
        if(exitOnly)Report=Path.Combine(AppContext.BaseDirectory,"test-exit.txt");
        File.WriteAllText(Report,exitOnly?"Hidden-desktop test exits\n":"Hidden-desktop enforcement checks\n");
        Environment.SetEnvironmentVariable("SPARTAN_CHECK_ID",Guid.NewGuid().ToString());
        string root=Checks.IsolatedRoot!;
        Directory.CreateDirectory(root);
        try{
            File.WriteAllText(Path.Combine(root,"layout.json"),JsonSerializer.Serialize(new LayoutState(3,2)));
            if(!exitOnly){
                CheckRules(root);
                Exercise(root,true);
                Exercise(root,false);
            }
#if SPARTAN_TEST_EXIT
            Exercise(root,false,5);
            Exercise(root,false,50);
#endif
        }catch(Exception e){Record(false,e.ToString());}
        finally{
            for(int i=0;i<45;i++){
                try{Directory.Delete(root,true);break;}
                catch(Exception e) when(e is IOException or UnauthorizedAccessException){Thread.Sleep(400);}
            }
            if(Directory.Exists(root))File.AppendAllText(Report,"Temporary folder in use "+root+"\n");
        }
        return failures==0?0:1;
    }
    static void CheckRules(string root){
        foreach(var key in new[]{Keys.Tab,Keys.Escape,Keys.Space,Keys.F4})
            Record(StudyDesktop.Block(key,false,false,true,false),"Policy Alt+"+key);
        foreach(var key in new[]{Keys.Tab,Keys.D,Keys.R,Keys.E,Keys.X,Keys.S,Keys.Left,Keys.Right,Keys.D1,Keys.I})
            Record(StudyDesktop.Block(key,false,false,false,true),"Policy Win+"+key);
        Record(StudyDesktop.Block(Keys.Escape,true,false,false,false),"Policy Ctrl+Esc");
        Record(!StudyDesktop.Block(Keys.Delete,true,false,true,false),"Allow secure attention");
        Record(!StudyDesktop.Block(Keys.Escape,true,true,false,false),"Allow Task Manager");
        Record(!StudyDesktop.Block(Keys.L,false,false,false,true),"Allow Windows lock");
        Record(!Recovery.Confirmed(TimeSpan.FromSeconds(19),"123456","123456"),"Reject early recovery");
        Record(!Recovery.Confirmed(TimeSpan.FromSeconds(21),"123456","RECOVER"),"Reject old fixed phrase");
        Record(Recovery.Confirmed(TimeSpan.FromSeconds(21),"123456","123456"),"Accept deliberate recovery");
        foreach(string ext in new[]{".exe",".url",".lnk",".cmd",".pdf"}){
            var path=Path.Combine(root,"attachment"+ext);
            File.WriteAllText(path,"test");
            Record(StudyFiles.Eligible(path)==(ext==".pdf"),"Picker policy "+ext);
        }
        var now=DateTimeOffset.UtcNow;
        var session=new Session(Guid.NewGuid(),now,now.AddMinutes(5));
        try{
            var xml=ResumeTask.Preview(session);
            Record(ResumeTask.Valid(xml,session),"Windows Task Scheduler parsed time-limited sign-in definition (no registration)");
        }catch(Exception e){Record(false,"Logon task definition "+e.Message);}
    }
#if SPARTAN_TEST_EXIT
    [System.Runtime.InteropServices.DllImport("user32.dll",CharSet=System.Runtime.InteropServices.CharSet.Unicode)]
    static extern IntPtr FindWindowEx(IntPtr parent,IntPtr after,string? className,string? title);
    static IntPtr ExitButton(IntPtr shell){
        for(IntPtr panel=FindWindowEx(shell,0,null,null);panel!=0;panel=FindWindowEx(shell,panel,null,null)){
            var button=FindWindowEx(panel,0,null,"Exit test");
            if(button!=0 && Native.IsWindowVisible(button) && FindWindowEx(panel,0,null,"Emergency")!=0)return button;
        }
        return 0;
    }
#endif
    static void Exercise(string root,bool recovery,int? exitTestMinutes=null){
        string marker=Path.Combine(root,"ready.txt"), file=Path.Combine(root,"session.json");
        File.WriteAllText(marker,"");
        var now=DateTimeOffset.UtcNow;
        var s=new Session(Guid.NewGuid(),now,now.AddMinutes(exitTestMinutes??3));
        File.WriteAllText(file,JsonSerializer.Serialize(s));
        string name="Spartan-"+s.Id.ToString("N");
        using var stop=s.Signal("stop");
        using var guard=Native.Spawn("--resume");
        IntPtr desk=0;
        int[] Ids(){
            try{return File.ReadAllLines(marker).Select(int.Parse).ToArray();}
            catch(Exception e) when(e is IOException or FormatException){return [];}
        }
        IntPtr Window(int pid,bool visible=true){
            IntPtr found=0;
            Native.EnumDesktopWindows(desk,(w,_)=>{
                Native.GetWindowThreadProcessId(w,out int owner);
                if(owner==pid && (!visible || (Native.IsWindowVisible(w)&& !Native.IsIconic(w))))found=w;
                return true;
            },0);
            return found;
        }
        try{
            if(!SpinWait.SpinUntil(()=>Ids().Length==1,15000))throw new TimeoutException("No study window");
            desk=Native.InspectDesktop(name);
            if(desk==0)throw new IOException("Test desktop unavailable");
            int pid=Ids()[0];
            var window=Window(pid);
            if(window==0)throw new IOException("Study window missing");
#if SPARTAN_TEST_EXIT
            if(exitTestMinutes is int minutes){
                var button=ExitButton(window);
                Record(button!=0,$"{minutes} min: visible Exit test alongside Emergency");
                if(button==0)return;
                var elapsed=Stopwatch.StartNew();
                bool ended=!stop.WaitOne(0) && Native.PostMessage(button,0x00F5,0,0) && stop.WaitOne(3000); // BM_CLICK
                Record(ended,$"{minutes} min: one click signaled stop in {elapsed.ElapsedMilliseconds} ms");
                if(!ended)return;
                var finished=guard.WaitForExit(10000);
                Record(finished && guard.ExitCode==0,$"{minutes} min: supervisor exit "+(finished?guard.ExitCode.ToString():"timeout"));
                Record(!File.Exists(file),$"{minutes} min: cleared session file");
                Record(Ids().Length==1 && SpinWait.SpinUntil(()=>Session.Exited(pid),2000),
                    $"{minutes} min: study window exited without relaunch");
                return;
            }
#endif
            if(recovery){
                using var request=Native.Spawn("--recover",name);
                Thread.Sleep(1600);
                bool prompt=false;
                Native.EnumDesktopWindows(desk,(w,_)=>{
                    Native.GetWindowThreadProcessId(w,out int owner);
                    if(owner!=pid && Native.IsWindowVisible(w))prompt=true;
                    return true;
                },0);
                Record(prompt,"Independent recovery prompt visible on study desktop");
                Record(!stop.WaitOne(0)&&s==Session.Read(file,DateTimeOffset.UtcNow)&&!guard.HasExited,"Bare recovery command cannot silently end an active session");
                return;
            }
            if(!Native.PostMessage(window,0x10,0,0))throw new IOException("WM_CLOSE delivery failed");
            Thread.Sleep(1200);
            bool restored=SpinWait.SpinUntil(()=>Window(Ids().LastOrDefault())!=0 || stop.WaitOne(0),9000);
            pid=Ids().Last();
            Record(restored && !stop.WaitOne(0) && s==Session.Read(file,DateTimeOffset.UtcNow),"Ordinary WM_CLOSE retains active study UI");
            using(var duplicate=Native.Spawn("--resume",name)){
                var completed=duplicate.WaitForExit(20000);
                Record(completed && duplicate.ExitCode==0,"Duplicate launcher exits without starting a second supervisor. Exit "+(completed?duplicate.ExitCode.ToString():"timeout"));
                Record(!guard.HasExited && !stop.WaitOne(0) && Window(pid)!=0 && Ids().Length==1 &&
                    s==Session.Read(file,DateTimeOffset.UtcNow),"Second launch leaves original window and deadline intact");
            }
            using(var outsider=Native.Spawn($"--no-first-run --no-default-browser-check --disable-background-mode --user-data-dir=\"{Path.Combine(root,"OtherBrowser")}\" --new-window about:blank",name,ChromePane.Browser)){
                try{
                    if(!SpinWait.SpinUntil(()=>Window(outsider.Id,false)!=0,12000))throw new IOException("Independent Chrome missing");
                    Thread.Sleep(3000);
                    Record(!outsider.HasExited&&Window(outsider.Id)==0,"Independent Chrome unusable on study desktop");
                }finally{
                    if(!outsider.HasExited)outsider.Kill(true);
                    outsider.WaitForExit(4000);
                }
            }
            for(int attempt=1;attempt<=5;attempt++){
                int before=Ids().Length;
                using var shell=Process.GetProcessById(pid);
                if(shell.MainModule!.FileName!=Environment.ProcessPath || Window(pid)==0)
                    throw new IOException("Unrecognized study process");
                shell.Kill();
                var elapsed=Stopwatch.StartNew();
                bool replaced=SpinWait.SpinUntil(()=>Ids().Length>before || guard.HasExited || stop.WaitOne(0),24000)
                    && Ids().Length>before && s==Session.Read(file,DateTimeOffset.UtcNow) && !stop.WaitOne(0) && Window(Ids().Last())!=0;
                Record(replaced,"Primary window termination "+attempt+" retains original deadline and replacement UI ("+elapsed.ElapsedMilliseconds+"ms)");
                if(!replaced){
                    File.AppendAllText(Report,$"elapsed={DateTimeOffset.UtcNow-now} guardExited={guard.HasExited} stop={stop.WaitOne(0)} before={before} after={Ids().Length}\n");
                    var log=Path.Combine(root,"errors.log");
                    if(File.Exists(log))File.AppendAllText(Report,File.ReadAllText(log));
                }
                if(!replaced)break;
                pid=Ids().Last();
            }
        }finally{
            stop.Set();
            if(desk!=0)Native.CloseDesktop(desk);
            Record(guard.WaitForExit(18000),"Guard exited after test session");
        }
    }
}
#endif
