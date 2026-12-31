using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Spartan;

internal static class Native
{
    [StructLayout(LayoutKind.Sequential, CharSet=CharSet.Unicode)]
    struct Startup {
        public int size;
        public string? reserved, desktop, title;
        public int x,y,width,height,cols,rows,fill,flags;
        public short show, extra;
        public IntPtr ptr,input,output,error;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct Handles { public IntPtr process, thread; public int pid,tid; }
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
    static extern bool CreateProcess(string file,System.Text.StringBuilder command,IntPtr a,IntPtr b,bool inherit,int flags,
        IntPtr env,string? dir,ref Startup startup,out Handles info);
    [DllImport("kernel32.dll")] public static extern bool CloseHandle(IntPtr h);
    [DllImport("kernel32.dll", CharSet=CharSet.Unicode,SetLastError=true)]
    static extern IntPtr CreateJobObject(IntPtr attributes,string? name);
    [DllImport("kernel32.dll",SetLastError=true)]
    static extern bool SetInformationJobObject(IntPtr job,int info,ref JobLimits limits,int size);
    [DllImport("kernel32.dll",SetLastError=true)]
    static extern bool AssignProcessToJobObject(IntPtr job,IntPtr process);
    // JOBOBJECT_EXTENDED_LIMIT_INFORMATION, Windows x64 ABI. Remaining limits are zero.
    [StructLayout(LayoutKind.Explicit,Size=144)]
    struct JobLimits { [FieldOffset(16)] public uint flags; }
    public static IntPtr WorkspaceJob(){
        var job=CreateJobObject(0,null);
        if(job==0)throw new Win32Exception();
        var limits=new JobLimits{flags=0x2000}; // JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE
        if(SetInformationJobObject(job,9,ref limits,Marshal.SizeOf<JobLimits>()))return job;
        var error=new Win32Exception();
        CloseHandle(job);
        throw error;
    }
    [DllImport("user32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
    static extern IntPtr CreateDesktop(string name,IntPtr device,IntPtr mode,int flags,int access,IntPtr security);
    [DllImport("user32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
    static extern IntPtr OpenDesktop(string name,int flags,bool inherit,int access);
    [DllImport("user32.dll")] public static extern bool CloseDesktop(IntPtr desktop);
    [DllImport("user32.dll",SetLastError=true)] public static extern bool SwitchDesktop(IntPtr desktop);
    [DllImport("user32.dll")] public static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] public static extern int GetSystemMetrics(int metric);
    public static bool ShuttingDown=>GetSystemMetrics(0x2000)!=0;
    [DllImport("user32.dll")] public static extern IntPtr SetParent(IntPtr child,IntPtr parent);
    [DllImport("user32.dll",EntryPoint="SetWindowLongPtrW",SetLastError=true)]
    public static extern IntPtr SetWindowLongPtr(IntPtr hwnd,int index,IntPtr value);
    [DllImport("user32.dll")] public static extern IntPtr GetParent(IntPtr child);
    [DllImport("user32.dll",EntryPoint="GetWindowLongW")] public static extern int Style(IntPtr hwnd,int index);
    [DllImport("user32.dll",EntryPoint="SetWindowLongW")] public static extern int ChangeStyle(IntPtr hwnd,int index,int style);
    [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h,IntPtr after,int x,int y,int w,int height,int flags);
    [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h,int command);
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] public static extern IntPtr GetFocus();
    [DllImport("user32.dll")] public static extern IntPtr SetFocus(IntPtr hwnd);
    [DllImport("user32.dll")] public static extern bool IsChild(IntPtr parent,IntPtr child);
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr hwnd);
    [DllImport("user32.dll")] public static extern bool ShowWindowAsync(IntPtr hwnd,int command);
    [DllImport("user32.dll")] public static extern IntPtr MonitorFromWindow(IntPtr hwnd,int flags);
    [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h,out int pid);
    [DllImport("user32.dll")] public static extern IntPtr SetWindowsHookEx(int hook,Hook callback,IntPtr module,int tid);
    [DllImport("user32.dll")] public static extern bool UnhookWindowsHookEx(IntPtr hook);
    [DllImport("user32.dll")] public static extern IntPtr CallNextHookEx(IntPtr hook,int code,IntPtr w,IntPtr l);
    [DllImport("kernel32.dll", CharSet=CharSet.Unicode)] public static extern IntPtr GetModuleHandle(string? module);
    public delegate IntPtr Hook(int code,IntPtr w,IntPtr l);
    public delegate bool WindowVisitor(IntPtr hwnd,IntPtr param);
    [DllImport("user32.dll")] public static extern bool EnumDesktopWindows(IntPtr desktop,WindowVisitor visit,IntPtr param);
    [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr hwnd);
    [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr hwnd,uint message,IntPtr w,IntPtr l);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] public static extern int GetClassName(IntPtr hwnd,System.Text.StringBuilder name,int max);
    [DllImport("user32.dll")] public static extern IntPtr GetThreadDesktop(uint thread);
    [DllImport("kernel32.dll")] public static extern uint GetCurrentThreadId();
    public static IntPtr CurrentDesktop()=>GetThreadDesktop(GetCurrentThreadId());
    public static string ClassName(IntPtr hwnd){
        var sb=new System.Text.StringBuilder(64);
        return GetClassName(hwnd,sb,sb.Capacity)>0?sb.ToString():"";
    }
    public static IntPtr InspectDesktop(string name)=>OpenDesktop(name,0,false,0x41);

    public static IntPtr StudyDesktop(string name) {
        var desktop=CreateDesktop(name,0,0,0,0x01ff,0);
        if(desktop==0)throw new Win32Exception();
        return desktop;
    }
    public static IntPtr Original() {
        var desktop=OpenDesktop("Default",0,false,0x0101);
        if(desktop==0)throw new Win32Exception();
        return desktop;
    }
    public static Process Spawn(string args,string? desktop=null,string? exe=null,bool inherit=false,bool hide=false,IntPtr job=default) {
        var si=new Startup {size=Marshal.SizeOf<Startup>(),desktop=desktop,flags=hide?1:0};
        exe??=Environment.ProcessPath!;
        var cmd=new System.Text.StringBuilder($"\"{exe}\" {args}");
        if(!CreateProcess(exe,cmd,0,0,inherit,0,0,null,ref si,out var info))
            throw new Win32Exception();
        try {
            if(job!=0 && !AssignProcessToJobObject(job,info.process))throw new Win32Exception();
            var child=Process.GetProcessById(info.pid);
            _=child.SafeHandle;
            return child;
        }
        finally {CloseHandle(info.thread);CloseHandle(info.process);}
    }
}
