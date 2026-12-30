namespace Spartan;

internal static class Program
{
    public static void Log(Exception e){
        try{
            File.AppendAllText(Path.Combine(Session.Root,"errors.log"),$"{DateTimeOffset.UtcNow:u} {e.GetType().Name}: {e.Message}\n");
        }catch{}
    }
    [STAThread]
    static int Main(string[] args){
        var action=args.FirstOrDefault();
        try{
            Directory.CreateDirectory(Session.Root);
#if DEBUG
            if(action=="--check")return Checks.Run();
            if(action=="--check-signin")return Checks.Run(true);
            if(action=="--check-input")return Checks.Run(inputOnly:true);
            if(action=="--check-focus-sites")return Checks.FocusSites();
            if(action=="--check-lockdown")return LockdownChecks.Run();
#if SPARTAN_TEST_EXIT
            if(action=="--check-test-exit")return LockdownChecks.Run(exitOnly:true);
#endif
            if(action=="--exercise"){ApplicationConfiguration.Initialize();return Checks.Exercise(args[1],args[2],args.ElementAtOrDefault(3)=="signin");}
#endif
            var session=Session.Current();
            if(action=="--resume" && args.Length>1 && session?.Id.ToString()!=args[1])return 0;
            if(action=="--recover"){
                if(session==null){Session.Clear();return 0;}
                using var request=session.Signal("request");
                using var available=session.Signal("safe");
                if(available.WaitOne(0))request.Set();
                else {
                    // Recovery after the supervisor and its independent responder both failed.
                    using var stop=session.Signal("stop");
                    Recovery.Prompt(session).Join();
                    if(stop.WaitOne(0))Session.Clear();
                }
                return 0;
            }
            if(action=="--lifeline"){
                if(session?.Id.ToString()==args[2])session.Lifeline(int.Parse(args[1]));
                return 0;
            }
            if(action=="--study"){
                if(session?.Id.ToString()!=args[1] || StudyDesktop.Current("Spartan-"+session.Id.ToString("N"))==0)return 1;
                using var admitted=session.Signal("admitted");
                if(!admitted.WaitOne(8000))return 1;
            }else if(session!=null){
                if(Mutex.TryOpenExisting(session.Key("guard"),out var existing)){
                    existing.Dispose();
                    return 0;
                }
                session.Supervise(action=="--guard"?int.Parse(args[1]):0);
                return 0;
            }else if(action is "--resume" or "--guard"){
                Session.Clear();
                return 0;
            }
            using var single=new Mutex(true,@"Local\"+Path.GetFileName(Session.Root)+"-Shell",out bool first);
            if(!first){
                if(action=="--chatgpt-setup")MessageBox.Show("Spartan is already open. Use Verify or Sign in on the ChatGPT tab, or close Spartan before running ChatGPT setup.","Spartan");
                return 0;
            }
            ApplicationConfiguration.Initialize();
            Application.ThreadException+=(_,e)=>Log(e.Exception);
            using var shell=new Shell(session,chatSetup:action=="--chatgpt-setup");
#if DEBUG
            if(session!=null && Checks.IsolatedRoot!=null && File.Exists(Path.Combine(Session.Root,"sites.test")))
                Checks.Probe(shell,session);
#endif
            Application.Run(shell);
            return 0;
        }catch(Exception e){
            Log(e);
            if(action is null or "--chatgpt-setup")MessageBox.Show(e.Message,"Spartan");
            return 1;
        }
    }
}
