using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Spartan;

internal static class StudyDesktop
{
    [DllImport("user32.dll")] static extern bool ShowWindowAsync(IntPtr hwnd,int how);
    [DllImport("user32.dll")] static extern IntPtr GetThreadDesktop(uint thread);
    [DllImport("user32.dll")] static extern IntPtr OpenInputDesktop(int flags,bool inherit,int access);
    internal static bool DefaultHasInput(){
        var desktop=OpenInputDesktop(0,false,1);
        if(desktop==0)return false;
        try{
            var name=new System.Text.StringBuilder(256);
            return GetUserObjectInformation(desktop,2,name,name.Capacity*2,out _) &&
                name.ToString().Equals("Default",StringComparison.OrdinalIgnoreCase);
        }finally{Native.CloseDesktop(desktop);}
    }
    [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]
    static extern bool GetUserObjectInformation(IntPtr handle,int index,System.Text.StringBuilder value,int size,out int needed);

    static readonly HashSet<string> Browsers=new(StringComparer.OrdinalIgnoreCase){
        "chrome","msedge","firefox","brave","opera","vivaldi","chromium","waterfox","librewolf","zen","arc"
    };
    internal static IntPtr Current(string expected){
        var desktop=GetThreadDesktop(GetCurrentThreadId());
        var name=new System.Text.StringBuilder(256);
        return desktop!=0 && GetUserObjectInformation(desktop,2,name,name.Capacity*2,out _) &&
            string.Equals(name.ToString(),expected,StringComparison.OrdinalIgnoreCase)?desktop:0;
    }

    // Only top-level browser windows on this session's private desktop.
    // The two parented study windows are children, and Spartan's own spawning
    // panes hold a session-scoped claim mutex until reparenting completes.
    // No window on Default, no security process and no unrelated process
    // lifetime is managed here.
    public static void MinimizeBrowsers(IntPtr study,Session? session=null){
        if(study==0)return;
        Native.EnumDesktopWindows(study,(hwnd,_)=>{
            try{
                if(!Native.IsWindowVisible(hwnd)||Native.IsIconic(hwnd)||Native.GetParent(hwnd)!=0)return true;
                Native.GetWindowThreadProcessId(hwnd,out int pid);
                if(pid<=0 || pid==Environment.ProcessId)return true;
                if(session!=null && Mutex.TryOpenExisting(session.Key("chrome-"+pid),out var claimed)){
                    claimed.Dispose();
                    return true;
                }
                using var process=Process.GetProcessById(pid);
                if(!Browsers.Contains(process.ProcessName))return true;
                Native.GetWindowThreadProcessId(hwnd,out int again);
                if(pid==again && Native.GetParent(hwnd)==0)ShowWindowAsync(hwnd,6); // SW_MINIMIZE
            }catch(Exception e) when(e is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception){}
            return true;
        },0);
    }

    // Only on Spartan's own desktop. Keep Windows lock, Task Manager and
    // secure attention available, including in the event of a shell crash.
    public static bool Block(Keys key,bool ctrl,bool shift,bool alt,bool win){
        if(key==Keys.Delete && ctrl && alt || key==Keys.Escape && ctrl && shift || win && key==Keys.L)return false;
        if(alt && key is Keys.Tab or Keys.Escape or Keys.F4 or Keys.Space)return true;
        if(ctrl && key==Keys.Escape)return true;
        return win && key is Keys.Tab or Keys.D or Keys.E or Keys.R or Keys.X or Keys.S or Keys.A or Keys.W or Keys.M or
            Keys.B or Keys.T or Keys.V or Keys.I or Keys.F or Keys.H or Keys.G or Keys.Left or Keys.Right or Keys.Down or Keys.Up or
            >=Keys.D0 and <=Keys.D9;
    }
}
