using System.Diagnostics;

namespace Spartan;

// All interactive requests reach the independent recovery process. The timer
// and desktop restoration must continue even if this dialog becomes unresponsive.
internal static class Recovery
{
    internal static readonly TimeSpan Delay=TimeSpan.FromSeconds(20);
    internal static bool Confirmed(TimeSpan elapsed,string expected,string typed)=>
        elapsed>=Delay && expected.Length==6 && typed==expected;

    public static Thread Prompt(Session session){
        var thread=new Thread(()=>{
            try{
                using var stop=session.Signal("stop");
                using var form=new Form{
                    Text="Spartan emergency recovery",StartPosition=FormStartPosition.CenterScreen,
                    ClientSize=new Size(490,215),FormBorderStyle=FormBorderStyle.FixedDialog,
                    MaximizeBox=false,MinimizeBox=false,TopMost=true,BackColor=Color.FromArgb(24,24,24),
                    ForeColor=Color.WhiteSmoke,Font=new Font("Segoe UI",11)
                };
                var code=Random.Shared.Next(100000,1000000).ToString();
                var label=new Label{Left=20,Top=18,Width=455,Height=80};
                var entry=new TextBox{Left=22,Top=101,Width=440,MaxLength=6,ShortcutsEnabled=false,Enabled=false};
                var keep=new Button{Text="Keep studying",Left=20,Width=190,Top=154,Height=40,FlatStyle=FlatStyle.Flat,DialogResult=DialogResult.Cancel};
                var leave=new Button{Text="Return to Windows",Left=236,Top=154,Width=226,Height=40,Enabled=false,FlatStyle=FlatStyle.Flat};
                form.Controls.AddRange([entry,label,leave,keep]);
                form.CancelButton=keep;
                var clock=Stopwatch.StartNew();
                using var tick=new System.Windows.Forms.Timer{Interval=150};
                void Update(){
                    if(stop.WaitOne(0) || !session.Active(DateTimeOffset.UtcNow)){form.Close();return;}
                    var wait=(int)Math.Ceiling((Delay-clock.Elapsed).TotalSeconds);
                    label.Text=wait>0?$"Emergency exit available in {wait} seconds.\nYour study timer continues while you wait.":
                        $"To end this session early, type {code} below.\nThen choose Return to Windows.";
                    if(wait<=0 && !entry.Enabled){entry.Enabled=true;entry.Focus();}
                    leave.Enabled=Confirmed(clock.Elapsed,code,entry.Text);
                }
                tick.Tick+=(_,_)=>Update();
                entry.TextChanged+=(_,_)=>Update();
                leave.Click+=(_,_)=>{if(Confirmed(clock.Elapsed,code,entry.Text)){stop.Set();form.Close();}};
                form.Shown+=(_,_)=>{clock.Restart();Update();tick.Start();form.Activate();};
                form.ShowDialog();
            }catch(Exception e){Program.Log(e);}
        }){IsBackground=true};
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return thread;
    }
}
