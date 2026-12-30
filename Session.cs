using Microsoft.Win32;
using System.Diagnostics;
using System.Text.Json;

namespace Spartan;

internal record Session(Guid Id, DateTimeOffset Start, DateTimeOffset End)
{
    public static readonly string Root=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
#if DEBUG
        Checks.IsolatedRoot??"Spartan-Dev"
#else
        "Spartan"
#endif
    );
    static string FileName=>Path.Combine(Root,"session.json");
    const string Run=@"Software\Microsoft\Windows\CurrentVersion\Run";
    static string Entry=>Path.GetFileName(Root)+"-Resume";
    public static TimeSpan Duration {
        get {
#if DEBUG
            if(int.TryParse(Environment.GetEnvironmentVariable("SPARTAN_SECONDS"),out var seconds))
                return TimeSpan.FromSeconds(Math.Clamp(seconds,5,3000));
#endif
            return TimeSpan.FromMinutes(50);
        }
    }
    public bool Active(DateTimeOffset now)=>Start<=now && End>now && End>Start && End-Start<=TimeSpan.FromMinutes(50) && Id!=Guid.Empty;
    public static Session? Read(string file,DateTimeOffset now) {
        try{
            var s=JsonSerializer.Deserialize<Session>(File.ReadAllText(file));
            return s?.Active(now)==true?s:null;
        }catch(Exception e) when (e is IOException or JsonException or UnauthorizedAccessException){ return null; }
    }
    public static Session? Current()=>Read(FileName,DateTimeOffset.UtcNow);
    public static void Begin(){
#if DEBUG
        if(Checks.IsolatedRoot!=null)throw new InvalidOperationException("Startup registration disabled during isolated checks.");
#endif
        if(Current()!=null)throw new InvalidOperationException("Focus already running.");
        var now=DateTimeOffset.UtcNow;
        var session=new Session(Guid.NewGuid(),now,now+Duration);
        var command=$"\"{Environment.ProcessPath}\" --resume";
        if(command.Length>=260)throw new IOException("Move Spartan to a shorter folder path.");
        try {
            File.WriteAllText(FileName+".new",JsonSerializer.Serialize(session));
            File.Move(FileName+".new",FileName,true);
            try{ResumeTask.Register(session);}
            catch(Exception e){
                Program.Log(e);
                ResumeTask.Remove(session.Id);
                using var run=Registry.CurrentUser.CreateSubKey(Run);
                if(run.GetValue(Entry) is string existing && existing!=command)
                    throw new IOException("A different installation owns the resume entry.");
                using var startup=Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run");
                if(startup?.GetValue(Entry) is byte[] {Length:>0} bytes && (bytes[0]&1)!=0)
                    throw new IOException("Windows has disabled Spartan startup. Focus did not start.");
                if(MessageBox.Show("Windows declined the logon task. Use a temporary startup entry instead? Windows may delay restoring focus after sign-in.",
                    "Resume at sign-in",MessageBoxButtons.OKCancel,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)!=DialogResult.OK)
                    throw new OperationCanceledException("Session cancelled before startup.");
                run.SetValue(Entry,command);
            }
            var timingFlag=Environment.GetCommandLineArgs().Contains("--network-timing")?" --network-timing":"";
            Native.Spawn($"--guard {Environment.ProcessId}{timingFlag}").Dispose();
        }catch{Clear();throw;}
    }
    public static void Clear(){
        var current=Current();
        try {File.Delete(FileName);}catch(Exception e){Program.Log(e);}
#if DEBUG
        if(Checks.IsolatedRoot!=null)return;
#endif
        if(current!=null)ResumeTask.Remove(current.Id);
        try {using var run=Registry.CurrentUser.OpenSubKey(Run,true);
            if(run?.GetValue(Entry) is string value && value==$"\"{Environment.ProcessPath}\" --resume")run.DeleteValue(Entry,false);}
        catch(Exception e){Program.Log(e);}
    }
    public string Key(string suffix)=>@"Local\Spartan-"+Id.ToString("N")+suffix;
    public EventWaitHandle Signal(string name)=>new(false,EventResetMode.ManualReset,Key(name));
    public static bool Exited(int pid){
        try{using var p=Process.GetProcessById(pid);return p.HasExited;}
        catch(ArgumentException){return true;}
    }
    public static void Return(IntPtr original){
#if DEBUG
        if(Checks.IsolatedRoot!=null)return;
#endif
        // A secure desktop may be in front. Never try to switch away from it by other means.
        while(!Native.ShuttingDown && !Native.SwitchDesktop(original))Thread.Sleep(500);
    }
    static bool Activate(IntPtr desktop,Process child){
#if DEBUG
        if(Checks.IsolatedRoot!=null){
            File.AppendAllText(Path.Combine(Root,"ready.txt"),child.Id+Environment.NewLine);
            return true;
        }
#endif
        return Native.SwitchDesktop(desktop);
    }
    public void Supervise(int parent){
        using var mutex=new Mutex(true,Key("guard"),out var owner);
        if(!owner)return;
        using var stop=Signal("stop");
        using var ready=Signal("ready");
        using var active=Signal("active");
        using var admitted=Signal("admitted");
        using var safe=Signal("safe");
        var timingFlag=Environment.GetCommandLineArgs().Contains("--network-timing")?" --network-timing":"";
        IntPtr original=0,study=0,job=0;
        Process? shell=null, rescuer=null;
        var clock=Stopwatch.StartNew();
        var remaining=End-DateTimeOffset.UtcNow;
        try {
            original=Native.Original();
            string name="Spartan-"+Id.ToString("N");
            study=Native.StudyDesktop(name);
            if(parent>0)SpinWait.SpinUntil(()=>Exited(parent),5000);
            rescuer=Native.Spawn($"--lifeline {Environment.ProcessId} {Id}",name);
            if(!safe.WaitOne(8000) || rescuer.HasExited)throw new IOException("Recovery unavailable.");
            int consecutiveStartupFailures=0;
            var lastLaunch=Stopwatch.StartNew();
            while(!stop.WaitOne(150) && clock.Elapsed<remaining && Active(DateTimeOffset.UtcNow) && !rescuer.HasExited) {
                if(Native.ShuttingDown)break;
                if(shell!=null && !shell.HasExited){
                    // A Windows lock/unlock or user switch can return input to Default.
                    // Do not interrupt a secure desktop or touch a different user's session.
#if DEBUG
                    if(Checks.IsolatedRoot!=null)continue;
#endif
                    if(StudyDesktop.DefaultHasInput() && !stop.WaitOne(0) && Active(DateTimeOffset.UtcNow))
                        Native.SwitchDesktop(study);
                    continue;
                }
                // Rate-limit restarts. Closing a running shell never exhausts a retry budget.
                if(shell!=null && lastLaunch.ElapsedMilliseconds<1200)continue;
                lastLaunch.Restart();
                shell?.Dispose();
                shell=null;
                if(job!=0){Native.CloseHandle(job);job=0;}
                job=Native.WorkspaceJob();
                admitted.Reset();
                ready.Reset();
                active.Reset();
                shell=Native.Spawn($"--study {Id}{timingFlag}",name,job:job);
                admitted.Set();
                var started=Stopwatch.StartNew();
                while(!ready.WaitOne(100)){
                    if(shell.HasExited)break;
                    if(stop.WaitOne(0)||rescuer.HasExited||started.ElapsedMilliseconds>20000||clock.Elapsed>=remaining)
                        return;
                }
                if(shell.HasExited){
                    if(!ready.WaitOne(0) && ++consecutiveStartupFailures>=3)throw new IOException("Workspace could not start.");
                    continue;
                }
                consecutiveStartupFailures=0;
                if(!stop.WaitOne(0) && !rescuer.HasExited && !shell.HasExited && Active(DateTimeOffset.UtcNow)
#if DEBUG
                    && (Checks.IsolatedRoot!=null || StudyDesktop.DefaultHasInput())
#else
                    && StudyDesktop.DefaultHasInput()
#endif
                    && !Activate(study,shell))throw new System.ComponentModel.Win32Exception();
                active.Set();
            }
        }finally{
            stop.Set();
            if(!Native.ShuttingDown){
                if(original!=0 && study!=0)Return(original);
                Clear();
            }
            shell?.WaitForExit(5000);
            if(job!=0)Native.CloseHandle(job);
            // Windows has already been restored. Give the recovery process
            // time to release its desktop and signal handles before teardown.
            rescuer?.WaitForExit(1500);
            shell?.Dispose();rescuer?.Dispose();
            if(study!=0)Native.CloseDesktop(study);
            if(original!=0)Native.CloseDesktop(original);
        }
    }

    public void Lifeline(int guard){
        using var stop=Signal("stop");
        using var safe=Signal("safe");
        using var request=Signal("request");
        var desktop=StudyDesktop.Current("Spartan-"+Id.ToString("N"));
        if(desktop==0)throw new InvalidOperationException("Incorrect recovery desktop.");
        var original=Native.Original();
        var clock=Stopwatch.StartNew();
        var remaining=End-DateTimeOffset.UtcNow;
        var held=new Stopwatch();
        Thread? prompt=null;
        try{
            safe.Set();
            while(!stop.WaitOne(100) && clock.Elapsed<remaining && Active(DateTimeOffset.UtcNow) && !Exited(guard)){
                StudyDesktop.MinimizeBrowsers(desktop,this);
                if(new[]{0x11,0x12,0x10,0x7b}.All(k=>Native.GetAsyncKeyState(k)<0))held.Start();
                else held.Reset();
                if(request.WaitOne(0) || held.ElapsedMilliseconds>=2500){
                    request.Reset();
                    if(prompt?.IsAlive!=true)prompt=Recovery.Prompt(this);
                }
            }
        }finally{
            safe.Reset();
            stop.Set();
            if(!Native.ShuttingDown){
                Return(original);
                if(Exited(guard))Clear();
            }
            Native.CloseDesktop(original);
        }
    }
}
