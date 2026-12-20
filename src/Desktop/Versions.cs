// SPDX-License-Identifier: MPL-2.0
using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using Watch;
namespace CodexLaunch;

internal sealed record Origin(Conversation Session,string Source,DateTimeOffset At){
    public string Date=>At==default?"—":At.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss");
    public string Evidence=>Ui.T(Source);
    public string Caption=>Session.DisplayName+" · "+Identity.Short(Session.Id);
    public string Project=>Safe.Project(Session.Project);
}
internal sealed record Revision(string Path,DateTime Modified,long Bytes,string Kind,bool Marked){
    public string Name=>System.IO.Path.GetFileName(Path);
    public string Date=>Modified.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss");
    public string Size=>Bytes.ToString("N0");
}

public partial class RevisionWindow:Window {
    readonly SearchLibrary library;
    readonly HashSet<string> extra=new(StringComparer.OrdinalIgnoreCase);
    CancellationTokenSource? active;
    string file="",summary="";
    bool working;
    static readonly StringComparer Same=StringComparer.OrdinalIgnoreCase;
    internal static void ShowFor(Window host,SearchLibrary library,DataGrid list){
        if(list.SelectedItems.Count>2){MessageBox.Show(host,Ui.Pick("请选择一份或两份文件。","Choose one or two files."));return;}
        var selected=list.SelectedItems.Cast<FileHit>().Where(h=>!h.Missing&&!h.IsDirectory).Select(h=>h.FullPath).Distinct(Same).Take(2).ToArray();
        new RevisionWindow(library,selected){Owner=host}.ShowDialog();
    }
    internal RevisionWindow(SearchLibrary source,string[] selected){
        library=source;
        InitializeComponent();Graphite.Apply(this);
        Loaded+=(_,_)=>LoadFiles(selected);
        Closed+=(_,_)=>{active?.Cancel();active?.Dispose();Difference.Clear();};
    }
    static readonly Regex Suffix=new(@"(?:[\s._\-（(]+(?:v(?:er(?:sion)?)?\s*\d+(?:\.\d+)*|rev\d+|draft\d*|final\d*|终稿|定稿|最终版|修改版?\d*|修订版?\d*|副本|\d{1,3}|20\d{6})[）)]?)+$",
        RegexOptions.IgnoreCase|RegexOptions.CultureInvariant,TimeSpan.FromMilliseconds(60));
    internal static string Family(string path)=>Suffix.Replace(Path.GetFileNameWithoutExtension(path),"").Trim();
    static bool Valid(string path,LibraryState state){
        try{return !state.Blocks(path) && DirectOpen.Resolve(path) is {IsDirectory:false,File:{} full} &&
            Same.Equals(full,path) && PreviewData.SafeFile(path);}
        catch{return false;}
    }
    internal static (Origin[] Rows,int Skipped) Trace(Profile profile,LibraryState state,string target,CancellationToken token){
        if(!Valid(target,state))throw new IOException();
        var entries=Conversation.History(profile,false,token,out var skipped);
        var found=new HashSet<Origin>();
        foreach(var chat in entries){
            if(state.Blocks(chat.Project))continue;
            token.ThrowIfCancellationRequested();
            try{
                var read=ConversationFiles.Read(chat,true,token,true,null,target,(kind,time)=>found.Add(new(chat,kind,time)));
                skipped+=read.Skipped;
            }catch(Exception e)when(e is IOException or UnauthorizedAccessException or ArgumentException or System.Text.Json.JsonException or InvalidOperationException or KeyNotFoundException){skipped++;}
        }
        return (found.OrderByDescending(x=>x.At).ToArray(),skipped);
    }
    internal static Revision[] Related(string target,string[] added,LibraryState state,CancellationToken token){
        var folder=Path.GetDirectoryName(target)!;
        if(!Valid(target,state))throw new IOException();
        var candidates=new HashSet<string>(added,Same){target};
        string family=Family(target);
        if(family!="" && folder!=Path.GetPathRoot(folder)){
            foreach(var item in new DirectoryInfo(folder).EnumerateFiles("*",new EnumerationOptions{
                AttributesToSkip=FileAttributes.ReparsePoint|FileAttributes.Hidden|FileAttributes.System|FileAttributes.Offline})){
                token.ThrowIfCancellationRequested();
                if(Same.Equals(item.Extension,Path.GetExtension(target)) && Same.Equals(Family(item.Name),family))
                    candidates.Add(item.FullName);
            }
        }
        var rows=new List<Revision>();
        foreach(var path in candidates){
            token.ThrowIfCancellationRequested();
            if(!Valid(path,state))continue;
            try{
                var info=new FileInfo(path);
                bool marked=state.Finals.TryGetValue(path.ToUpperInvariant(),out var hash);
                string kind=Same.Equals(target,path)?Ui.Pick("所选文件","Selected"):added.Contains(path,Same)?Ui.Pick("手动添加","Manual"):Ui.Pick("同名候选","Similar name");
                if(marked)kind=VersionText.Digest(path,token)==hash?Ui.Pick("已定稿","Final"):Ui.Pick("定稿后已变更","Changed since final");
                rows.Add(new(path,info.LastWriteTimeUtc,info.Length,kind,marked));
            }catch(Exception e)when(e is IOException or UnauthorizedAccessException){}
        }
        return rows.OrderByDescending(x=>x.Modified).ToArray();
    }
    CancellationToken Begin(){
        Pictures.Visibility=Visibility.Collapsed;ImageA.Source=ImageB.Source=null;
        active?.Cancel();active?.Dispose();active=new();working=true;Actions();return active.Token;
    }
    async void LoadFiles(string[] paths){
        var token=Begin();
        try{
            extra.Clear();Sources.ItemsSource=Copies.ItemsSource=null;Difference.Clear();
            file=paths.FirstOrDefault()??"";
            TitleLine.Text=Ui.Pick("拖入文件或点右侧选择","Drop a file here or choose one");
            Location.Text="";Pages.SelectedIndex=paths.Length==2?1:0;
            summary="";
            if(file==""){Info.Text=Ui.Pick("拖入两份文件可以直接比较。","Drop two files to compare.");return;}
            var state=library.State;
            if(!Valid(file,state))throw new IOException();
            TitleLine.Text=Path.GetFileName(file);Location.Text=file;
            if(paths.Length==2 && Valid(paths[1],state))extra.Add(paths[1]);
            Info.Text=Ui.Pick("正在核对本机会话…","Checking local chats…");
            var target=file;
            var added=extra.ToArray();
            var copies=await Task.Run(()=>Related(target,added,state,token),token);
            if(token.IsCancellationRequested)return;
            Populate(copies,added.FirstOrDefault());
            if(paths.Length==2){summary=Ui.Pick("仅比较所选文件，单独选一个文件可反查。","Choose one file to trace its source.");return;}
            var result=await Task.Run(()=>Trace(library.Profile,state,target,token),token);
            if(token.IsCancellationRequested)return;
            Sources.ItemsSource=result.Rows;
            summary=Ui.Pick($"匹配 {result.Rows.Length} 条 · 跳过 {result.Skipped} 项。按路径匹配，不能证明创建者。未含归档。",
                $"{result.Rows.Length} path matches · {result.Skipped} skipped. Not proof of authorship. Archives excluded.");
        }catch(OperationCanceledException){}catch{if(!token.IsCancellationRequested)summary=Ui.Pick("文件受限、已排除或不可读取。","Unavailable or excluded file.");}
        finally{if(!token.IsCancellationRequested){working=false;Actions();}}
    }
    void Populate(Revision[] rows,string? other){
        Copies.ItemsSource=rows;
        foreach(var row in rows.Where(x=>Same.Equals(x.Path,file)||Same.Equals(x.Path,other)))Copies.SelectedItems.Add(row);
    }
    void Selected(object sender,SelectionChangedEventArgs e)=>Actions();
    void ChooseTab(object sender,SelectionChangedEventArgs e)=>Actions();
    void Actions(){
        if(!IsLoaded || Compare==null)return;
        var single=Copies.SelectedItems.Count==1?Copies.SelectedItem as Revision:null;
        bool versions=Pages.SelectedIndex==1;
        Chat.Visibility=Pages.SelectedIndex==0?Visibility.Visible:Visibility.Collapsed;
        Chat.IsEnabled=Sources.SelectedItem is Origin;
        Peek.Visibility=Mark.Visibility=Compare.Visibility=versions?Visibility.Visible:Visibility.Collapsed;
        Peek.IsEnabled=single!=null && PreviewData.Accepts(single.Path);
        Mark.IsEnabled=!working && single!=null;
        Mark.Content=Ui.T(single?.Marked==true?"清除定稿":"标记定稿");
        Compare.IsEnabled=!working && Copies.SelectedItems.Count==2;
        More.IsEnabled=!working && Copies.Items.Count>0;
        if(!working)Info.Text=versions && Copies.Items.Count>0?Ui.Pick("同目录按名称匹配，仅供核对。按 Ctrl 选择两份比较。未保存的旧内容无法恢复。",
            "Similar names in this folder are candidates only. Ctrl-select two to compare. No backups are created."):summary;
    }
    async void RunDiff(object sender,RoutedEventArgs e){
        var pair=Copies.SelectedItems.Cast<Revision>().ToArray();if(pair.Length!=2)return;
        var token=Begin();Pages.SelectedIndex=2;Difference.Clear();Info.Text=Ui.Pick("比较中…","Comparing…");
        try{
            var text=await Task.Run(()=>VersionText.Compare(pair[0].Path,pair[1].Path,token),token);
            if(token.IsCancellationRequested)return;
            Difference.Text=text;
            if(pair.All(x=>PreviewData.RasterAllowed(x.Path))){
                var images=await Task.Run(()=>pair.Select(x=>PreviewData.Read(x.Path)?.Picture).ToArray(),token);
                if(!token.IsCancellationRequested && images[0] is {} a && images[1] is {} b){
                    ImageA.Source=a;ImageB.Source=b;
                    Pictures.Visibility=Visibility.Visible;
                    Difference.Text=$"A   {pair[0].Path}   {a.PixelWidth} × {a.PixelHeight}\nB   {pair[1].Path}   {b.PixelWidth} × {b.PixelHeight}\n"+
                        text.Split("\n\n").Last();
                }
            }
        }catch{if(!token.IsCancellationRequested)Difference.Text=Ui.Pick("文件有变动、过大或无法读取。","File changed, too large or unavailable.");}
        finally{if(!token.IsCancellationRequested){working=false;Actions();}}
    }
    async void MarkFile(object sender,RoutedEventArgs e){
        if(Copies.SelectedItem is not Revision row)return;
        var token=Begin();bool failed=false;
        try{
            string key=row.Path.ToUpperInvariant();
            var digest=row.Marked?"":await Task.Run(()=>VersionText.Digest(row.Path,token),token);
            token.ThrowIfCancellationRequested();
            if(!library.Change(s=>{
                if(s.Blocks(row.Path))throw new IOException();
                if(row.Marked)s.Finals.Remove(key);else s.Finals[key]=digest;
                return s;
            }))throw new IOException();
            var names=extra.ToArray();var target=file;
            var rows=await Task.Run(()=>Related(target,names,library.State,token),token);
            if(!token.IsCancellationRequested){Copies.ItemsSource=rows;Copies.SelectedItem=rows.FirstOrDefault(x=>Same.Equals(x.Path,row.Path));}
        }catch{failed=true;}
        finally{if(!token.IsCancellationRequested){working=false;Actions();if(failed)Info.Text=Ui.Pick("标记失败，请检查文件或权限。","Could not update final marker.");}}
    }
    void ShowChat(object sender,RoutedEventArgs args){
        if(Sources.SelectedItem is Origin entry){
            var picker=new ChatPicker(library.Profile,entry.Session.Id,entry.Session){Owner=this};
            picker.Search.Text=Path.GetFileName(file);picker.AllHistory.IsChecked=true;picker.ShowDialog();
        }
    }
    void Preview(object sender,RoutedEventArgs args){
        if(Copies.SelectedItem is Revision item)new PreviewWindow(item.Path,OfficeMode.IsChecked==true){Owner=this}.ShowDialog();
    }
    string[] Browse(bool multi){
        var dialog=new OpenFileDialog{Multiselect=multi,AddToRecent=false,DereferenceLinks=false,CheckFileExists=true};
        return dialog.ShowDialog(this)==true?dialog.FileNames:[];
    }
    void AddFile(object sender,RoutedEventArgs args){if(Browse(false).FirstOrDefault() is {} other)LoadFiles([file,other]);}
    void PickFile(object sender,RoutedEventArgs args){if(Browse(true) is {Length:>0} paths)Choose(paths);}
    void Choose(string[] paths){
        if(paths.Length is 1 or 2)LoadFiles(paths);
        else Info.Text=Ui.Pick("请选择一份或两份文件。","Choose one or two files.");
    }
    void DragFiles(object sender,DragEventArgs e){e.Effects=e.Data.GetDataPresent(DataFormats.FileDrop)?DragDropEffects.Copy:DragDropEffects.None;e.Handled=true;}
    void Dropped(object sender,DragEventArgs e){e.Handled=true;if(e.Data.GetData(DataFormats.FileDrop) is string[] paths)Choose(paths);}
}
