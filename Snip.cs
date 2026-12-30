using System.Drawing.Imaging;

namespace Spartan;

// The frozen image is local to this user-initiated selection. The overlay
// draws on a separate surface so its instructions never appear in the crop.
internal sealed class Snip : Form
{
    readonly Bitmap image;
    Point? start;
    Rectangle selection;
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal bool SaveFile {get;private set;}
    internal Snip(Bitmap image,Point location){
        this.image=image;
        AutoScaleMode=AutoScaleMode.None;
        FormBorderStyle=FormBorderStyle.None;
        StartPosition=FormStartPosition.Manual;
        Bounds=new Rectangle(location,image.Size);
        ShowInTaskbar=false;
        DoubleBuffered=true;
        Cursor=Cursors.Cross;
        KeyDown+=(_,e)=>{if(e.KeyCode==Keys.Escape)DialogResult=DialogResult.Cancel;};
        MouseDown+=(_,e)=>{
            if(e.Button==MouseButtons.Right){DialogResult=DialogResult.Cancel;return;}
            if(e.Button!=MouseButtons.Left)return;
            start=e.Location;
            selection=Rectangle.Empty;
            Capture=true;
            Invalidate();
        };
        MouseMove+=(_,e)=>{
            if(start is not Point first)return;
            selection=RegionOf(first,e.Location,image.Size);
            Invalidate();
        };
        MouseUp+=(_,e)=>{
            if(e.Button!=MouseButtons.Left || start is not Point first)return;
            selection=RegionOf(first,e.Location,image.Size);
            start=null;
            Capture=false;
            if(selection.Width<2 || selection.Height<2){Invalidate();return;}
            SaveFile=ModifierKeys.HasFlag(Keys.Control);
            DialogResult=DialogResult.OK;
        };
    }
    internal static Rectangle RegionOf(Point a,Point b,Size size)=>Rectangle.Intersect(
        new Rectangle(Point.Empty,size),Rectangle.FromLTRB(Math.Min(a.X,b.X),Math.Min(a.Y,b.Y),
            Math.Max(a.X,b.X),Math.Max(a.Y,b.Y)));
    protected override void OnPaint(PaintEventArgs e){
        var g=e.Graphics;
        g.DrawImageUnscaled(image,0,0);
        using var shade=new SolidBrush(Color.FromArgb(115,0,0,0));
        g.FillRectangle(shade,ClientRectangle);
        if(start==null){
            const string help="Drag to copy   •   Hold Ctrl to also save a PNG   •   Esc to cancel";
            using var font=new Font("Segoe UI",11);
            var size=TextRenderer.MeasureText(help,font);
            var box=new Rectangle((Width-size.Width)/2-12,18,size.Width+24,size.Height+16);
            g.FillRectangle(Brushes.Black,box);
            TextRenderer.DrawText(g,help,font,box,Color.White,TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter);
        }else if(selection.Width>0 && selection.Height>0){
            g.DrawImage(image,selection,selection,GraphicsUnit.Pixel);
            using var edge=new Pen(Color.DeepSkyBlue,2);
            g.DrawRectangle(edge,selection);
        }
    }
    internal Bitmap Crop()=>image.Clone(selection,PixelFormat.Format24bppRgb);
    internal static DataObject ClipboardImage(Bitmap crop,MemoryStream png){
        crop.Save(png,ImageFormat.Png);
        png.Position=0;
        var data=new DataObject();
        data.SetImage(crop);
        data.SetData("PNG",false,png);
        return data;
    }
    internal static string SavePng(Bitmap crop,string folder){
        Directory.CreateDirectory(folder);
        var name=Path.Combine(folder,$"Spartan-{DateTime.Now:yyyyMMdd-HHmmss-fff}.png");
        using var file=new FileStream(name,FileMode.CreateNew,FileAccess.Write);
        crop.Save(file,ImageFormat.Png);
        return name;
    }
}
