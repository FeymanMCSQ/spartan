using System.Drawing.Drawing2D;

namespace Spartan;

internal enum Tone { Plain, Secondary, Selected, Primary, Warning }

// Keep native button behavior, tab stops and automation names, even in icon-only mode.
internal sealed class ToolButton : Button
{
    public static readonly Color Surface=Color.FromArgb(21,24,29);
    public static readonly Color Amber=Color.FromArgb(255,189,105);
    internal Tone Tone;
    internal bool Compact;
    bool hover,pressed;
    public ToolButton(){
        FlatStyle=FlatStyle.Flat;
        FlatAppearance.BorderSize=0;
        BackColor=Surface;
        Cursor=Cursors.Hand;
        DoubleBuffered=true;
        ResizeRedraw=true;
    }
    protected override void OnMouseEnter(EventArgs e){hover=true;base.OnMouseEnter(e);Invalidate();}
    protected override void OnMouseLeave(EventArgs e){hover=false;base.OnMouseLeave(e);Invalidate();}
    protected override void OnMouseDown(MouseEventArgs e){pressed=true;base.OnMouseDown(e);Invalidate();}
    protected override void OnMouseUp(MouseEventArgs e){pressed=false;base.OnMouseUp(e);Invalidate();}
    protected override void OnPaint(PaintEventArgs e){
        var g=e.Graphics;
        g.Clear(Surface);
        g.SmoothingMode=SmoothingMode.AntiAlias;
        var (bg,fg)=Tone switch{
            Tone.Primary=>(Amber,Surface),
            Tone.Warning=>(Color.FromArgb(70,37,41),Color.FromArgb(255,169,163)),
            Tone.Selected=>(Color.FromArgb(60,47,34),Amber),
            Tone.Secondary=>(Color.FromArgb(46,51,60),Color.WhiteSmoke),
            _=>(Surface,Color.FromArgb(201,207,217))
        };
        if(!Enabled)fg=Color.Gray;
        else if(hover)bg=pressed?ControlPaint.Dark(bg,.1f):ControlPaint.Light(bg,.12f);
        var bounds=new Rectangle(1,1,Width-2,Height-2);
        var radius=new Size(Height/4,Height/4);
        using var fill=new SolidBrush(bg);
        g.FillRoundedRectangle(fill,bounds,radius);
        if(Focused && ShowFocusCues){
            using var outline=new Pen(fg);
            g.DrawRoundedRectangle(outline,bounds,radius);
        }
        bool iconOnly=Compact && Text is "Split" or "Single" or "Snip" or "Voice";
        bool icon=iconOnly || (!Compact && Text is not ("Exit test" or "Emergency" or "Copied" or "Saved" or "Opening" or "Opening…"));
        int size=Height/2, gap=icon && !iconOnly?Height/5:0;
        using var font=new Font("Segoe UI Semibold",Height*.375f,FontStyle.Regular,GraphicsUnit.Pixel);
        const TextFormatFlags flags=TextFormatFlags.NoPadding|TextFormatFlags.SingleLine|TextFormatFlags.VerticalCenter|TextFormatFlags.NoPrefix;
        var label=iconOnly?"":Text;
        int width=TextRenderer.MeasureText(g,label,font,Size.Empty,flags).Width;
        int x=(Width-width-gap-(icon?size:0))/2;
        if(icon){
            var state=g.Save();
            g.TranslateTransform(x,(Height-size)/2f);
            g.ScaleTransform(size/20f,size/20f);
            DrawSymbol(g,fg);
            g.Restore(state);
            x+=size+gap;
        }
        if(!iconOnly)TextRenderer.DrawText(g,label,font,new Rectangle(x,0,Width-x,Height),fg,flags);
    }
    void DrawSymbol(Graphics g,Color color){
        using var p=new Pen(color,1.65f){LineJoin=LineJoin.Round,StartCap=LineCap.Round,EndCap=LineCap.Round};
        void Line(params Point[] points)=>g.DrawLines(p,points);
        switch(Text){
            case "ChatGPT":
                g.DrawRoundedRectangle(p,new Rectangle(2,3,16,12),new Size(4,4));
                Line(new(6,15),new(4,18),new(10,15));
                foreach(int x in new[]{6,10,14})g.FillEllipse(p.Brush,x-1,8,2,2);
                break;
            case "Gemini":
                using(var star=new GraphicsPath()){
                    star.AddBeziers(new Point[]{new(10,0),new(11,7),new(13,9),new(20,10),new(13,11),new(11,13),new(10,20),new(9,13),new(7,11),new(0,10),new(7,9),new(9,7),new(10,0)});
                    g.FillPath(p.Brush,star);
                }
                break;
            case "PDFs":
                Line(new(11,2),new(4,2),new(4,18),new(16,18),new(16,7),new(11,2),new(11,7),new(16,7));
                g.DrawLine(p,7,11,13,11);g.DrawLine(p,7,14,11,14);
                break;
            case "Whiteboard":
                Line(new(2,18),new(3,13),new(14,2),new(18,6),new(7,17),new(2,18));
                g.DrawLine(p,11,5,15,9);g.DrawLine(p,12,18,18,18);
                break;
            case "Split": case "Single":
                g.DrawRoundedRectangle(p,new Rectangle(2,3,16,14),new Size(2,2));
                if(Text=="Split")g.DrawLine(p,10,3,10,17);
                break;
            case "Snip":
                for(int i=0;i<4;i++){
                    Line(new(3,7),new(3,3),new(7,3));
                    g.TranslateTransform(20,0);g.RotateTransform(90);
                }
                g.DrawEllipse(p,7,7,6,6);
                break;
            case "Voice":
                g.DrawRoundedRectangle(p,new Rectangle(7,1,6,11),new Size(3,3));
                g.DrawArc(p,4,3,12,12,0,180);g.DrawLine(p,10,15,10,18);
                break;
            case "Start focus":
                g.FillPolygon(p.Brush,new Point[]{new(5,2),new(17,10),new(5,18)});
                break;
            default:
                g.DrawEllipse(p,7,2,6,6);g.DrawArc(p,3,11,14,14,180,180);
                break;
        }
    }
}
