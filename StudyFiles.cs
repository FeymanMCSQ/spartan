namespace Spartan;

// No shell namespace, context menus, address field, shortcut resolution or executable attachments.
internal static class StudyFiles
{
    static readonly HashSet<string> Types=new(StringComparer.OrdinalIgnoreCase){
        ".pdf",".txt",".md",".csv",".docx",".xlsx",".pptx",".rtf",".tex",".jpg",".jpeg",".webp",".png",".gif",".mp3",".wav",".mp4"
    };
    internal static bool Eligible(string path){
        try{
            return Types.Contains(Path.GetExtension(path)) && File.Exists(path) &&
                (File.GetAttributes(path)&(FileAttributes.ReparsePoint|FileAttributes.Hidden|FileAttributes.System))==0;
        }catch(IOException){return false;}catch(UnauthorizedAccessException){return false;}
    }
    internal static string[] Pick(Form owner,bool multiple,string site){
        using var dialog=new Form{Text="Attach to "+site,StartPosition=FormStartPosition.CenterParent,
            ClientSize=new Size(600,430),MinimizeBox=false,MaximizeBox=false,FormBorderStyle=FormBorderStyle.FixedDialog,
            BackColor=owner.BackColor,ForeColor=owner.ForeColor,Font=owner.Font};
        var library=new ComboBox{Left=16,Top=14,Width=378,DropDownStyle=ComboBoxStyle.DropDownList};
        var back=new Button{Text="Up",Left=404,Top=14,Width=180,Height=30,FlatStyle=FlatStyle.Flat};
        var folder=new Label{Left=16,Top=54,Width=568,AutoEllipsis=true};
        var list=new ListBox{Left=16,Top=84,Width=568,Height=285,BackColor=owner.BackColor,ForeColor=owner.ForeColor,
            SelectionMode=multiple?SelectionMode.MultiExtended:SelectionMode.One};
        var cancel=new Button{Text="Cancel",Left=220,Top=382,Width=170,Height=34,FlatStyle=FlatStyle.Flat,DialogResult=DialogResult.Cancel};
        var ok=new Button{Text="Attach",Left=404,Top=382,Width=180,Height=34,FlatStyle=FlatStyle.Flat};
        dialog.Controls.AddRange([library,back,folder,list,cancel,ok]);dialog.CancelButton=cancel;
        var roots=new[]{Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),"Downloads"),
            Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory)}
            .Where(d=>Path.IsPathFullyQualified(d)&&!d.StartsWith(@"\\")&&Directory.Exists(d)).Distinct().ToArray();
        if(roots.Length==0)return [];
        var paths=new List<string>();
        var trail=new Stack<string>();
        string[] chosen=[];
        void ShowFolder(){
            paths.Clear();list.Items.Clear();
            folder.Text=trail.Peek();back.Enabled=trail.Count>1;
            try{
                foreach(var d in Directory.EnumerateDirectories(trail.Peek()).Order()){
                    if((File.GetAttributes(d)&(FileAttributes.ReparsePoint|FileAttributes.Hidden|FileAttributes.System))!=0)continue;
                    paths.Add(d);list.Items.Add(Path.GetFileName(d)+@"\");
                }
                foreach(var f in Directory.EnumerateFiles(trail.Peek()).Where(Eligible).Order()){
                    paths.Add(f);list.Items.Add(Path.GetFileName(f));
                }
            }catch(Exception e) when(e is IOException or UnauthorizedAccessException){folder.Text="Folder unavailable";}
        }
        library.Items.AddRange(roots);
        library.SelectedIndexChanged+=(_,_)=>{trail.Clear();trail.Push(roots[library.SelectedIndex]);ShowFolder();};
        library.SelectedIndex=0;
        back.Click+=(_,_)=>{if(trail.Count>1)trail.Pop();ShowFolder();};
        ok.Click+=(_,_)=>{
            var selection=list.SelectedIndices.Cast<int>().Select(n=>paths[n]).ToArray();
            if(selection.Length==1 && Directory.Exists(selection[0])){
                if(!File.GetAttributes(selection[0]).HasFlag(FileAttributes.ReparsePoint)){
                    trail.Push(selection[0]);ShowFolder();
                }
            }else if(selection.Length>0 && selection.All(Eligible)){chosen=selection;dialog.DialogResult=DialogResult.OK;}
        };
        list.DoubleClick+=(_,_)=>ok.PerformClick();
        return dialog.ShowDialog(owner)==DialogResult.OK?chosen:[];
    }
}
