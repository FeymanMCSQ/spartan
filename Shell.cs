using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace Spartan;

internal record LayoutState(int Left=2,int Right=3,bool Split=false,double Ratio=.5,string? Chat=null,string? Gemini=null);

internal sealed class Shell : Form
{
    readonly string root;
    readonly Session? session;
    readonly EventWaitHandle? stop;
    readonly Panel bar=new(),divider=new(){Cursor=Cursors.VSplit,BackColor=Color.FromArgb(48,48,48)};
    readonly Panel[] panes=Enumerable.Range(0,4).Select(_=>new Panel{Visible=false}).ToArray();
    readonly Button[] tabs;
    readonly Button split,sign,focus;
    readonly Label timer=new(){TextAlign=ContentAlignment.MiddleCenter,Font=new Font("Consolas",15,FontStyle.Bold)};
    readonly System.Windows.Forms.Timer tick=new(){Interval=200};
    readonly ChromePane?[] browsers=new ChromePane?[2];
    readonly bool[] loading=new bool[4];
    readonly Process?[] logins=new Process?[2];
    readonly bool[] pendingLogin=new bool[2];
    readonly Native.Hook keyboard;
    IntPtr hook;
    LayoutState state;
    int selected;
    bool leaving,dragging,allowClose;
    string SettingsPath=>Path.Combine(root,"layout.json");
    public Shell(Session? active,string? testRoot=null) {
        root=testRoot??Session.Root;
        session=active;
        stop=session?.Signal("stop");
        try{state=JsonSerializer.Deserialize<LayoutState>(File.ReadAllText(SettingsPath))??new();}
        catch{state=new();}
        if(state.Left is <0 or >3 || state.Right is <0 or >3 || state.Left==state.Right)state=new();
        state=state with{Ratio=Math.Clamp(state.Ratio,.22,.78)};
        selected=state.Left;
        Text="Spartan"; BackColor=Color.FromArgb(16,16,16);ForeColor=Color.WhiteSmoke;
        Font=new Font("Segoe UI",10);
        MinimumSize=new Size(720,480);
        Size=new Size(1200,820);
        StartPosition=FormStartPosition.CenterScreen;
        if(session!=null){
            FormBorderStyle=FormBorderStyle.None;
            StartPosition=FormStartPosition.Manual;
            Bounds=Screen.PrimaryScreen!.Bounds;
        }else if(testRoot==null)WindowState=FormWindowState.Maximized;
        Controls.AddRange(panes);
        Controls.AddRange([divider,bar]);
        bar.BackColor=Color.FromArgb(23,23,23);
        tabs=new[]{"ChatGPT","Gemini","PDFs","Whiteboard"}.Select((name,i)=>Make(name,()=>Choose(i))).ToArray();
        split=Make("Split",Toggle);
        sign=Make("Sign in",async()=>await Login(selected));
        focus=Make(session==null?"Start focus":"Emergency",async()=>await Confirm());
        bar.Controls.Add(timer);
        divider.MouseDown+=(_,e)=>{dragging=true;divider.Capture=true;};
        divider.MouseUp+=(_,e)=>{dragging=false;divider.Capture=false;Save();};
        divider.MouseMove+=(_,e)=>{
            if(!dragging)return;
            state=state with {Ratio=Math.Clamp((double)(divider.Left+e.X)/ClientSize.Width,.22,.78)};
            Arrange();
        };
        keyboard=Filter;
        Resize+=(_,_)=>Arrange();
        for(int i=0;i<2;i++){var n=i;panes[i].Resize+=(_,_)=>browsers[n]?.Resize(panes[n]);}
        Shown+=(_,_)=>{
            hook=Native.SetWindowsHookEx(13,keyboard,Native.GetModuleHandle(null),0);
            if(hook==0 && session!=null){stop!.Set();return;}
            RefreshLayout();
            UpdateTime();
            tick.Tick+=(_,_)=>UpdateTime();tick.Start();
            using var ready=session?.Signal("ready");ready?.Set();
        };
        FormClosing+=async(_,e)=>{
            if(allowClose||e.CloseReason==CloseReason.WindowsShutDown ||
                (session==null && e.CloseReason==CloseReason.TaskManagerClosing))return;
            e.Cancel=true;
            if(session==null && !leaving)await ExitShell(false);
        };
        FormClosed+=(_,_)=>{
            tick.Dispose();stop?.Dispose();
            if(hook!=0)Native.UnhookWindowsHookEx(hook);
            foreach(var b in browsers)b?.Dispose();
        };
    }
    Button Make(string label,Action action){
        var b=new Button{Text=label,FlatStyle=FlatStyle.Flat,ForeColor=ForeColor,BackColor=bar.BackColor,Cursor=Cursors.Hand};
        b.FlatAppearance.BorderSize=0;b.Click+=(_,_)=>action();
        bar.Controls.Add(b);return b;
    }
    void UpdateTime(){
        var left=session==null?Session.Duration:session.End-DateTimeOffset.UtcNow;
        timer.Text=TimeSpan.FromSeconds(Math.Max(0,Math.Ceiling(left.TotalSeconds))).ToString(@"mm\:ss");
        if(session!=null&&!leaving && (left<=TimeSpan.Zero||stop!.WaitOne(0)))_ = ExitShell(false);
    }
    void Save(){
        try{File.WriteAllText(SettingsPath,JsonSerializer.Serialize(state));}catch(Exception e){Program.Log(e);}
    }
    internal void Choose(int i){
        if(leaving)return;
        if(i!=state.Left && (!state.Split||i!=state.Right)){
            if(state.Split && selected==state.Right)state=state with{Right=i};
            else state=state with{Left=i,Right=i==state.Right?state.Left:state.Right};
        }
        selected=i;RefreshLayout();
    }
    internal void Toggle(){
        if(state.Split && selected==state.Right)state=state with{Left=state.Right,Right=state.Left};
        state=state with{Split=!state.Split};RefreshLayout();
    }
    void RefreshLayout(){
        for(int i=0;i<4;i++){
            bool visible=i==state.Left || (state.Split&&i==state.Right);
            panes[i].Visible=visible;
            tabs[i].BackColor=i==selected?Color.WhiteSmoke:visible?Color.FromArgb(65,65,65):bar.BackColor;
            tabs[i].ForeColor=i==selected?Color.Black:Color.WhiteSmoke;
        }
        split.Text=state.Split?"Single":"Split";
        sign.Visible=session==null && selected<2;
        divider.Visible=state.Split;
        Arrange();
        Save();
        _=LoadPane(state.Left);
        if(state.Split)_=LoadPane(state.Right);
    }
    internal void Arrange(){
        if(ClientSize.Width<100 || WindowState==FormWindowState.Minimized)return;
        var w=ClientSize.Width;
        double scale=Math.Min(DeviceDpi/96d,w/810d);
        int D(int n)=>(int)Math.Round(n*scale);
        int h=D(50),gap=D(7),x=gap;
        bar.SetBounds(0,0,w,h);
        int[] widths=[95,82,62,120,77,86];
        int index=0;
        foreach(var b in tabs.Concat([split,sign])){
            int width=D(widths[index++]);
            b.SetBounds(x,gap,width,h-2*gap);x+=width+gap;
        }
        focus.SetBounds(w-D(124),gap,D(116),h-2*gap);
        focus.BackColor=Color.FromArgb(47,47,47);
        timer.SetBounds(w-D(222),0,D(96),h);
        int mid=(int)(w*state.Ratio),height=ClientSize.Height-h;
        panes[state.Left].SetBounds(0,h,state.Split?mid:w,height);
        if(state.Split){
            divider.SetBounds(mid,h,gap,height);
            panes[state.Right].SetBounds(mid+gap,h,w-mid-gap,height);
        }
    }
    internal Panel Pane(int i)=>panes[i];
    internal ChromePane? Browser(int i)=>browsers[i];
#if DEBUG
    internal bool Busy(int i)=>loading[i];
    internal IntPtr LoginWindow(int i){
        if(logins[i] is not {HasExited:false} p)return 0;
        p.Refresh();
        return p.MainWindowHandle;
    }
#endif
    async Task LoadPane(int i){
        var host=panes[i];
        if(host.Controls.Count!=0 || loading[i] || leaving || (i<2 && browsers[i]?.Running==true))return;
        loading[i]=true;
        try{
            if(i>=2){
                var local=new LocalPane{Dock=DockStyle.Fill,DefaultBackgroundColor=BackColor};
                host.Controls.Add(local);
                await local.LoadPage(i==3,root,session!=null);
            }else{
                if(hook==0)throw new IOException("Chrome shortcuts could not be restricted. Reopen Spartan.");
                if(logins[i] is {HasExited:false})throw new IOException("Finish signing in and close the sign-in window.");
                var chrome=browsers[i]=new ChromePane(i==0,root);
                if(session!=null)chrome.ChooseFiles=multiple=>StudyFiles.Pick(this,multiple,i==0?"ChatGPT":"Gemini");
                else chrome.SignInRequested+=async()=>{
                    if(browsers[i]==chrome && host.Visible)await Login(i);
                };
                chrome.Closed+=()=>{
                    if(IsHandleCreated && !leaving)BeginInvoke(()=> {
                        if(!loading[i] && !leaving && browsers[i]==chrome)Error(i,"Chrome closed.");
                    });
                };
                await chrome.Start(host,i==0?state.Chat:state.Gemini);
            }
        }catch(Exception e){
            if(!leaving){Program.Log(e);Error(i,e.Message);}
        }finally{
            loading[i]=false;
            if(i<2 && pendingLogin[i]){
                pendingLogin[i]=false;
                await Login(i);
            }
        }
    }
    void Empty(int i){
        foreach(Control c in panes[i].Controls.Cast<Control>().ToArray())c.Dispose();
        if(i<2){browsers[i]?.Dispose();browsers[i]=null;}
    }
    void Error(int i,string text){
        Empty(i);
        var retry=new Button{Text=text+"\n\nRetry",FlatStyle=FlatStyle.Flat,Dock=DockStyle.Fill};
        retry.FlatAppearance.BorderSize=0;
        retry.Click+=(_,_)=>{Empty(i);_=LoadPane(i);};
        panes[i].Controls.Add(retry);
    }
    internal async Task Login(int i){
        if(i>=2||session!=null||leaving||logins[i] is {HasExited:false})return;
        if(loading[i]){pendingLogin[i]=true;return;}
        loading[i]=true;
        try{
            if(browsers[i]!=null)await browsers[i]!.Shutdown();
            if(leaving)return;
            Empty(i);
            using var profile=new ChromePane(i==0,root);
            var p=logins[i]=profile.Login();
            var notice=new Label{Dock=DockStyle.Fill,TextAlign=ContentAlignment.MiddleCenter,
                Text=$"Finish signing in to {tabs[i].Text} in Chrome.\n\nClose that Chrome window when you're done. Spartan will reload automatically."};
            panes[i].Controls.Add(notice);
            await p.WaitForExitAsync();
            if(leaving)return;
            if(p.ExitCode!=0)throw new IOException("Chrome closed unexpectedly. Choose Sign in to try again.");
            Empty(i);
        }catch(Exception e){if(!leaving){Program.Log(e);Error(i,e.Message);}return;}
        finally{
            logins[i]?.Dispose();
            logins[i]=null;
            pendingLogin[i]=false;
            loading[i]=false;
        }
        if(!leaving)await LoadPane(i);
    }
    async Task Confirm(){
        if(leaving)return;
        if(session!=null){
            using var request=session.Signal("request");
            request.Set();
            return;
        }
        if(loading.Any(b=>b)||logins.Any(p=>p is {HasExited:false})){
            MessageBox.Show(this,"Wait for loading to finish and close Spartan sign-in windows first.");return;
        }
        if(MessageBox.Show(this,$"Start {timer.Text} of focus on a separate Windows desktop?\n\n"+
            "Save drafts first. Websites reload. Spartan requests a temporary Windows logon task for your account until the deadline.\n\n"+
            "Emergency opens a 20-second recovery prompt. You can also hold Ctrl + Alt + Shift + F12 for 3 seconds to open it.",
            "Start focus",MessageBoxButtons.OKCancel,MessageBoxIcon.Information)==DialogResult.OK)await ExitShell(true);
    }
    async Task ExitShell(bool start){
        if(leaving)return;
        leaving=true;bar.Enabled=false;
        await Task.Yield();
        for(int i=0;i<2;i++){
            if(browsers[i] is not {Running:true} b)continue;
            try{
                var url=(await b.Evaluate("location.href").WaitAsync(TimeSpan.FromSeconds(1))).GetString()!;
                if(b.Allowed(url))state=i==0?state with{Chat=url}:state with{Gemini=url};
            }catch{}
        }
        Save();
        await Task.WhenAll(browsers.OfType<ChromePane>().Select(b=>b.Shutdown()));
        if(start)try{Session.Begin();}catch(Exception e){MessageBox.Show(this,e.Message,"Focus could not start");}
        allowClose=true;Close();
    }
    // Desktop shortcuts only on the verified private study desktop. Browser
    // shortcuts only when Spartan or one of its child windows has focus.
    IntPtr Filter(int code,IntPtr w,IntPtr l){
        if(code>=0 && (w==0x100 || w==0x104)){
            var key=(Keys)Marshal.ReadInt32(l);
            bool ctrl=Native.GetAsyncKeyState(0x11)<0,shift=Native.GetAsyncKeyState(0x10)<0,alt=Native.GetAsyncKeyState(0x12)<0;
            if(session!=null && StudyDesktop.Block(key,ctrl,shift,alt,Native.GetAsyncKeyState(0x5b)<0||Native.GetAsyncKeyState(0x5c)<0))return 1;
            var fg=Native.GetForegroundWindow();
            if(fg!=0 && (fg==Handle || browsers.Any(b=>b?.Window==fg))){
                if(key==Keys.F12 && ctrl && shift && alt)return Native.CallNextHookEx(hook,code,w,l);
                if(key is Keys.F12 or Keys.F11 or Keys.F10 or Keys.F6 or Keys.F1 or Keys.Apps or Keys.BrowserHome or Keys.BrowserSearch ||
                   (shift && !ctrl && key==Keys.Escape) || (session!=null && alt && key==Keys.F4) ||
                   (alt && key is Keys.F or Keys.E or Keys.D or Keys.Home or Keys.Space) ||
                   (ctrl && key is Keys.T or Keys.N or Keys.L or Keys.W or Keys.P or Keys.O or Keys.S or Keys.U or Keys.H or Keys.J or Keys.D or Keys.Tab or Keys.F4 or Keys.K or Keys.E or Keys.Oemcomma) ||
                   (ctrl && shift && key is Keys.I or Keys.C or Keys.B or Keys.Delete or Keys.A or Keys.Q or Keys.M))return 1;
            }
        }
        return Native.CallNextHookEx(hook,code,w,l);
    }
}
