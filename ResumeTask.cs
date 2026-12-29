using System.Globalization;
using System.Security.Principal;

namespace Spartan;

// A visible, expiring, current-user logon task. No password or privileged service.
internal static class ResumeTask
{
    static string Name(Guid id)=>"Spartan study resume "+id.ToString("N");
    public static bool Valid(string xml,Session session){
        var task=System.Xml.Linq.XDocument.Parse(xml);
        string? Value(string key)=>task.Descendants().FirstOrDefault(x=>x.Name.LocalName==key)?.Value;
        return Value("Command")==Environment.ProcessPath && Value("Arguments")=="--resume "+session.Id &&
            Value("RunLevel")!="HighestAvailable" && Value("Hidden")!="true" &&
            Value("DeleteExpiredTaskAfter")!=null &&
            task.Descendants().Any(x=>x.Name.LocalName=="LogonTrigger" &&
                x.Elements().Any(e=>e.Name.LocalName=="UserId"&&e.Value==WindowsIdentity.GetCurrent().User!.Value)) &&
            DateTimeOffset.TryParse(Value("EndBoundary"),out var end) && (end-session.End).Duration()<TimeSpan.FromSeconds(1);
    }
    static dynamic Service(){
        dynamic service=Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service",true)!)!;
        service.Connect();
        return service;
    }
    static dynamic Definition(dynamic service,Session session){
        var account=WindowsIdentity.GetCurrent().User!.Value;
        dynamic task=service.NewTask(0);
        task.RegistrationInfo.Description="Reopen the current user's Spartan study session until its deadline.";
        task.Principal.UserId=account;
        task.Principal.LogonType=3; // TASK_LOGON_INTERACTIVE_TOKEN
        task.Principal.RunLevel=0;
        task.Settings.Hidden=false;
        task.Settings.DisallowStartIfOnBatteries=false;
        task.Settings.StopIfGoingOnBatteries=false;
        task.Settings.DeleteExpiredTaskAfter="PT1M";
        task.Settings.ExecutionTimeLimit="PT1H";
        dynamic logon=task.Triggers.Create(9);
        logon.UserId=account;
        logon.EndBoundary=session.End.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'",CultureInfo.InvariantCulture);
        dynamic action=task.Actions.Create(0);
        action.Path=Environment.ProcessPath!;
        action.Arguments="--resume "+session.Id;
        return task;
    }
#if DEBUG
    public static string Preview(Session session)=>Definition(Service(),session).XmlText;
#endif
    public static void Register(Session session){
        dynamic service=Service();
        dynamic root=service.GetFolder(@"\");
        dynamic def=Definition(service,session);
        root.RegisterTaskDefinition(Name(session.Id),def,2,null,null,3,null);
        dynamic task=root.GetTask(Name(session.Id));
        if(!task.Enabled || !Valid((string)task.Xml,session))
            throw new IOException("Windows did not enable session resume.");
    }
    public static void Remove(Guid id){
        try{Service().GetFolder(@"\").DeleteTask(Name(id),0);}
        catch(Exception e) when(e.HResult==unchecked((int)0x80070002)){}
        catch(Exception e){Program.Log(e);}
    }
}
