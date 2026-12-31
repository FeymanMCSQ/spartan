using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace Spartan;

internal record LayoutState(int Left=2,int Right=3,bool Split=false,double Ratio=.5,string? Chat=null,string? Chat2=null);

internal sealed class Shell : Form
{
    readonly string root;
    readonly Session? session;
    readonly EventWaitHandle? stop;
    readonly Panel bar=new(),divider=new(){Cursor=Cursors.VSplit,BackColor=Color.FromArgb(44,50,59)};
    readonly ToolTip hints=new();
    readonly Icon helmet=new(Path.Combine(AppContext.BaseDirectory,"Spartan.ico"),64,64);
    readonly Panel[] panes=Enumerable.Range(0,4).Select(_=>new Panel{Visible=false}).ToArray();
    readonly ToolButton[] tabs;
    readonly ToolButton split,sign,focus,snip,voice;
    Snip? selector;
    Keys snipKey;
    DateTime feedbackUntil;
#if SPARTAN_TEST_EXIT
    readonly ToolButton? exitTest;
#endif
    readonly Label timer=new(){TextAlign=ContentAlignment.MiddleCenter,Font=new Font("Consolas",15,FontStyle.Bold)};
    readonly System.Windows.Forms.Timer tick=new(){Interval=200};
    ChromeHost chromeHost;
    readonly ChromePane?[] browsers=new ChromePane?[2];
    readonly bool[] loading=new bool[4];
    Process? loginProcess;
    bool pendingLogin;
    readonly Native.Hook keyboard;
    IntPtr hook;
    LayoutState state;
    int selected;
    bool leaving,dragging,allowClose;
    bool chatVerification;
    string SettingsPath=>Path.Combine(root,"layout.json");
    [DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(IntPtr hwnd,int attribute,ref int value,int size);
    protected override void OnHandleCreated(EventArgs e){
        base.OnHandleCreated(e);
        if(FormBorderStyle!=FormBorderStyle.None && !SystemInformation.HighContrast){
            const int immersiveDarkMode=20;
            int enabled=1;
            DwmSetWindowAttribute(Handle,immersiveDarkMode,ref enabled,sizeof(int));
        }
    }
    public Shell(Session? active,string? testRoot=null,bool chatSetup=false) {
        root=testRoot??Session.Root;
        session=active;
        chromeHost=new ChromeHost(root,session);
        stop=session?.Signal("stop");
        try{state=JsonSerializer.Deserialize<LayoutState>(File.ReadAllText(SettingsPath))??new();}
        catch{state=new();}
        if(state.Left is <0 or >3 || state.Right is <0 or >3 || state.Left==state.Right)state=new();
        state=state with{Ratio=Math.Clamp(state.Ratio,.22,.78)};
        selected=state.Left;
        Text="Spartan"; Icon=helmet; BackColor=Color.FromArgb(16,18,22);ForeColor=Color.WhiteSmoke;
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
        bar.BackColor=ToolButton.Surface;
        tabs=new[]{"GPT 1","GPT 2","PDFs","Whiteboard"}.Select((name,i)=>Make(name,()=>Choose(i))).ToArray();
        split=Make("Split",Toggle);
        sign=Make("Sign in",async()=>await Login(selected));
        snip=Make("Snip",CaptureRegion);
        voice=Make("Voice",async()=>await StartVoice(selected));
        voice.AccessibleDescription="Start the selected site's voice control using its existing microphone permission.";
        snip.AccessibleDescription="Drag to copy a screenshot. Hold Ctrl when releasing to also save a PNG to Downloads.";
#if SPARTAN_TEST_EXIT
        if(session!=null){
            exitTest=Make("Exit test",()=>{
                if(leaving)return;
                stop!.Set();
                UpdateTime();
            });
            exitTest.Tone=Tone.Warning;
            exitTest.AccessibleDescription="Immediately end this test session and return to Windows.";
        }
#endif
        focus=Make(session==null?"Start focus":"Emergency",async()=>await Confirm());
        focus.Tone=session==null?Tone.Primary:Tone.Warning;
        hints.SetToolTip(voice,voice.AccessibleDescription);
        hints.SetToolTip(snip,snip.AccessibleDescription);
        hints.SetToolTip(divider,"Drag to resize. Double-click for equal panes.");
        bar.Paint+=PaintBar;
        bar.Controls.Add(timer);
        divider.MouseEnter+=(_,_)=>divider.BackColor=ToolButton.Amber;
        divider.MouseLeave+=(_,_)=>divider.BackColor=Color.FromArgb(44,50,59);
        divider.DoubleClick+=(_,_)=>{state=state with{Ratio=.5};Arrange();Save();};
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
            UpdateTime();
            tick.Tick+=(_,_)=>UpdateTime();tick.Start();
            if(session!=null){
                using var ready=session.Signal("ready");
                using var active=session.Signal("active");
                ready.Set();
                // Wait briefly for the supervisor to switch input onto the study
                // desktop so Chrome initializes on an active desktop instead of an
                // inactive background desktop.
                active.WaitOne(1500);
            }
            if(chatSetup && session==null){
                // Reserve the profile for normal Chrome before loading any study pane.
                _=Login(0);
                Choose(0);
            }else RefreshLayout();
        };
        FormClosing+=async(_,e)=>{
            if(allowClose||e.CloseReason==CloseReason.WindowsShutDown ||
                (session==null && e.CloseReason==CloseReason.TaskManagerClosing))return;
            e.Cancel=true;
            if(session==null && !leaving)await ExitShell(false);
        };
        FormClosed+=(_,_)=>{
            tick.Dispose();stop?.Dispose();hints.Dispose();helmet.Dispose();
            if(hook!=0)Native.UnhookWindowsHookEx(hook);
            foreach(var b in browsers)b?.Dispose();
            chromeHost.Dispose();
        };
    }
    ToolButton Make(string label,Action action){
        var b=new ToolButton{Text=label};
        b.Click+=(_,_)=>action();
        bar.Controls.Add(b);return b;
    }
    void PaintBar(object? sender,PaintEventArgs e){
        var g=e.Graphics;
        int h=bar.Height, pad=h/5, size=h*2/3;
        g.DrawIcon(helmet,new Rectangle(pad,(h-size)/2,size,size));
        if(tabs[0].Left>h*2){
            using var face=new Font("Segoe UI",h*.26f,FontStyle.Bold,GraphicsUnit.Pixel);
            TextRenderer.DrawText(g,"SPARTAN",face,new Rectangle(pad+size+4,0,tabs[0].Left-size-pad-4,h),
                ForeColor,TextFormatFlags.VerticalCenter|TextFormatFlags.SingleLine);
        }
        using var rule=new Pen(Color.FromArgb(53,59,69));
        int x=(tabs[^1].Right+split.Left)/2;
        g.DrawLine(rule,x,h/4,x,h-h/4);
        g.DrawLine(rule,0,h-1,bar.Width,h-1);
    }
    void UpdateTime(){
        if(snip.Text!="Snip" && DateTime.UtcNow>=feedbackUntil)snip.Text="Snip";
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
        if(i<2 && browsers[i] is {Running:true} chrome)FocusBrowser(i,chrome);
    }
    void FocusBrowser(int i,ChromePane chrome){
        var host=panes[i];
        if(leaving || !Enabled || browsers[i]!=chrome || !host.Visible || chrome.Window==0 ||
           Native.GetParent(chrome.Window)!=host.Handle || !Native.IsWindowVisible(chrome.Window))return;
        var focus=Native.GetFocus();
        if(focus!=chrome.Window && !Native.IsChild(chrome.Window,focus))Native.SetFocus(chrome.Window);
    }
    internal void Toggle(){
        if(state.Split && selected==state.Right)state=state with{Left=state.Right,Right=state.Left};
        state=state with{Split=!state.Split};RefreshLayout();
    }
    void RefreshLayout(){
        for(int i=0;i<4;i++){
            bool visible=i==state.Left || (state.Split&&i==state.Right);
            panes[i].Visible=visible;
            tabs[i].Tone=i==selected?Tone.Selected:visible?Tone.Secondary:Tone.Plain;
            tabs[i].AccessibleDescription=i==selected?"Selected":visible?"Open in split view":"";
            tabs[i].Invalidate();
        }
        split.Text=state.Split?"Single":"Split";
        hints.SetToolTip(split,state.Split?"Show only the selected workspace":"Show two workspaces side by side");
        sign.Visible=session==null && selected<2;
        voice.Visible=selected<2;
        UpdateSignButton();
        divider.Visible=state.Split;
        Arrange();
        Save();
        if(state.Left<2 && browsers[state.Left]?.Running==true)browsers[state.Left]!.Wake(panes[state.Left]);
        if(state.Split && state.Right<2 && browsers[state.Right]?.Running==true)browsers[state.Right]!.Wake(panes[state.Right]);
        _=LoadPane(state.Left);
        if(state.Split)_=LoadPane(state.Right);
    }
    internal void Arrange(){
        if(ClientSize.Width<100 || WindowState==FormWindowState.Minimized)return;
        var w=ClientSize.Width;
        double scale=Math.Min(DeviceDpi/96d,w/860d);
        int D(int n)=>(int)Math.Round(n*scale);
        bool compact=w<D(1100);
        int h=D(56),gap=D(6),x=D(w>=D(1210)?144:58);
        bar.SetBounds(0,0,w,h);
        void Place(ToolButton b,int width){
            b.Compact=compact;
            b.SetBounds(x,D(10),D(width),D(36));
            x=b.Right+D(3);
        }
        int[] widths=compact?[68,68,54,100]:[94,94,80,125];
        for(int i=0;i<tabs.Length;i++)Place(tabs[i],widths[i]);
        x+=D(18);
        Place(split,compact?40:88);
        if(session==null && selected<2)Place(sign,compact?72:96);
#if SPARTAN_TEST_EXIT
        if(exitTest!=null)Place(exitTest,80);
#endif
        Place(snip,compact?56:80);
        Place(voice,compact?62:89);
        x=w-D(compact?112:136);
        Place(focus,compact?102:122);
        timer.SetBounds(focus.Left-D(94),0,D(94),h-1);
        if(timer.Font.Height>h*.55 || timer.Font.Height<h*.36){
            var old=timer.Font;
            timer.Font=new Font("Consolas",h*.35f,FontStyle.Bold,GraphicsUnit.Pixel);
            old.Dispose();
        }
        bar.Invalidate();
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
#endif
    internal IntPtr LoginWindow(int i){
        if(i>=2 || loginProcess is not {HasExited:false} p)return 0;
        p.Refresh();
        return p.MainWindowHandle;
    }
    void UpdateSignButton(){
        sign.Text=selected<2 && loginProcess!=null?"Show":
            selected<2 && chatVerification?"Verify":"Sign in";
    }
    bool PresentLogin(int i){
        var hwnd=LoginWindow(i);
        if(hwnd==0 || !Native.IsWindowVisible(hwnd))return false;
        Native.GetWindowThreadProcessId(hwnd,out int pid);
        if(pid!=loginProcess!.Id)return false;
        if(Native.IsIconic(hwnd))Native.ShowWindowAsync(hwnd,9); // SW_RESTORE
        if(Native.MonitorFromWindow(hwnd,0)==0){
            var area=Screen.FromControl(this).WorkingArea;
            Native.SetWindowPos(hwnd,0,area.X+area.Width/10,area.Y+area.Height/10,
                area.Width*8/10,area.Height*8/10,0x4000); // SWP_ASYNCWINDOWPOS
        }
        Native.SetForegroundWindow(hwnd);
        return true;
    }
    async Task LoadPane(int i){
        var host=panes[i];
        if(host.Controls.Count!=0 || loading[i] || leaving || (i<2 && browsers[i]?.Running==true))return;
        loading[i]=true;
        try{
            if(i>=2){
                // The previous desktop's WebView2 process may still be releasing
                // the shared local profile when the new shell starts.
                for(int attempt=0;!leaving;attempt++){
                    var local=new LocalPane{Dock=DockStyle.Fill,DefaultBackgroundColor=BackColor};
                    host.Controls.Add(local);
                    try{
                        await local.LoadPage(i==3,root,session!=null);
                        break;
                    }catch(COMException e) when(e.HResult==unchecked((int)0x800700AA) && attempt<8){
                        local.Dispose();
                        await Task.Delay(500);
                    }
                }
            }else{
                if(hook==0)throw new IOException("Chrome shortcuts could not be restricted. Reopen Spartan.");
                if(loginProcess is {HasExited:false})throw new IOException("Finish signing in and close the sign-in window.");
                var chrome=browsers[i]=new ChromePane(chromeHost);
                chrome.FocusRequested+=()=>FocusBrowser(i,chrome);
                if(session!=null)chrome.ChooseFiles=multiple=>StudyFiles.Pick(this,multiple,"ChatGPT");
                else chrome.SignInRequested+=async()=>{
                    if(browsers[i]==chrome && host.Visible)await Login(i);
                };
                chrome.Closed+=()=>{
                    if(IsHandleCreated && !leaving)BeginInvoke(()=> {
                        if(!loading[i] && !leaving && browsers[i]==chrome)Error(i,"Chrome closed.");
                    });
                };
                await chrome.Start(host,i==0?state.Chat:state.Chat2,slot:i);
                if(session==null)_=WatchChatSetup(i,chrome);
            }
        }catch(Exception e){
            if(!leaving){Program.Log(e);Error(i,e.Message);}
        }finally{
            loading[i]=false;
            if(i<2 && pendingLogin && !loading[0] && !loading[1]){
                pendingLogin=false;
                await Login(i);
            }
        }
    }
    async Task WatchChatSetup(int slot,ChromePane chrome){
        bool Current()=>!leaving && !IsDisposed && browsers[slot]==chrome && chrome.Running;
        for(int i=0;i<60 && Current();i++){
            await Task.Delay(1000);
            if(!Current() || loading[slot])return;
            string status;
            try{status=await chrome.ChatStatus().WaitAsync(TimeSpan.FromSeconds(3));}
            catch(Exception) when(!Current()){return;}
            catch(Exception e) when(e is IOException or TimeoutException or KeyNotFoundException){continue;}
            if(!Current() || loading[slot])return;
            if(status=="ready" || status=="loading"){
                chatVerification=false;
                if(selected<2)UpdateSignButton();
                if(status=="ready")return;
                continue;
            }
            if(status is not ("verify" or "loop"))continue;
            chatVerification=true;
            if(selected<2)UpdateSignButton();
            if(status=="loop"){
                ShowChatVerification(slot);
                return;
            }
        }
    }
    // Leave an interactive challenge alone. Replace only the terminal
    // error screen, and open regular Chrome only on a user click.
    internal void ShowChatVerification(int slot=0){
        if(session!=null || browsers[slot] is not {Running:true} chrome || panes[slot].Controls.Count!=0)return;
        Native.ShowWindow(chrome.Window,0);
        ShowLoginAction(slot,"ChatGPT needs a browser check","Verify in Chrome",
            "Use the Chrome window that opens. Close it when you see the message box.");
    }
    void ShowLoginAction(int i,string title,string? action,string detail){
        var host=panes[i];
        foreach(Control c in host.Controls.Cast<Control>().ToArray())c.Dispose();
        var layout=new TableLayoutPanel{Dock=DockStyle.Fill,RowCount=3,ColumnCount=1,Padding=new Padding(14)};
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent,50));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent,50));
        layout.Controls.Add(new Label{Text=title,TextAlign=ContentAlignment.BottomCenter,Dock=DockStyle.Fill},0,0);
        if(action!=null){
            var button=new Button{Text=action,AccessibleName=action,Anchor=AnchorStyles.None,AutoSize=true,
                Margin=new Padding(0,16,0,16),Padding=new Padding(15,6,15,6),FlatStyle=FlatStyle.Flat,
                BackColor=Color.WhiteSmoke,ForeColor=Color.Black,Cursor=Cursors.Hand};
            button.FlatAppearance.BorderSize=0;
            button.Click+=async(_,_)=>await Login(i);
            layout.Controls.Add(button,0,1);
        }
        layout.Controls.Add(new Label{Text=detail,TextAlign=ContentAlignment.TopCenter,Dock=DockStyle.Fill,
            ForeColor=Color.LightGray,Padding=new Padding(0,6,0,0)},0,2);
        host.Controls.Add(layout);
    }
    void Empty(int i){
        if(i<2){
            chatVerification=false;
            if(selected<2)UpdateSignButton();
        }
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
        if(i>=2||session!=null||leaving)return;
        if(loginProcess is {HasExited:false}){
            if(!PresentLogin(i))ShowLoginAction(i,"Waiting for Chrome to show a window","Show Chrome",
                "If Chrome is already open, close Spartan’s sign-in window to return here.");
            return;
        }
        if(loading[0] || loading[1]){pendingLogin=true;return;}
        loading[0]=loading[1]=true;
        try{
            for(int k=0;k<2;k++){
                var previous=browsers[k];
                browsers[k]=null;
                if(previous?.Window is { } hwnd && hwnd!=0)Native.ShowWindow(hwnd,0);
                previous?.Dispose();
                if(k==i || panes[k].Visible)
                    ShowLoginAction(k,"Opening Chrome…",null,"Switching to your Spartan ChatGPT profile.");
            }
            await chromeHost.Shutdown();
            chromeHost=new ChromeHost(root,session);
            if(leaving)return;
            var p=loginProcess=chromeHost.Login();
            UpdateSignButton();
            var wait=Stopwatch.StartNew();
            bool shown=false,delayed=false;
            while(!leaving && !p.HasExited){
                if(PresentLogin(i)){shown=true;break;}
                if(!delayed && wait.ElapsedMilliseconds>=12000){
                    delayed=true;
                    for(int k=0;k<2;k++)if(k==i || panes[k].Visible)
                        ShowLoginAction(k,"Chrome is taking longer than expected","Show Chrome",
                            "Check for an existing Spartan sign-in window in the taskbar.");
                }
                await Task.Delay(100);
            }
            if(leaving)return;
            if(!shown)throw new IOException("Chrome exited before a sign-in window appeared. Close any remaining Spartan sign-in windows and retry.");
            for(int k=0;k<2;k++)if(k==i || panes[k].Visible)
                ShowLoginAction(k,"ChatGPT is open in Chrome","Show Chrome",
                    "Finish signing in, then close that Chrome window to return to Spartan.");
            await p.WaitForExitAsync();
            if(leaving)return;
            if(p.ExitCode!=0)throw new IOException("Chrome closed unexpectedly. Choose Sign in to try again.");
            Empty(0);Empty(1);
        }catch(Exception e){
            if(!leaving){
                Program.Log(e);
                ShowLoginAction(i,"Chrome couldn't open the sign-in window","Retry Chrome",e.Message);
            }
            return;
        }
        finally{
            loginProcess?.Dispose();
            loginProcess=null;
            if(!leaving)UpdateSignButton();
            pendingLogin=false;
            loading[0]=loading[1]=false;
        }
        if(!leaving){
            if(panes[0].Visible)await LoadPane(0);
            if(panes[1].Visible)await LoadPane(1);
        }
    }
    async Task StartVoice(int i){
        if(leaving || i>=2 || !panes[i].Visible || !voice.Enabled)return;
        if(loading[i] || browsers[i] is not {Running:true} chrome){
            MessageBox.Show(this,"Wait for the chat to finish opening, then try Voice again.");
            return;
        }
        voice.Enabled=false;
        voice.Text="Opening";
        string status;
        try{
            FocusBrowser(i,chrome);
            status=await chrome.StartVoice();
        }catch(Exception e) when(e is IOException or TimeoutException or KeyNotFoundException or InvalidOperationException){
            status="unavailable";
        }finally{
            if(!leaving){voice.Enabled=true;voice.Text="Voice";}
        }
        if(leaving || selected!=i || browsers[i]!=chrome || status=="changed")return;
        var guidance=status switch{
            "denied" or "prompt"=> "Microphone access "+(status=="denied"?"is blocked":"needs permission")+" for this Spartan profile. "+
                (session==null?"Choose Sign in":"After focus, choose Sign in")+
                " and check Microphone in Chrome's site controls. Close that Chrome window when done.",
            "device"=>"Chrome can't access audio input. Check Windows microphone privacy and input settings.",
            "focus"=>"Tap inside the chat first, then try Voice again.",
            "missing"=>"No supported voice button is visible. Open a chat and check the site's microphone or voice control.",
            "disabled"=>"The site has disabled voice. Wait for any reply to finish and try again.",
            "unchanged"=>"The site received a click but didn't show a change. Check the chat before trying its own voice button.",
            _=>"Voice is unavailable in this view. Return to the chat and try again."
        };
        MessageBox.Show(this,guidance,tabs[i].Text+" voice");
    }
    async Task Confirm(){
        if(leaving)return;
        if(session!=null){
            using var request=session.Signal("request");
            request.Set();
            return;
        }
        if(loginProcess is {HasExited:false}){
            MessageBox.Show(this,"Close Spartan’s Chrome sign-in window before starting focus.");return;
        }
        if(loading.Any(b=>b)){
            // A pane can be usable just before its initial navigation completes.
            // Keep the explicit confirmation and avoid a second click in that case.
            focus.Enabled=false;
            focus.Text="Opening…";
            for(int n=0;n<50 && !leaving && loading.Any(b=>b) && loginProcess==null;n++)
                await Task.Delay(100);
            if(leaving)return;
            focus.Enabled=true;
            focus.Text="Start focus";
            if(loginProcess!=null)return;
        }
        if(loading.Any(b=>b)){
            MessageBox.Show(this,"A workspace is still opening. Try Start focus again in a moment.");return;
        }
        // A site can change its editor markup independently of the desktop.
        // Keep verification advisory. Only the sign-in controls open Chrome.
        var notice=(panes[0].Visible || panes[1].Visible) && chatVerification
            ?"ChatGPT may need verification. To verify before focus, cancel and choose Verify. Other workspaces will still be available.\n\n"
            :"";
        if(MessageBox.Show(this,$"Start {timer.Text} of focus on a separate Windows desktop?\n\n"+
            notice+
#if SPARTAN_TEST_EXIT
            "Testing only. Click Exit test beside Split to return to Windows immediately.\n\n"+
#endif
            "Save drafts first. Websites reload. Spartan requests a temporary Windows logon task for your account until the deadline.\n\n"+
            "Emergency opens a 20-second recovery prompt. You can also hold Ctrl + Alt + Shift + F12 for 3 seconds to open it.",
            "Start focus",MessageBoxButtons.OKCancel,MessageBoxIcon.Information)==DialogResult.OK)await ExitShell(true);
    }
    async Task ExitShell(bool start){
        if(leaving)return;
        leaving=true;bar.Enabled=false;
        selector?.Close();
        await Task.Yield();
        for(int i=0;i<2;i++){
            if(browsers[i] is not {Running:true} b)continue;
            try{
                var url=(await b.Evaluate("location.href").WaitAsync(TimeSpan.FromSeconds(1))).GetString()!;
                if(b.Allowed(url))state=i==0?state with{Chat=url}:state with{Chat2=url};
            }catch{}
        }
        Save();
        foreach(var b in browsers)b?.Dispose();
        await chromeHost.Shutdown();
        if(start)try{Session.Begin();}catch(Exception e){MessageBox.Show(this,e.Message,"Focus could not start");}
        allowClose=true;Close();
    }
    void CaptureRegion(){
        if(leaving || selector!=null || !Enabled || WindowState==FormWindowState.Minimized)return;
        var bounds=RectangleToScreen(new Rectangle(0,bar.Bottom,ClientSize.Width,ClientSize.Height-bar.Bottom));
        bounds=Rectangle.Intersect(bounds,Screen.FromControl(this).Bounds);
        if(bounds.Width<2 || bounds.Height<2)return;
        try{
            using var frame=new Bitmap(bounds.Width,bounds.Height,System.Drawing.Imaging.PixelFormat.Format24bppRgb);
            using(var g=Graphics.FromImage(frame))
                g.CopyFromScreen(bounds.Location,Point.Empty,bounds.Size);
            using var dialog=new Snip(frame,bounds.Location);
            selector=dialog;
            if(dialog.ShowDialog(this)!=DialogResult.OK || leaving)return;
            using var crop=dialog.Crop();
            if(dialog.SaveFile){
                Snip.SavePng(crop,Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),"Downloads","Spartan"));
            }
            using var png=new MemoryStream();
            Clipboard.SetDataObject(Snip.ClipboardImage(crop,png),true,10,40);
            snip.Text=dialog.SaveFile?"Saved":"Copied";
            feedbackUntil=DateTime.UtcNow.AddSeconds(2);
        }catch(Exception e){
            Program.Log(e);
            if(!leaving)MessageBox.Show(this,e.Message,"Screenshot");
        }finally{selector=null;}
    }
    internal static bool SnipShortcut(Keys key,bool shift,bool win)=>key==Keys.PrintScreen || (key==Keys.S && win && shift);
    // Desktop shortcuts only on the verified private study desktop. Browser
    // shortcuts only when Spartan or one of its child windows has focus.
    IntPtr Filter(int code,IntPtr w,IntPtr l){
        if(code>=0 && snipKey!=Keys.None && (w==0x101 || w==0x105) && (Keys)Marshal.ReadInt32(l)==snipKey){
            snipKey=Keys.None;
            return 1;
        }
        if(code>=0 && (w==0x100 || w==0x104)){
            var key=(Keys)Marshal.ReadInt32(l);
            bool ctrl=Native.GetAsyncKeyState(0x11)<0,shift=Native.GetAsyncKeyState(0x10)<0,alt=Native.GetAsyncKeyState(0x12)<0;
            bool win=Native.GetAsyncKeyState(0x5b)<0||Native.GetAsyncKeyState(0x5c)<0;
            var fg=Native.GetForegroundWindow();
            bool workspace=fg!=0 && (fg==Handle || browsers.Any(b=>b?.Window==fg));
            if(session!=null && workspace && SnipShortcut(key,shift,win)){
                if(snipKey==Keys.None && selector==null && !leaving && Enabled && IsHandleCreated)
                    BeginInvoke(CaptureRegion);
                snipKey=key;
                return 1;
            }
            if(session!=null && StudyDesktop.Block(key,ctrl,shift,alt,win))return 1;
            if(workspace){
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
