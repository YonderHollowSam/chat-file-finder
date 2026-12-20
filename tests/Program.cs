// SPDX-License-Identifier: MPL-2.0
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using CodexLaunch;
using SamplingHours=WatchDesktop.SamplingHours;
using QuotaJournal=WatchDesktop.QuotaJournal;
using BalanceChange=WatchDesktop.BalanceChange;
using Watch;

sealed class Fake : LaunchOps
{
    public int Checks, Opens, Diagnostics;
    public bool Active,Blocked,Missing,WaitForCancel,Safe=true;
    public Result Outcome=Result.Ready;
    public DesktopStatus Startup=DesktopStatus.Ready;
    internal override Install? Locate()=>Missing?null:new(){Root="test",Version="26.1212.4238.0"};
    internal override bool Running()=>Active;
    internal override bool Busy()=>Blocked;
    internal override bool Verified(Install pkg)=>Safe;
    internal override void Regular(){Opens++;Active=true;}
    internal override void Monitored(Install pkg){Diagnostics++;Active=true;}
    internal override DesktopStatus Poll(StartupLog log)=>Startup;
    internal override Result Check(Install pkg,CancellationToken token){
        Interlocked.Increment(ref Checks);
        if(WaitForCancel && token.WaitHandle.WaitOne(3000))return Result.Canceled;
        return Outcome;
    }
}
static class Program
{
    static int pass;
    static void Assert(bool ok,string label) {
        if(!ok)throw new Exception(label);
        Console.WriteLine("PASS "+label);pass++;
    }
    static void Click(Button b)=>b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    static void Save(Launcher l,string name) {
        SaveVisual(l.Panel,name);
    }
    static void SaveVisual(FrameworkElement root,string name) {
        root.UpdateLayout();
        var margin=root.Margin;
        var frame=new Rect(0,0,root.ActualWidth+margin.Left+margin.Right,root.ActualHeight+margin.Top+margin.Bottom);
        var visual=new DrawingVisual();
        using(var dc=visual.RenderOpen()){
            dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(16,16,16)),null,frame);
            dc.DrawRectangle(new VisualBrush(root){ViewboxUnits=BrushMappingMode.Absolute,Viewbox=frame},null,frame);
        }
        var bitmap=new RenderTargetBitmap((int)frame.Width,(int)frame.Height,96,96,PixelFormats.Pbgra32);
        bitmap.Render(visual);
        var pixels=new byte[bitmap.PixelWidth*bitmap.PixelHeight*4];
        bitmap.CopyPixels(pixels,bitmap.PixelWidth*4,0);
        int delta=0;
        for(int i=0;i<pixels.Length;i+=4)delta=Math.Max(delta,Math.Max(Math.Abs(pixels[i]-pixels[i+1]),Math.Abs(pixels[i+1]-pixels[i+2])));
        Assert(delta<=1,name+" grayscale palette");
        var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(bitmap));
        Directory.CreateDirectory("artifacts/checks");
        using var file=File.Create($"artifacts/checks/{name}.png");png.Save(file);
    }
    static async Task Wait(Launcher l) {
        for(int i=0;l.Busy && i<400;i++)await Task.Delay(15);
        Assert(!l.Busy,"returns to idle");
    }
    static void DirectFiles(Launcher launcher,string tmp)
    {
        string path=Path.Combine(tmp,"测试 文档 (1).pdf");
        File.WriteAllText(path,"test");
        string second=Path.Combine(Directory.CreateDirectory(Path.Combine(tmp,"同名项目")).FullName,Path.GetFileName(path));
        File.WriteAllText(second,"second");
        string program=Path.Combine(tmp,"禁止.exe");
        File.WriteAllText(program,"test");
        string uri=new Uri(path).AbsoluteUri;
        string link="[打开文档]("+path.Replace('\\','/').Replace(" ","%20")+")";
        foreach(var x in new[]{path,"\""+path+"\"","\x60"+path+"\x60",uri,link,"/"+path.Replace('\\','/')})
            Assert(DirectOpen.Resolve(x) is {Ready:true} a && a.File==path,"resolve exact path");
        Assert(DirectOpen.Resolve(second).File==second && !DirectOpen.Resolve(Path.GetFileName(path)).Ready,
            "do not guess same filename across projects");
        foreach(string x in new[]{"",program,"https://invalid.example/file.pdf",@"\\server\share\doc.pdf",
            "file://server/share/doc.pdf",path+":ads",path+"%3Aother",path+"\n"+second,path+".unknown",path+"*"})
            Assert(!DirectOpen.Resolve(x).Ready,"reject invalid or unsafe file");
        foreach(string ext in new[]{".lnk",".ps1",".cmd",".url",".bat",".vbs"}){
            var item=path+ext;File.WriteAllText(item,"blocked");
            Assert(DirectOpen.Resolve(item) is {File:not null,Ready:false},"locate only "+ext);
        }
        Assert(!LocalPath.DrivePath("C:\\sample\\file.txt:other") && !LocalPath.DrivePath("C:\\sample\\file\u202Etxt.pdf"),"reject alternate streams and direction overrides");
        Assert(!LocalPath.DirectoryAllowed(@"\\server\share") && !LocalPath.DirectoryAllowed("relative"),"reject network and relative folders before lookup");
        string folder=Path.GetDirectoryName(second)!;
        var directoryLink="[folder](<"+folder.Replace('\\','/')+">)";
        foreach(var raw in new[]{folder,folder+"\\",directoryLink,new Uri(folder).AbsoluteUri,
            folder.Replace(" ","%20"),"\""+folder+"\""}){
            Assert(DirectOpen.Resolve(raw) is {Ready:true,IsDirectory:true} found && found.File==folder,"local folder path");
        }
        var openFolder=DirectOpen.Explorer(folder,true);
        Assert(!openFolder.UseShellExecute && openFolder.ArgumentList.SequenceEqual([folder]) &&
            Path.GetFileName(openFolder.FileName)=="explorer.exe","folder uses Explorer with a single argument");
        Assert(DirectOpen.Explorer(path,false).Arguments.StartsWith("/select,"),"file reveal keeps select behavior");
        Assert(!DirectOpen.Resolve(folder+":stream").Ready && !DirectOpen.Resolve(@"\\server\folder").Ready &&
            !DirectOpen.Resolve("file://server/folder/").Ready,"folder rejects ADS and network");
        var input=new DataObject(DataFormats.FileDrop,new[]{path});
        Assert(DirectOpen.ReadDrop(input)==path,"one copied file");
        Assert(DirectOpen.ReadDrop(new DataObject(DataFormats.FileDrop,new[]{path,second}))==null,"no batch");
        Assert(DirectOpen.ReadDrop(new DataObject(DataFormats.UnicodeText,link))==link,"copied link");
        int opened=0;
        var card=launcher.Files;
        card.OpenInShell=p=>{if(p==path)opened++;};
        var locations=new List<string>();
        card.LocateInShell=locations.Add;
        card.PickForLocation=()=>null;
        Click(card.Locate);
        Assert(card.Locate.IsVisible && locations.Count==0 && opened==0,"folder button always visible, cancel does nothing");
        card.PickForLocation=()=>second;
        Click(card.Locate);
        Assert(locations.SequenceEqual([second]) && card.PathBox.Text==second && opened==0,"choose to reveal without opening");
        card.PathBox.Text=link;Click(card.Locate);
        Assert(locations.Last()==path && locations.Count==2 && opened==0,"reveal pasted link before opening");
        card.PathBox.Text=path+".missing";Click(card.Locate);
        Assert(locations.Count==2 && opened==0 && card.Locate.IsVisible,"invalid input never reuses a previous path");
        card.PathBox.Text=link;Click(card.LaunchFile);
        Assert(opened==1 && card.PathBox.Text==path && card.Locate.IsVisible,"inline handoff");
        card.OpenPath(program);
        Assert(opened==1 && card.Locate.IsVisible && card.Status.Text.Contains("不自动打开"),"no executable handoff");
        Click(card.Locate);
        Assert(locations.Last()==program && opened==1,"locate restricted file without executing it");
        card.OpenPath(null);
        Assert(opened==1 && card.Locate.IsVisible && card.Status.Text.Contains("一次"),"multiple drop message");
        var failure=DirectOpen.Open(path,_=>throw new System.ComponentModel.Win32Exception(1155));
        Assert(failure.File==path && failure.Error!.Contains("未设置"),"missing file association fallback");
        var window=QuickFiles.Create(failure);
        window.Left=-2250;window.Top=-1800;window.WindowStartupLocation=WindowStartupLocation.Manual;
        window.Show();
        var inner=(FileCard)window.Content;
        Assert(inner.Locate.IsVisible && inner.Status.Text.Contains("未设置"),"quick view exposes locate");
        inner.PathBox.Text="";
        Assert(inner.Locate.IsVisible,"folder action remains visible in blank quick window");
        SaveVisual(inner,"file");
        inner.LocateInShell=locations.Add;
        inner.PathBox.Text=second;
        Click(inner.Locate);
        Assert(window.IsVisible && locations.Last()==second && opened==1,"quick locate does not submit or launch");
        card.PickForLocation=null;card.LocateInShell=null;
        inner.OpenInShell=p=>opened++;
        inner.OpenPath(path);
        Assert(opened==2 && !window.IsVisible && launcher.IsVisible,"close only the quick window");
        string? openedFolder=null;
        card.OpenInShell=p=>openedFolder=p;
        card.PathBox.Text=directoryLink;Click(card.LaunchFile);
        Assert(openedFolder==folder && card.Status.Text.Contains("文件夹"),"open folder via file card");
        card.LocateInShell=locations.Add;Click(card.Locate);
        Assert(locations.Last()==folder && card.Status.Text.Contains("文件夹"),"folder locate via file card");
        card.LocateInShell=null;
        card.PathBox.Text="";card.OpenInShell=null;
    }
    sealed class StopScan(CancellationTokenSource source):IProgress<int> {
        public void Report(int n){source.Cancel();}
    }
    static async Task ChatFiles(string tmp)
    {
        var home=Directory.CreateDirectory(Path.Combine(tmp,"chat-test")).FullName;
        var dir=Directory.CreateDirectory(Path.Combine(home,"sessions")).FullName;
        var project=Directory.CreateDirectory(Path.Combine(home,"A")).FullName;
        string Make(string name) {
            var file=Path.GetFullPath(Path.Combine(project,name));Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file,"fixture");return file;
        }
        var direct=Make("设计 报告(2).pdf");
        var changed=Make("图表.png");
        File.Copy("src/Desktop/Graphite.png",changed,true);
        var src=Make("src/test.cs");
        var one=Make("第一版/结果.xlsx");var two=Make("第二版/结果.xlsx");
        var ignored=Make("hidden.txt");
        var rollout=Path.Combine(dir,"rollout-test-001.jsonl");
        string Row(string type,object payload)=>JsonSerializer.Serialize(new{type,payload,timestamp=DateTimeOffset.UtcNow});
        string Message(string role,string text)=>Row("response_item",new{role,type="message",content=new[]{new{text}}});
        var header=Row("session_meta",new{id="test-001",cwd=project});
        File.WriteAllLines(rollout,new[]{header,
            Message("user",ignored),
            Message("assistant","[报告]("+direct.Replace('\\','/').Replace(" ","%20")+")\n\u0060结果.xlsx\u0060\n[src](src/test.cs#L5)"),
            Row("event_msg",new{type="item_completed",thread_id="test-001",item=new{type="FileChange",status="completed",changes=new Dictionary<string,object>{{changed,new{type="add"}}}}}),
            Row("event_msg",new{type="item_completed",thread_id="other",item=new{type="AgentMessage",content=new[]{new{text=ignored}}}}),
            Row("response_item",new{type="function_call_output",output=ignored}),
            Message("assistant","[外部](https://invalid.example/hidden.txt)")});
        var profile=Profile.Open(home);
        var chat=Conversation.Recent(profile,default).Single();
        var r=ConversationFiles.Read(chat,false,default);
        Assert(r.Hits.Any(x=>x.FullPath==direct),"CJK escaped Markdown link and parentheses");
        Assert(r.Hits.Any(x=>x.FullPath==src),"relative link and line anchor");
        Assert(r.Hits.Any(x=>x.FullPath==changed&&x.Source=="文件变动"),"completed file changes");
        Assert(r.Hits.Count(x=>x.Source=="同名候选")==2 && r.Hits.Any(x=>x.FullPath==one) && r.Hits.Any(x=>x.FullPath==two),"ambiguous filenames clearly separated");
        Assert(!r.Hits.Any(x=>x.FullPath==ignored),"ignore user, tool, remote and other thread paths");
        Assert(ConversationFiles.Search(project,null,"结果",default).Hits.Length==2,"project-only search");
        var word1=Make("交付 目录/01_月报.docx");
        var word2=Make("交付 目录/04_报告(终稿).docx");
        File.SetLastWriteTimeUtc(word1,DateTime.UtcNow.AddMinutes(-5));
        var folder=Path.GetDirectoryName(word2)!;
        string Cite(string file)=>":codex-file-citation{path=\""+file.Replace('\\','/')+"\" purpose=\"output\"}";
        var delivery="[目录](<"+folder.Replace('\\','/')+">)\n"+Cite(word1)+"\n"+Cite(word2);
        var proof=Path.Combine(tmp,"delivery.jsonl");
        File.WriteAllLines(proof,[header,Message("user",Cite(ignored)),Message("assistant",delivery),
            Row("event_msg",new{type="task_complete",last_agent_message=delivery})]);
        var sample=chat with {Rollout=proof};
        Assert(DirectOpen.Resolve(Cite(word2)).File==word2,"paste a desktop citation");
        foreach(var batch in new[]{ConversationFiles.Read(sample,false,default),ConversationFiles.Read(sample,true,default),
                ConversationFiles.RecentFiles([sample],project,default)}){
            Assert(batch.Hits.Length==3 && batch.Hits[0].FullPath==word2 &&
                batch.Hits.Count(x=>x.Group=="文档" && x.Allowed)==2,"Word citations deduplicated and sorted by modification for tied replies");
            Assert(batch.Hits.Single(x=>x.IsDirectory) is {Allowed:true,Group:"文件夹"} folderHit &&
                folderHit.FullPath==folder && !batch.Missing.Any(),"folder links preserved without auto opening");
        }
        var mismatch=false;
        try {ConversationFiles.Read(chat with{Id="wrong"},false,default);}catch(IOException){mismatch=true;}
        Assert(mismatch,"verify thread id");
        var pick=new ChatPicker(profile,null){Left=-2900,Top=-1400,WindowStartupLocation=WindowStartupLocation.Manual};
        pick.Show();
        for(int i=0;i<100 && pick.Results.Items.Count!=5;i++)await Task.Delay(25);
        Assert(pick.Results.Items.Count==5 && !pick.OpenFile.IsEnabled,"conversation picker does not auto open");
        pick.Results.SelectedIndex=0;
        Assert(pick.OpenFile.IsEnabled && pick.Copy.IsEnabled && pick.Locate.IsEnabled,"choose file actions");
        SaveVisual((FrameworkElement)pick.Content,"conversations");
        pick.Search.Text="结果";
        Assert(pick.Results.Items.Count==2,"filename filter");
        pick.SetSearch(null,"图表",true);
        for(int i=0;i<100 && pick.Results.Items.Count!=1;i++)await Task.Delay(25);
        Assert(pick.Recent.IsChecked==true && pick.Search.Text=="图表" && pick.Results.Items.Count==1 &&
            ((FileHit)pick.Results.Items[0]).FullPath==changed,"home query filters recent deliveries");
        pick.SetSearch(null,"结果",false);
        for(int i=0;i<100 && pick.Results.Items.Count!=2;i++)await Task.Delay(25);
        Assert(pick.ThisChat.IsChecked==true && pick.Results.Items.Count==2 && pick.Results.SelectedItem==null,
            "home query retains same-name choices without opening");
        pick.Close();
        var atRoot=Make("结果.xlsx");
        var extra=ConversationFiles.Read(chat,false,default);
        Assert(extra.Hits.Count(x=>x.Source=="同名候选")==3 &&
            extra.Hits.Any(x=>x.FullPath==atRoot && x.Source=="同名候选"),"root-level name is also a candidate");
        var moved=Path.Combine(project,"第一版",Path.GetFileName(direct));
        File.Move(direct,moved);
        Make("第二版/"+Path.GetFileName(direct));
        var lost=ConversationFiles.Read(chat,false,default).Missing.Single(h=>h.FullPath==direct);
        Assert(lost.Missing && !lost.Allowed,"lost reference cannot launch");
        var recovered=ConversationFiles.Recover(project,lost,default);
        Assert(recovered.Hits.Length==2 && recovered.Hits.All(x=>x.Source=="找回候选") &&
            recovered.Hits.Any(h=>h.FullPath==moved) && !File.Exists(direct),"recover candidates without moving");
        var second=Path.Combine(dir,"rollout-test-002.jsonl");
        var doc=Make("summary.docx");
        File.WriteAllLines(second,new[]{Row("session_meta",new{id="test-002",cwd=project}),
            Message("assistant","[doc]("+doc+") [img]("+changed+")")});
        var another=Path.Combine(dir,"rollout-test-003.jsonl");
        File.WriteAllLines(another,new[]{Row("session_meta",new{id="test-003",cwd=tmp}),Message("assistant","[hidden]("+ignored+")")});
        var catalog=Conversation.Recent(profile,default);
        var recent=ConversationFiles.RecentFiles(catalog,project,default);
        Assert(recent.Hits.Count(x=>x.FullPath==changed)==1 && recent.Hits.Any(x=>x.FullPath==doc && x.ChatId=="test-002")
            && !recent.Hits.Any(x=>x.FullPath==ignored || x.Source=="同名候选"),"recent files grouped by project, no duplicates or guessed names");
        using var cancel=new CancellationTokenSource();
        cancel.Cancel();
        bool stopped=false;
        try{ConversationFiles.Read(chat,true,cancel.Token);}catch(OperationCanceledException){stopped=true;}
        Assert(stopped,"scan cancellation");
        var lang=Path.Combine(tmp,"preferences","language.txt");
        Assert(LanguagePack.Apply(true,true,lang) && File.ReadAllText(lang)=="en","language preference written only in isolated profile");
        Ui.English=false;
        LanguagePack.ReadPreference(lang);
        Assert(Ui.English,"load English preference");
        var english=new ChatPicker(profile,chat.Id){Left=-2900,Top=-1400,WindowStartupLocation=WindowStartupLocation.Manual};
        english.Show();
        async Task AwaitRows(Func<bool> ready) {
            for(int i=0;i<120 && !ready();i++)await Task.Delay(25);
            Assert(ready(),"file view settled");
        }
        await AwaitRows(()=>english.Results.Items.Count==5);
        english.Types.SelectedValue="表格";
        Assert(english.Results.Items.Count==3,"type filter");
        english.Sources.SelectedValue="文件变动";
        Assert(english.Results.Items.Count==0,"combined evidence and type filter");
        english.Types.SelectedIndex=0;
        Assert(english.Results.Items.Count==1,"source filter");
        english.Recent.IsChecked=true;
        await AwaitRows(()=>english.Results.Items.Count==3);
        Assert(english.ChatColumn.Visibility==Visibility.Visible,"recent files include originating chat");
        SaveVisual((FrameworkElement)english.Content,"recent-en");
        english.Lost.IsChecked=true;
        await AwaitRows(()=>english.Results.Items.Count==1);
        english.Results.SelectedIndex=0;
        Assert(english.RecoverFile.IsVisible && !english.OpenFile.IsEnabled,"recovery action only");
        Click(english.RecoverFile);
        await AwaitRows(()=>english.Results.Items.Count==2);
        Assert(english.Results.SelectedItem==null && !english.OpenFile.IsEnabled,"recovered candidates wait for choice");
        SaveVisual((FrameworkElement)english.Content,"recovery-en");
        foreach(var scale in new[]{1d,1.5d,2d}){
            Graphite.FitToArea(english,1920/scale,1040/scale);
            english.UpdateLayout();await Task.Delay(80);
            Console.WriteLine($"File center {scale}x: {english.ActualWidth}x{english.ActualHeight} list={english.Results.ActualHeight} button={english.OpenFile.IsVisible} bottom={english.OpenFile.TranslatePoint(new Point(0,english.OpenFile.ActualHeight),english).Y}");
            Assert(english.ActualHeight<=1040/scale && english.ActualWidth<=1920/scale &&
                english.Results.ActualHeight>=90 && english.OpenFile.IsVisible &&
                english.OpenFile.TranslatePoint(new Point(english.OpenFile.ActualWidth,english.OpenFile.ActualHeight),english).Y<=english.ActualHeight,
                $"file center work area at {scale*100}%");
        }
        LanguagePack.Apply(false,false);
        Assert(english.Results.Columns[0].Header.ToString()=="文件与所在目录" && english.Results.Items.Count==2,"restore Chinese file headers without losing candidates");
        english.Close();
        using(var large=File.Open(rollout,FileMode.Append,FileAccess.Write)){
            var block=System.Text.Encoding.UTF8.GetBytes(new string('x',65535)+"\n");
            for(int i=0;i<300;i++)large.Write(block);
        }
        using var activeScan=new CancellationTokenSource();
        bool interrupted=false;
        try {ConversationFiles.Read(chat,true,activeScan.Token,false,new StopScan(activeScan));}
        catch(OperationCanceledException){interrupted=true;}
        Assert(interrupted,"stop in progress while scanning a large history");
        Assert(ConversationFiles.Read(chat,false,default).Partial,"large history bounded by default");
        Assert(!ConversationFiles.Read(chat,false,default).Hits.Any(x=>x.FullPath==src),
            "ordinary tail scan omits old fixture reference");
        var fork=Path.Combine(dir,"rollout-test-004_"+Guid.NewGuid().ToString("D")+".jsonl");
        var archived=Directory.CreateDirectory(Path.Combine(home,"archived_sessions")).FullName;
        var relativeDoc=Make("relative.docx");
        var archiveDoc=Make("archive.docx");
        var guardianDoc=Make("excluded.docx");
        var failed=Make("failed.docx");
        var patched=Make("patched.docx");
        var noDate=Make("no-date.docx");
        var nested=Directory.CreateDirectory(Path.Combine(project,"交付 目录","2026")).FullName;
        File.WriteAllLines(Path.Combine(archived,"rollout-arch.jsonl"),[
            Row("session_meta",new{id="arch",cwd=project}),Message("assistant",Cite(archiveDoc))]);
        File.WriteAllLines(Path.Combine(dir,"rollout-review.jsonl"),[
            Row("session_meta",new{id="review",cwd=project,thread_source="guardian_review"}),Message("assistant",Cite(guardianDoc))]);
        File.WriteAllLines(fork,[
            Row("session_meta",new{id="test-004",cwd=project}),
            Row("event_msg",new{type="patch_apply_end",success=true,changes=new Dictionary<string,object>{{patched,new{type="add"}}}}),
            Row("event_msg",new{type="patch_apply_end",success=false,changes=new Dictionary<string,object>{{failed,new{type="add"}}}}),
            Row("event_msg",new{type="item_completed",item=new{type="FileChange",status="completed",
                changes=new[]{new{path=word2,kind=new{type="update"}},new{path=failed,kind=new{type="delete"}}}}}),
            JsonSerializer.Serialize(new{type="event_msg",payload=new{type="agent_message",message=Cite(noDate)}}),
            Message("assistant","[folder](交付%20目录/2026/) [doc](relative.docx) [file](../other.txt)"),
            Message("assistant",Cite(word1))]);
        File.SetLastWriteTimeUtc(rollout,DateTime.UtcNow.AddDays(-30));
        var lots=Enumerable.Range(0,307).Select(i=>Make($"many/part-{i:D3}.md")).ToArray();
        var newest=Path.Combine(dir,"rollout-batch.jsonl");
        File.WriteAllLines(newest,new[]{Row("session_meta",new{id="batch",cwd=project})}
            .Concat(lots.Select(path=>Message("assistant",Cite(path)))));
        for(int i=0;i<13;i++){
            var id=$"extra-{i}";
            File.WriteAllLines(Path.Combine(dir,"rollout-"+id+".jsonl"),[Row("session_meta",new{id,cwd=project})]);
        }
        var batchChat=new Conversation("batch",project,"batch",newest,DateTimeOffset.UtcNow);
        var batchHits=ConversationFiles.RecentFiles([batchChat],project,default);
        Assert(batchHits.Hits.Length==307 && FileQuery.Filter(batchHits.Hits,"part-000",null,null,0).Count==1,
            "recent keyword match survives 300 newer results");
        var all=ConversationFiles.History(profile,false,default);
        Assert(all.Sessions>12 && all.Hits.Any(x=>x.FullPath==src && x.ChatId==chat.Id) &&
            all.Hits.Any(x=>x.FullPath==ignored && x.ChatId=="test-003" && x.Project==tmp) &&
            !all.Hits.Any(x=>x.FullPath==ignored && x.Project==project),"cross-project history covers early lines without user or tool leakage");
        Assert(all.Hits.Any(x=>x.FullPath==patched && x.ChatId=="test-004") && !all.Hits.Any(x=>x.FullPath==failed) &&
            all.Hits.Any(x=>x.FullPath==word2 && x.Source=="文件变动"),"fork suffix, patch success, array changes and failed/delete exclusion");
        Assert(all.Hits.Any(x=>x.FullPath==relativeDoc && x.Source=="回复链接"),"explicit project-relative root link");
        Assert(all.Hits.Any(x=>x.FullPath==noDate && x.Time==default),"missing timestamp still searchable");
        Assert(!all.Hits.Any(x=>x.FullPath==archiveDoc || x.FullPath==guardianDoc),"archive off and reviews excluded");
        var expanded=ConversationFiles.History(profile,true,default);
        Assert(expanded.Hits.Any(x=>x.FullPath==archiveDoc) && !expanded.Hits.Any(x=>x.FullPath==guardianDoc),"archive opt-in excludes review chats");
        Assert(all.Hits.Any(x=>x.IsDirectory && x.FullPath==nested && x.Modified!=default),"linked relative folder metadata");
        var candidates=ConversationFiles.Search(project,null,"交付 目录",default);
        Assert(candidates.Hits.Any(x=>x.FullPath==folder && x.IsDirectory && x.Allowed && x.Modified!=default) &&
            candidates.Hits.Any(x=>x.FullPath==word2 && !x.IsDirectory),"project lookup includes directory and descendants");
        Assert(ConversationFiles.Search(project,null,"part-",default).Hits.Length==307,"disk lookup not cut off at 300");
        var pair=all.Hits.Where(x=>x.FullPath==word1 || x.FullPath==word2).ToArray();
        Assert(FileQuery.Filter(pair,"",null,null,3).First().FullPath==word2 &&
            FileQuery.Filter(pair,"",null,null,0).First().FullPath==word1,"independent modified and mention order");
        var history=new ChatPicker(profile,null){Left=-2900,Top=-1400,WindowStartupLocation=WindowStartupLocation.Manual};
        history.SetSearch(null,"part-000",false,true);
        history.Show();
        await AwaitRows(()=>history.Results.Items.Count==1 && history.StopScan.Visibility==Visibility.Collapsed);
        Assert(history.History.IsChecked==true && history.HistoryProjects.Items.Count==3 &&
            history.Results.SelectedItem==null && !history.OpenFile.IsEnabled,"all projects UI scoped without launching");
        history.Search.Text="";history.OrderBy.SelectedIndex=3;history.Types.SelectedValue="文档";
        Assert(history.Results.Items.Count>1 && history.ModifiedColumn.Visibility==Visibility.Visible,"modification sort in history UI");
        SaveVisual((FrameworkElement)history.Content,"history-zh");
        history.HistoryProjects.SelectedIndex=1;
        Assert(history.Results.Items.Cast<FileHit>().Select(x=>x.Project).Distinct().Count()==1,"history scope filter");
        history.HistoryProjects.SelectedIndex=2;
        Assert(history.SearchProject.IsVisible && history.SearchProject.IsEnabled,"selected project permits explicit disk search");
        history.Search.Text="交付 目录";
        Click(history.SearchProject);
        await AwaitRows(()=>history.Results.Items.Count>=3 && history.StopScan.Visibility==Visibility.Collapsed);
        history.Types.SelectedValue="文件夹";
        Assert(history.Results.Items.Count>=2 && history.Results.Items.Cast<FileHit>().All(x=>x.IsDirectory),
            "folder-only disk results from history");
        history.Results.SelectedIndex=0;
        Assert(history.OpenFile.IsEnabled && history.OpenFile.Content.ToString()=="打开文件夹","folder action in history disk search");
        Click(history.GoBack);
        Assert(history.HistoryProjects.IsEnabled && history.Search.Text=="交付 目录" && history.Archives.IsEnabled,
            "return to original scope without rescan");
        history.HistoryProjects.SelectedIndex=0;
        history.Search.Text="archive.docx";
        Assert(history.Results.Items.Count==0,"archive hidden in UI");
        history.Archives.IsChecked=true;history.Archives.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
        await AwaitRows(()=>history.Results.Items.Count==1);
        history.Recent.IsChecked=true;
        await AwaitRows(()=>history.Projects.SelectedItem!=null && history.StopScan.Visibility==Visibility.Collapsed);
        history.History.IsChecked=true;Click(history.StopScan);await Task.Delay(60);
        Assert(history.Results.Items.Count==0 && history.StopScan.Visibility==Visibility.Collapsed,"cancel drops late results");
        history.Close();
        var revisions=new SearchLibrary(profile,Path.Combine(tmp,"versions"));
        var docA=Make("sample_notes_v1.txt");var docB=Make("sample_notes_最终版.txt");
        File.WriteAllText(docA,"中文\n原稿\n第三行");File.WriteAllText(docB,"中文\n更新\n第三行");
        Make("sample_other_v1.txt");
        var updates=Path.Combine(dir,"rollout-review-demo.jsonl");
        File.WriteAllLines(updates,[Row("session_meta",new{id="review-demo",cwd=project}),
            Message("assistant",Cite(docA)),Message("user",Cite(docB)),
            Row("event_msg",new{type="patch_apply_end",success=true,changes=new Dictionary<string,object>{{docA,new{type="update"}}}})]);
        var origins=RevisionWindow.Trace(profile,new(),docA,default);
        Assert(origins.Rows.Length==2 && origins.Rows.Any(x=>x.Source=="文件变动") &&
            origins.Rows.Any(x=>x.Source=="回复链接"),"preserve separate change and citation events");
        Assert(RevisionWindow.Trace(profile,new(),docB,default).Rows.Length==0,"no provenance from user messages or similar names");
        var pairRows=RevisionWindow.Related(docA,[],new(),default);
        Assert(pairRows.Length==2 && pairRows.Any(x=>x.Path==docB),"related Chinese suffix without unrelated siblings");
        var difference=VersionText.Compare(docA,docB,default);
        Assert(difference.Contains("− A2  原稿") && difference.Contains("+ B2  更新") && !difference.Contains("第三行"),"Unicode line diff preserves common suffix");
        var audit=new RevisionWindow(revisions,[docA]){Left=-2800,Top=-1650,ShowActivated=false,WindowStartupLocation=WindowStartupLocation.Manual};
        audit.Show();await AwaitRows(()=>audit.Sources.Items.Count==2);
        SaveVisual((FrameworkElement)audit.Content,"trace-zh");
        audit.Pages.SelectedIndex=1;
        Click(audit.Mark);await AwaitRows(()=>audit.Copies.SelectedItem is Revision {Marked:true});
        File.AppendAllText(docA,"\nlate edit");
        Assert(RevisionWindow.Related(docA,[],revisions.State,default).Any(x=>x.Kind=="定稿后已变更"),"edited final is no longer trusted");
        audit.Copies.SelectedItems.Add(audit.Copies.Items.Cast<Revision>().Single(x=>x.Path==docB));
        SaveVisual((FrameworkElement)audit.Content,"versions-zh");
        Click(audit.Compare);await AwaitRows(()=>audit.Difference.Text.Contains("late edit"));
        SaveVisual((FrameworkElement)audit.Content,"compare-zh");
        audit.Close();
        File.Delete(updates);
        var root=Path.Combine(tmp,"finder-state");
        var library=new SearchLibrary(profile,root);
        var initial=library.Scan(default);
        var again=library.Scan(default);
        Assert(library.Last(0).Length>0 && library.Last(1).Length==0,"immediate search snapshot separated by privacy generation");
        Assert(initial.Hits.Length==again.Hits.Length && library.Reused==initial.Sessions &&
            !Directory.Exists(root),"warm in-memory search, no default storage");
        library.Opened(relativeDoc);
        Assert(!Directory.Exists(root) && !library.State.Remember,"recent history opt-in only");
        Assert(library.Change(s=>s with{Persist=true,Remember=true}),"enable encrypted local index");
        var firstDisk=library.Scan(default);
        var persisted=new SearchLibrary(profile,root);
        Assert(persisted.Scan(default).Hits.Length==firstDisk.Hits.Length && persisted.Reused==initial.Sessions,
            "encrypted index can be reused after restart");
        string indexed=Directory.GetFiles(root,"index.bin",SearchOption.AllDirectories).Single();
        Assert(!System.Text.Encoding.UTF8.GetString(File.ReadAllBytes(indexed)).Contains("relative.docx"),"no plaintext in index");
        var extraFile=Make("added.docx");
        File.AppendAllLines(fork,[Message("assistant",Cite(extraFile))]);
        var added=persisted.Scan(default);
        Assert(added.Hits.Any(x=>x.FullPath==extraFile) && persisted.Reused==added.Sessions-1,"append reparses just one log");
        File.WriteAllLines(fork,[Row("session_meta",new{id="test-004",cwd=project}),Message("assistant",Cite(relativeDoc))]);
        Assert(!persisted.Scan(default).Hits.Any(x=>x.FullPath==extraFile),"truncation drops old paths");
        File.Delete(relativeDoc);
        Assert(!persisted.Scan(default).Hits.Any(x=>x.FullPath==relativeDoc),"cache rechecks missing files");
        Make("relative.docx");
        Assert(persisted.Scan(default).Hits.Any(x=>x.FullPath==relativeDoc),"restored file returns");
        File.Move(fork,Path.Combine(archived,Path.GetFileName(fork)));
        Assert(!persisted.Scan(default).Hits.Any(x=>x.FullPath==relativeDoc),"moved archive is removed from index");
        File.Delete(newest);
        Assert(!persisted.Scan(default).Hits.Any(x=>x.FullPath==lots[0]),"deleted session removed from index");
        File.WriteAllText(indexed,"bad");
        var repaired=new SearchLibrary(profile,root);
        Assert(repaired.Scan(default).Sessions>0 && repaired.Reused==0,"invalid encrypted cache rebuilt from local logs");
        Assert(repaired.Star(doc) && library.State.Stars.Contains(doc),"favorites survive instance changes");
        foreach(var item in lots.Take(55))library.Opened(item);
        library.Opened(lots[12]);
        Assert(library.State.Recents is {Length:50} list && list[0]==lots[12] && list.Distinct().Count()==50,"recent list ordered bounded deduplicated");
        Assert(library.Change(s=>s with{Excluded=[project]}) && !File.Exists(indexed) &&
            library.State.Stars.Length==0 && library.State.Recents.Length==0 &&
            !repaired.Scan(default).Hits.Any(x=>x.FullPath.StartsWith(project+Path.DirectorySeparatorChar)),"exclude folder invalidates cache and saved paths");
        Assert(library.Change(s=>s with{Excluded=[],Persist=false,Remember=false},true),"reset privacy settings");
        var finder=new Finder(library){Left=-2700,Top=-1500,ShowActivated=false,WindowStartupLocation=WindowStartupLocation.Manual};
        finder.Show();
        await AwaitRows(()=>finder.List.Items.Count>0);
        finder.Query.Text="summary.docx";
        Assert(finder.List.Items.Count==1 && finder.Open.IsEnabled,"quick filter selects match");
        finder.Query.Clear();finder.List.SelectedItems.Add(finder.List.Items[1]);
        Assert(finder.List.SelectedItems.Count==2 && finder.CopyFiles.IsEnabled && !finder.Open.IsEnabled && !finder.Preview.IsEnabled,"multi-select only permits transfer");
        finder.Query.Text="summary.docx";
        Click(finder.Star);Click(finder.Stars);
        Assert(finder.List.Items.Count==1 && library.State.Stars.Contains(doc),"quick search favorite");
        Click(finder.Star);
        Assert(finder.List.Items.Count==0 && library.State.Stars.Length==0,"remove saved favorite");
        finder.Query.Clear();Click(finder.All);
        finder.UpdateLayout();await Task.Delay(240);
        SaveVisual((FrameworkElement)finder.Content,"quick-search");
        using(var key=new SearchKey(finder,()=>{},0)){
            var duplicate=new Window{Left=-2300,Top=-1300,ShowActivated=false,WindowStartupLocation=WindowStartupLocation.Manual};
            duplicate.Show();
            using var otherKey=new SearchKey(duplicate,()=>{},0);
            int free=Enumerable.Range(1,3).FirstOrDefault(i=>key.Set(i));
            if(free!=0){
                Assert(!otherKey.Set(free) && otherKey.Conflict,"shortcut collision leaves registered owner intact");
                Assert(key.Set(0) && otherKey.Set(free) && otherKey.Set(0),"shortcut release and rebind");
            }
            duplicate.Close();
        }
        LanguagePack.Apply(true,false);
        var options=new Finder(library){Left=-2800,Top=-1600,ShowActivated=false,WindowStartupLocation=WindowStartupLocation.Manual};
        options.Show();await AwaitRows(()=>options.List.Items.Count>0);
        options.Options.Visibility=Visibility.Visible;options.UpdateLayout();await Task.Delay(80);
        SaveVisual((FrameworkElement)options.Content,"quick-settings-en");
        options.Close();
        finder.Close();
        LanguagePack.Apply(false,false);
    }
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    static extern bool PrintWindow(IntPtr handle,IntPtr dc,uint flags);
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    static extern bool EnumChildWindows(IntPtr h,ChildCallback cb,IntPtr data);
    delegate bool ChildCallback(IntPtr h,IntPtr data);
    static async Task RenderTest(string folder){
        foreach(var ext in new[]{"docx","xlsx","pptx","pdf"}){
            string path=Path.Combine(folder,"sample."+ext);
            using var view=new DocumentView();
            var surface=new System.Windows.Forms.Integration.WindowsFormsHost{Child=view.Surface};
            var shell=new Window{Content=surface,Width=860,Height=620,Left=-2500,Top=-1400,ShowActivated=false,
                WindowStartupLocation=WindowStartupLocation.Manual};
            try{
                shell.Show();shell.UpdateLayout();
                await view.Start(path,DocumentView.Validate(path)).WaitAsync(TimeSpan.FromSeconds(50));
                await Task.Delay(ext=="pptx"?7000:3000);
                Console.WriteLine($"{ext} child={view.Child!=IntPtr.Zero}");
                if(view.Child!=IntPtr.Zero){
                    var children=new List<IntPtr>{view.Child};
                    if(ext=="pptx")EnumChildWindows(view.Surface.Handle,(h,d)=>{if(!children.Contains(h))children.Add(h);return true;},IntPtr.Zero);
                    foreach(var h in children.Take(12)){
                    using var bitmap=new System.Drawing.Bitmap(view.Surface.Width,view.Surface.Height);
                    using(var g=System.Drawing.Graphics.FromImage(bitmap)){
                        var dc=g.GetHdc();
                        try{PrintWindow(h,dc,2);}finally{g.ReleaseHdc(dc);}
                    }
                    bitmap.Save(Path.Combine(folder,ext+(h==view.Child?"":children.IndexOf(h).ToString())+".png"),System.Drawing.Imaging.ImageFormat.Png);
                    }
                }
            }catch(Exception ex){Console.WriteLine($"{ext} {ex.GetType().Name} {ex.HResult:X8} {ex.StackTrace?.Split('\n').FirstOrDefault()}");}
            finally{view.Dispose();shell.Close();}
        }
    }
    static async Task BoardTests(string tmp){
        var root=Directory.CreateDirectory(Path.Combine(tmp,"workbench")).FullName;
        var home=Directory.CreateDirectory(Path.Combine(root,"sessions")).FullName;
        var profile=Profile.Open(root);
        var library=new SearchLibrary(profile,Path.Combine(tmp,"board-privacy"));
        var now=DateTimeOffset.Now;
        var a=Directory.CreateDirectory(Path.Combine(root,"Atlas")).FullName;
        var b=Directory.CreateDirectory(Path.Combine(root,"Studio")).FullName;
        string Make(string dir,string name){
            var path=Path.Combine(dir,name);File.WriteAllText(path,"sample "+name);return path;
        }
        var first=Make(a,"report.txt");var second=Make(b,"report.txt");var secret=Make(a,"secret.txt");
        string Event(object payload,int seconds)=>JsonSerializer.Serialize(new{timestamp=now.AddSeconds(seconds),type="event_msg",payload});
        string Header(string id,string cwd)=>JsonSerializer.Serialize(new{type="session_meta",payload=new{id,cwd}});
        string usage=JsonSerializer.Serialize(new{timestamp=now.AddSeconds(-6),type="token_usage_record",payload=new{turn_id="job-002",response_id="sample",usage=new{input_tokens=24,output_tokens=12}}});
        File.WriteAllLines(Path.Combine(home,"rollout-board-a.jsonl"),[Header("board-a",a),
            Event(new{type="task_started",turn_id="job-001"},-80),
            Event(new{type="task_complete",turn_id="job-001",last_agent_message="[doc]("+first+")"},-60),
            Event(new{type="task_started",turn_id="job-002"},-22),usage,usage,
            Event(new{type="task_complete",turn_id="job-002",last_agent_message="[output]("+second+") [hidden]("+secret+")"},-1)]);
        File.WriteAllLines(Path.Combine(home,"rollout-board-b.jsonl"),[Header("board-b",b),
            Event(new{type="task_started",turn_id="other-1"},-120),Event(new{type="turn_aborted",turn_id="other-1"},-115),
            Event(new{type="task_started",turn_id="other-2"},-25)]);
        var reader=new TaskReader();
        var jobs=reader.Scan(profile,new(),default);
        Assert(jobs.Length==4 && jobs.Count(x=>x.State=="已完成")==2 && jobs.Any(x=>x.State=="已中止") &&
            jobs.Single(x=>x.Turn=="job-002").Total==36,"state per project and turn with deduplicated token counts");
        var gate=new CompletionGate(now.AddSeconds(-5));
        Assert(gate.Observe(jobs)==1 && gate.Observe(jobs)==0,"ignore historical, duplicate and aborted turns");
        Assert(reader.Scan(profile,new(){Excluded=[a]},default).Length==2,"exclude project from board");
        var picks=ConversationFiles.Read(jobs.First().Chat,true,default,true,onlyTurn:"job-002");
        Assert(!picks.Hits.Any(x=>x.FullPath==first) && picks.Hits.Any(x=>x.FullPath==second),"pack candidates isolated by turn");
        Assert(Deliverable.Inspect(secret,"",new())==null && Deliverable.Inspect(a,"",new())==null &&
            Deliverable.Inspect(first,"",new(){Excluded=[a]})==null,"exclude sensitive paths and folders");
        var chosen=new[]{Deliverable.Inspect(first,"",new())!,Deliverable.Inspect(second,"",new())!};
        var output=Path.Combine(root,"delivery.zip");
        Deliverable.Pack(chosen,output,new(),default);
        using(var archive=System.IO.Compression.ZipFile.OpenRead(output)){
            Assert(archive.Entries.Select(e=>e.FullName).SequenceEqual(new[]{"report.txt","report (2).txt"}) &&
                archive.Entries.All(e=>e.Length>0),"flat zip without absolute paths, preserve duplicate filenames");
        }
        bool blocked=false;
        try{Deliverable.Pack(chosen,output,new(),default);}catch(IOException){blocked=true;}
        Assert(blocked,"no overwrite of existing zip");
        File.AppendAllText(first,"changed");
        var changed=Path.Combine(root,"changed.zip");
        blocked=false;try{Deliverable.Pack(chosen,changed,new(),default);}catch(IOException){blocked=true;}
        Assert(blocked&&!File.Exists(changed)&&!Directory.EnumerateFiles(root,"*.tmp").Any(),"changed files rejected without partial output");
        var policy=new ResetPlanner();
        var limits=new Limits(now.AddMinutes(-1),new(300,40,now.AddMinutes(42)),new(10080,34,now.AddHours(20)),false);
        Assert(policy.Due(limits,now).Count()==2 && !policy.Due(limits,now).Any() &&
            policy.Due(limits,now.AddHours(15)).Count()==1 && policy.Due(limits,now.AddHours(19)).Count()==1 &&
            !policy.Due(limits,now.AddHours(21)).Any(),"24/6/1h threshold dedup and expired skip");
        Assert(ResetPlanner.Delay(0,limits,now)==null && ResetPlanner.Delay(4,null,now)==null &&
            ResetPlanner.Delay(4,limits,now)==TimeSpan.FromMinutes(10) &&
            ResetPlanner.Delay(4,limits,now.AddMinutes(35))==TimeSpan.FromMinutes(2) &&
            ResetPlanner.Delay(2,null,now)==TimeSpan.FromMinutes(30),"opt-in timing without network");
        var board=new TaskBoard(library){Left=-2500,Top=-1800,ShowActivated=false,WindowStartupLocation=WindowStartupLocation.Manual};
        board.Show();
        for(int i=0;i<100 && board.Jobs.Items.Count==0;i++)await Task.Delay(35);
        Assert(board.Jobs.Items.Count==4 && !board.Export.IsEnabled,"isolated board renders without starting Codex");
        board.Jobs.SelectedIndex=0;Click(board.Read);
        for(int i=0;i<100 && board.Files.Items.Count==0;i++)await Task.Delay(35);
        Assert(board.Files.Items.Count==1 && !board.Export.IsEnabled,"review required before export");
        SaveVisual((FrameworkElement)board.Content,"board-zh");
        var selectedItem=(Deliverable)board.Files.Items[0];
        var check=new CheckBox{DataContext=selectedItem,IsChecked=true};
        board.CheckedFile(check,new RoutedEventArgs());
        Assert(selectedItem.Checked && board.Export.IsEnabled,"explicit check enables export");
        board.Jobs.SelectedIndex=1;
        Assert(board.Files.Items.Count==0 && !board.Export.IsEnabled,"switch clears prior selection");
        board.Close();
    }
    static async Task InsightsTests(string tmp){
        var now=DateTimeOffset.Now;
        var today=DateTime.Today;
        var hours=SamplingHours.Parse("22:00","02:00","5")!;
        Assert(hours.Next(new(today.AddHours(16)),null).Hour==22 &&
            hours.Next(new(today.AddHours(23)),null).Hour==23 && hours.Next(new(today.AddHours(1)),null).Hour==1 &&
            hours.Next(new(today.AddHours(2)),null).Hour==22 &&
            hours.Next(new(today.AddHours(1).AddMinutes(58)),new(today.AddHours(1).AddMinutes(57))).Hour==22,
            "evening, overnight and exclusive end");
        Assert(SamplingHours.Parse("15:05","15:05","5")==null && SamplingHours.Parse("01:22","15:44","1")==null &&
            SamplingHours.Parse("08:15","13:20","10")?.Minutes==10,"validate custom polling range");
        var home=Path.Combine(tmp,"local-journal");Directory.CreateDirectory(home);
        var profile=Profile.Open(home);
        var journal=new QuotaJournal(profile,home);
        var blocked=Path.Combine(tmp,"blocked.docx");
        using(var doc=System.IO.Compression.ZipFile.Open(blocked,System.IO.Compression.ZipArchiveMode.Create)){
            using(var main=new StreamWriter(doc.CreateEntry("word/document.xml").Open()))main.Write("<doc/>");
            using(var types=new StreamWriter(doc.CreateEntry("[Content_Types].xml").Open()))types.Write("<Types/>");
            using var links=new StreamWriter(doc.CreateEntry("word/_rels/document.xml.rels").Open());
            links.Write("<Relationships><Relationship TargetMode='External' Type='urn:test/hyperlink' Target='https://example.org/'/></Relationships>");
        }
        bool refused=false;
        try{using var hold=DocumentView.Validate(blocked);OfficePdf.Check(blocked,hold);}catch(InvalidDataException){refused=true;}
        Assert(refused && !OfficePdf.Supports("untrusted.xlsm"),"block external links and macro documents before conversion");
        void LinkCase(string kind,string target,bool accepted){
            var test=Path.Combine(tmp,"sample-"+Guid.NewGuid().ToString("N")+".docx");
            using(var zip=System.IO.Compression.ZipFile.Open(test,System.IO.Compression.ZipArchiveMode.Create)){
                void Write(string part,string content){
                    using var stream=new StreamWriter(zip.CreateEntry(part).Open());stream.Write(content);
                }
                Write("[Content_Types].xml","<Types/>");
                Write("word/document.xml","<w:document xmlns:w='http://schemas.openxmlformats.org/wordprocessingml/2006/main' xmlns:r='http://schemas.openxmlformats.org/officeDocument/2006/relationships'><w:p><w:hyperlink r:id='rId5'><w:r><w:rPr><w:b/></w:rPr><w:t>示例</w:t></w:r></w:hyperlink></w:p></w:document>");
                Write("word/_rels/document.xml.rels","<Relationships xmlns='http://schemas.openxmlformats.org/package/2006/relationships'><Relationship Id='rId5' TargetMode='External' Type='http://schemas.openxmlformats.org/officeDocument/2006/relationships/"+kind+"' Target='"+target+"'/></Relationships>");
            }
            var original=File.ReadAllBytes(test);
            string? isolated=null;
            try{
                using var job=new OfficePdf(tmp);
                using var file=DocumentView.Validate(test);
                isolated=job.Prepare(test,file);
                Assert(accepted && job.Sanitized && isolated!=test,"stage web link only");
                using var held=DocumentView.Validate(isolated);
                OfficePdf.Check(isolated,held);
                using var zip=new System.IO.Compression.ZipArchive(held,System.IO.Compression.ZipArchiveMode.Read,true);
                using var stream=zip.GetEntry("word/document.xml")!.Open();
                var xml=System.Xml.Linq.XDocument.Load(stream);
                Assert(xml.Root!.Value=="示例" && xml.Descendants().Any(x=>x.Name.LocalName=="b") &&
                    !xml.Descendants().Any(x=>x.Name.LocalName=="hyperlink"),"retain link text and run formatting");
            }catch(InvalidDataException) when(!accepted){}
            Assert(!File.Exists(isolated) && original.SequenceEqual(File.ReadAllBytes(test)),"temporary cleanup, input unchanged: "+kind);
        }
        LinkCase("hyperlink","https://example.org/article",true);
        LinkCase("hyperlink","http://example.org/article",true);
        LinkCase("hyperlink","file:///C:/test.txt",false);
        LinkCase("hyperlink","javascript:demo",false);
        LinkCase("image","https://example.org/image.png",false);
        LinkCase("attachedTemplate","https://example.org/file.dotx",false);
        var a=new Limits(now.AddMinutes(-14),new(300,90,now.AddHours(2)),new(10080,72,now.AddDays(3)),true);
        var b=new Limits(now.AddMinutes(-4),new(300,91,now.AddHours(2)),new(10080,4,now.AddDays(6)),true);
        var changes=BalanceChange.Detect([b,a,b]);
        Assert(changes.Length==1 && changes[0].Left=="28%" && changes[0].NewLeft=="96%" &&
            changes[0].Label=="计划前回升","early increase brackets actual samples");
        Assert(BalanceChange.Detect([a,b with{Live=false}]).Length==0,"never combine query and log streams");
        journal.Append(a with{Live=false});
        Assert(journal.Size==0,"local snapshots not duplicated to disk");
        journal.Append(a);journal.Append(b);journal.Append(b);
        Assert(journal.Read().Length==2 && BalanceChange.Detect(journal.Read()).Single().Left=="28%","encrypted history reload and duplicate check");
        journal.Append(a with{At=now.AddDays(-32)});
        journal.Prune(now,30);
        Assert(journal.Read().Length==2,"expired buckets pruned");
        journal.Prune(now,0);
        Assert(journal.Size==0,"manual cleanup limited to helper snapshots");
        var owner=new Identity("demo","one","Example","主任务","桌面","one");
        var book=new UsageBook();
        for(int i=0;i<30;i++){
            if(i==7 || i==13)continue;
            var e=new Evidence(owner,"example",now.AddDays(-i),Signal.Usage,"token_usage_record","example-A",Response:"example"+i);
            int n=25000+(i*34799)%86000;
            book.Add(e,new(n,n/3,1250,220,n+n/3));
        }
        book.Quota(a);book.Quota(b);
        var win=new WatchDesktop.UsageWindow(profile){Left=-2450,Top=-1500,ShowActivated=false,WindowStartupLocation=WindowStartupLocation.Manual};
        win.Show();win.UpdateData(book.Snapshot(),null);
        win.Range.SelectedIndex=4;win.Tabs.SelectedIndex=3;await Task.Delay(130);
        Assert(win.Daily.Items.Count==30 && win.Bars.Items.Count==30 && win.Scan.Content.ToString()!.Contains("30"),"30 days including missing bins and matching scan");
        SaveVisual((FrameworkElement)win.Content,"usage-trend");
        win.Range.SelectedIndex=5;
        Assert(win.Daily.Items.Count==90,"90-day trend");
        win.Tabs.SelectedIndex=4;await Task.Delay(130);
        Assert(win.ChangesTable.Items.Count==1 && !win.Interval.IsEnabled,"early increase UI offline");
        SaveVisual((FrameworkElement)win.Content,"balance-change");
        win.Exhausted.IsChecked=true;win.Exhausted.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
        Assert(win.ChangesTable.Items.Count==0,"exhausted filter hides partial use");
        win.Tabs.SelectedIndex=2;win.Interval.SelectedIndex=5;
        await Task.Delay(100);
        SaveVisual((FrameworkElement)win.Content,"schedule-zh");
        win.Close();
    }
    static async Task OfficeRouting(string tmp,string? fixtures=null){
        var root=Directory.CreateDirectory(Path.Combine(tmp,"route")).FullName;
        var dir=Directory.CreateDirectory(Path.Combine(root,"sessions")).FullName;
        string path=Path.Combine(root,"report.docx");
        if(fixtures!=null)File.Copy(Path.Combine(fixtures,"sample.docx"),path);
        else File.WriteAllText(path,"deliberately invalid");
        File.WriteAllLines(Path.Combine(dir,"rollout-demo.jsonl"),[
            JsonSerializer.Serialize(new{type="session_meta",payload=new{id="demo",cwd=root}}),
            JsonSerializer.Serialize(new{type="event_msg",timestamp=DateTimeOffset.Now,payload=new{type="agent_message",message="[report]("+path+")"}})]);
        var source=Profile.Open(root);
        int shell=0;
        var picker=new ChatPicker(source,null){OpenInShell=_=>shell++};
        var finder=new Finder(new SearchLibrary(source,null)){OpenInShell=_=>shell++};
        foreach(var host in new Window[]{picker,finder}){
            bool first=host==picker;
            host.Left=-2600;host.Top=-1700;host.ShowActivated=false;host.WindowStartupLocation=WindowStartupLocation.Manual;
            host.Show();
            var grid=first?picker.Results:finder.List;
            for(int i=0;i<120 && grid.Items.Count==0;i++)await Task.Delay(30);
            Assert(grid.Items.Count==1,"isolated local document found");
            grid.SelectedIndex=0;
            var mode=first?picker.OfficeMode:finder.OfficeMode;
            var button=first?picker.OpenFile:finder.Open;
            mode.IsChecked=true;
            var pdfButton=first?picker.ViewFile:finder.Preview;
            Assert(pdfButton.IsEnabled && pdfButton.Content.ToString()==Ui.T("PDF 预览") && shell==0,"only Preview becomes PDF preview");
            Click(button);
            Assert(shell==1,"checked Open still dispatches to default app");
            shell=0;
            bool seen=false,ok=false;
            var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(100)};
            int ticks=0;
            timer.Tick+=(_,_)=>{
                ticks++;
                var preview=Application.Current.Windows.OfType<PreviewWindow>().FirstOrDefault(x=>x.Owner==host);
                if(preview==null)return;
                seen=true;
                ok=fixtures==null?preview.Summary.Text.Contains("PDF 转换失败"):
                    preview.Native.IsVisible && preview.Summary.Text.Contains("Office 导出的 PDF");
                if(ok || ticks>850 || preview.Summary.Text.Contains("PDF 转换失败"))preview.Close();
            };
            timer.Start();
            Click(pdfButton);
            timer.Stop();
            Assert(seen && ok && shell==0,"checked Preview stays in helper with zero shell launches");
            mode.IsChecked=false;Click(button);
            Assert(shell==1,"unchecked Open still dispatches to injected shell");
            shell=0;host.Close();
            if(fixtures!=null)break;
        }
        foreach(var ext in new[]{"xlsx","pptx","pdf","doc","xls","ppt","docm"})
            Assert((OfficePdf.PreviewKey(new FileHit("C:/sample."+ext,"",default,true),true)=="PDF 预览")== (ext is "xlsx" or "pptx"),"preview label "+ext);
    }
    static void Core()
    {
        static Result Parse(string data)=>Probe.ParseAccount(JsonSerializer.Deserialize<JsonElement>(data));
        Assert(Parse("""{"result":{"account":{"type":"chatgpt"}}}""")==Result.Ready,"ready");
        Assert(Parse("""{"result":{"account":null}}""")==Result.SignedOut,"signed out");
        Assert(Parse("""{"error":{"message":"workspace routing discovery timed out"}}""")==Result.Timeout,"timeout");
        Assert(Parse("""{"result":{}}""")==Result.Failed,"no false success");
        Assert(Parse("""{"result":{"account":{}}}""")==Result.Failed,"empty account cannot mark ready");
        Assert(Parse("""{"result":{"account":null,"account":{"type":"chatgpt"}}}""")==Result.Failed,"conflicting account fields rejected");
        Assert(Parse("[]")==Result.Failed,"non-object account rejected");
        string hello="{\"id\":1,\"result\":{}}\n";
        string ready="{\"id\":2,\"result\":{\"account\":{\"type\":\"chatgpt\"}}}\n";
        Result ReadFixture(string rows,Action<Limits>? quota=null){
            using var stream=new MemoryStream(System.Text.Encoding.UTF8.GetBytes(rows));
            using var output=new StringWriter();
            var status=Probe.Read(stream,output,default,quota);
            Assert(!output.ToString().Contains("do-not-copy"),"no notification echo");
            return status;
        }
        Assert(ReadFixture(hello+"{\"method\":\"account/read\",\"note\":\"do-not-copy\"}\n"+ready)==Result.Ready,"framed account probe ignores unrelated notifications");
        Assert(ReadFixture(hello+new string('x',2097153)+"\n"+ready)==Result.Failed,"oversize probe stream is bounded");
        Assert(ReadFixture(hello+"{\"id\":2,\"error\":{\"message\":\"timed out\"}}\n")==Result.Timeout,"framed timeout");
        Assert(ReadFixture(hello+ready.TrimEnd())==Result.Failed,"incomplete response cannot mark ready");
        Limits? actual=null;
        var response="{\"id\":2,\"result\":{\"rateLimits\":{\"primary\":{\"windowDurationMins\":10080,\"usedPercent\":60}}}}\n";
        Assert(ReadFixture(hello+response,q=>actual=q)==Result.Ready && actual is {Week.Used:60,Five:null},"framed quota success with only one window");
        Assert(Probe.Check(new Install{Root="unknown",Cli="unknown"},default)==Result.InitFailed,"unverified probe path rejected before launch");
        var waits=new List<int>();int calls=0;
        var result=Probe.Retry(i=>{calls++;return Result.Timeout;},waits.Add,CancellationToken.None);
        Assert(result==Result.Timeout && calls==3 && waits.SequenceEqual(new[]{5,10}),"bounded retry");
        using var cancel=new CancellationTokenSource();
        calls=0;
        result=Probe.Retry(i=>{calls++;return Result.Failed;},_=>cancel.Cancel(),cancel.Token);
        Assert(result==Result.Canceled && calls==1,"cancel");
        Assert(StartupLog.Classify("method=account/read origin=main errorCode=null")==DesktopStatus.Ready,"startup account");
        Assert(StartupLog.Classify("workspace routing discovery timed out id=account/read:abc")==DesktopStatus.TimedOut,"startup timeout");
        Assert(StartupLog.Classify("account/read response_orphaned errorCode=null")==DesktopStatus.Waiting,"ignore orphan");
        Assert(!StockInstall.Compatible("0.0.0.0",new string('0',64)),"unknown version disabled");
        Assert(!StockInstall.Compatible("26.1212.5555.0",new string('0',64)),"wrong hash disabled");
        Assert(StockInstall.Compatible("26.1212.4238.0","99ABE8E68B162C0FEA1B4EBD536BD71D15BFB573F5FD884BC1782C8B2CBC1A44"),"previous verified release");
        Assert(!StockInstall.Compatible("26.1212.5555.0","99ABE8E68B162C0FEA1B4EBD536BD71D15BFB573F5FD884BC1782C8B2CBC1A44"),"no cross-version reuse");
        StockChecks.Unit(Assert);
        UpgradeChecks.Unit(Assert);
    }
    [STAThread] public static int Main(string[] args)
    {
        Console.OutputEncoding=new System.Text.UTF8Encoding(false);
        if(args is ["--soak",var time] && int.TryParse(time,out int seconds))return Soak.Run(seconds);
        if(args is ["--benchmark"])return Performance.Run();
        if(args is ["--pdf-fixture",var folder,string suffix] && suffix is "docx" or "xlsx" or "pptx"){
            try{
                using var pdf=new OfficePdf(Path.Combine(folder,"isolated"));
                var sample=Path.Combine(folder,"sample."+suffix);
                pdf.Export(sample);
                Console.WriteLine($"export {suffix} bytes={new FileInfo(pdf.Output).Length}");
                File.Copy(pdf.Output,Path.Combine(folder,"converted-"+suffix+".pdf"),true);
                return 0;
            }catch(Exception e){Console.WriteLine($"{e.GetType().Name} {e.HResult:X8} {e.StackTrace?.Split('\n').LastOrDefault(x=>x.Contains(nameof(OfficePdf)))}");return 1;}
        }
        if(args is ["--local-reader-bench"]){
            using var engine=Engine.ForUsage(Profile.Open(),false);
            var t=System.Diagnostics.Stopwatch.StartNew();
            var initial=engine.ScanUsage();
            Console.WriteLine($"firstMs={t.ElapsedMilliseconds} initialRows={initial.Items.Length}");
            var cpu=System.Diagnostics.Process.GetCurrentProcess().TotalProcessorTime;
            t.Restart();
            for(int i=0;i<15;i++){Thread.Sleep(1000);engine.ScanUsage();}
            Console.WriteLine($"seconds={t.Elapsed.TotalSeconds:F1} cpuMs={(System.Diagnostics.Process.GetCurrentProcess().TotalProcessorTime-cpu).TotalMilliseconds} processors={Environment.ProcessorCount} workingSetMiB={System.Diagnostics.Process.GetCurrentProcess().WorkingSet64/1048576}");
            return 0;
        }
        if(args is ["--quota-preflight"]){
            var timer=System.Diagnostics.Stopwatch.StartNew();
            var pkg=Install.Find();
            Console.WriteLine($"localPackage={pkg!=null} quotaReady={pkg!=null && new StockInstall(pkg.Root).VerifyQuota()} elapsedMs={timer.ElapsedMilliseconds}");
            return 0;
        }
        if(args is ["--sample-bench"]){
            var home=Directory.CreateTempSubdirectory("cff-samples-").FullName;
            var journal=new QuotaJournal(Profile.Open(home),home);
            var start=new DateTimeOffset(DateTime.UtcNow.Date,TimeSpan.Zero);
            var timer=System.Diagnostics.Stopwatch.StartNew();
            var cpu=System.Diagnostics.Process.GetCurrentProcess().TotalProcessorTime;
            for(int i=0;i<720;i++){
                var at=start.AddMinutes(2*i);
                journal.Append(new(at,new(300,i%100,at.AddHours(1)),new(10080,i%100,at.AddDays(3)),true));
                if(i==95 || i==143 || i==287 || i==719)Console.WriteLine($"n={i+1} bytes={journal.Size}");
            }
            Console.WriteLine($"elapsedMs={timer.ElapsedMilliseconds} cpuMs={(System.Diagnostics.Process.GetCurrentProcess().TotalProcessorTime-cpu).TotalMilliseconds} count={journal.Read().Length}");
            journal.Prune(start,0);return journal.Size==0?0:1;
        }
        if(args is ["--trend-summary"]){
            var timer=System.Diagnostics.Stopwatch.StartNew();
            var history=History.Read(Profile.Open(),DateTimeOffset.Now.AddDays(-90),default);
            var dates=history.Rows.Select(x=>x.Original.At.LocalDateTime.Date).Distinct().Count();
            Console.WriteLine($"days={dates} rows={history.Rows.Length} files={history.Files} skipped={history.Skipped} unreadable={history.Unreadable} capped={history.Capped} points={history.Samples.Length} increases={BalanceChange.Detect(history.Samples).Length} elapsedMs={timer.ElapsedMilliseconds}");
            return 0;
        }
        if(args is ["--board-summary"]){
            var reader=new TaskReader();var lib=SearchLibrary.Current;
            var timer=System.Diagnostics.Stopwatch.StartNew();
            var rows=reader.Scan(lib.Profile,lib.State,default);
            long first=timer.ElapsedMilliseconds;timer.Restart();reader.Scan(lib.Profile,lib.State,default);
            Console.WriteLine($"projects={rows.Select(x=>x.Chat.Project).Distinct().Count()} turns={rows.Length} complete={rows.Count(x=>x.State=="已完成")} withTokens={rows.Count(x=>x.Total!=null)} skipped={reader.Skipped} firstMs={first} nextMs={timer.ElapsedMilliseconds}");
            return 0;
        }
        if(args is ["--reset-summary"]){
            var backfill=History.Read(Profile.Open(),DateTimeOffset.Now.AddDays(-7),default);
            Console.WriteLine($"files={backfill.Files} expired5={backfill.Resets.Count(r=>r.Minutes==300 && r.Reset<=DateTimeOffset.Now)} expiredWeek={backfill.Resets.Count(r=>r.Minutes==10080 && r.Reset<=DateTimeOffset.Now)} current={backfill.Resets.Count(r=>r.Reset>DateTimeOffset.Now)}");return 0;
        }
        if(args is ["--slide-check",var ppt]){
            var slides=VersionText.Slides(ppt);
            Console.WriteLine($"slides={slides.Length} CJK={slides[0].Contains("中文")} second={slides[1].Contains("第二页")} table={slides[0].Contains("23.5")}");return 0;
        }
        if(args is ["--index-summary"]){
            var index=new SearchLibrary(Profile.Open(),null);
            for(int i=0;i<2;i++){
                var timer=System.Diagnostics.Stopwatch.StartNew();
                var result=index.Scan(default);
                Console.WriteLine($"logs={result.Sessions} hits={result.Hits.Length} reused={index.Reused} skipped={result.Skipped} elapsedMs={timer.ElapsedMilliseconds}");
            }
            return 0;
        }
        if(args is ["--history-summary"]){
            // Explicit local smoke check. No titles, paths, text or identifiers leave memory.
            var timer=System.Diagnostics.Stopwatch.StartNew();
            var files=ConversationFiles.History(Profile.Open(),false,default);
            Console.WriteLine($"logs={files.Sessions} projects={files.Hits.Select(f=>f.Project).Distinct(StringComparer.OrdinalIgnoreCase).Count()} hits={files.Hits.Length} folders={files.Hits.Count(f=>f.IsDirectory)} docx={files.Hits.Count(f=>f.Filename.EndsWith(".docx",StringComparison.OrdinalIgnoreCase))} skipped={files.Skipped} elapsedMs={timer.ElapsedMilliseconds} peakMiB={System.Diagnostics.Process.GetCurrentProcess().PeakWorkingSet64/1048576}");
            return files.Sessions>0?0:1;
        }
        if(args is ["--local-summary"])return PhaseThree.Summary();
        if(args is ["--installed",var path])return Installed.Run(path);
        if(args.FirstOrDefault()=="--upgrade-test") {
            try {return UpgradeChecks.Run(args.ElementAtOrDefault(1));}
            catch(Exception e){Console.WriteLine("Update fixture unavailable or invalid: "+e.GetType().Name);return 1;}
        }
        if(args.FirstOrDefault()=="--stock-ui")return StockChecks.Ui(args);
        Core();
        var tmp=Directory.CreateTempSubdirectory("watch-merge-");
        var app=new WatchDesktop.App();
        app.InitializeComponent();
        var ops=new Fake();
        var sessions=Directory.CreateDirectory(Path.Combine(tmp.FullName,"sessions"));
        foreach(var id in new[]{"A","B","C"}) {
            var record=new[]{
                JsonSerializer.Serialize(new{timestamp=DateTimeOffset.UtcNow,type="session_meta",payload=new{id="example-"+id,originator="Codex Desktop",cwd="Z:/sample-"+id}}),
                JsonSerializer.Serialize(new{timestamp=DateTimeOffset.UtcNow,type="turn_context",payload=new{turn_id="test-"+id,model="sample-model",effort="high"}})
            };
            File.WriteAllLines(Path.Combine(sessions.FullName,"rollout-"+id+".jsonl"),record);
        }
        int exit=1;
        string file=Path.Combine(tmp.FullName,"switch");
        var launcher=new Launcher(Profile.Open(tmp.FullName),ops,file);
        launcher.ShowActivated=false;launcher.Left=-2400;launcher.Top=-1000;launcher.WindowStartupLocation=WindowStartupLocation.Manual;
        app.MainWindow=launcher;
        launcher.Show();
        app.Dispatcher.InvokeAsync(async ()=>{
            try {
                var l=launcher;
                if(args is ["--test-route",var fixtureDirPdf]){await OfficeRouting(tmp.FullName,fixtureDirPdf);exit=0;return;}
                if(args is ["--office-ui",var sampleDir]){
                    foreach(string suffix in new[]{"docx","xlsx","pptx"}){
                        var sample=Path.Combine(sampleDir,"sample."+suffix);
                        var preview=new PreviewWindow(sample,true){Left=-2800,Top=-1800,ShowActivated=false,WindowStartupLocation=WindowStartupLocation.Manual};
                        preview.Show();
                        for(int j=0;j<580 && !preview.Summary.Text.Contains("Office 导出的 PDF");j++)await Task.Delay(150);
                        Console.WriteLine($"{suffix} nativePDF={preview.Native.IsVisible && preview.Summary.Text.Contains("Office 导出的 PDF")}");
                        preview.Close();await Task.Delay(750);
                    }
                    exit=0;return;
                }
                if(args is ["--ppt-ui",var deck]){
                    var preview=new PreviewWindow(deck){Left=-2800,Top=-1800,ShowActivated=false,WindowStartupLocation=WindowStartupLocation.Manual};
                    preview.Show();
                    for(int j=0;j<150 && !preview.SlideMode.IsVisible && !preview.Plain.IsVisible;j++)await Task.Delay(40);
                    if(!preview.Plain.IsVisible)Click(preview.SlideMode);
                    for(int j=0;j<120 && !preview.Plain.IsVisible;j++)await Task.Delay(40);
                    Assert(preview.Plain.IsVisible && preview.Plain.Text.Contains("第二页") && preview.Plain.Text.Contains("23.5"),"slide text UI and table");
                    SaveVisual((FrameworkElement)preview.Content,"ppt-text");
                    preview.Close();exit=0;return;
                }
                if(args is ["--render-test",var fixtureDir]){await RenderTest(fixtureDir);exit=0;return;}
                if(args is ["--insights-test"]){await InsightsTests(tmp.FullName);exit=0;return;}
                if(args is ["--board-test"]){await BoardTests(tmp.FullName);exit=0;return;}
                if(args is ["--files-test"]){
                    await ChatFiles(tmp.FullName);
                    Console.WriteLine($"PASS {pass} file checks");exit=0;return;
                }
                await Task.Delay(180);
                Assert(l.IsVisible && !l.Busy && ops.Checks==0 && ops.Opens==0 && ops.Diagnostics==0,"manual initial state");
                Assert(!l.ViewMonitor.IsEnabled && l.ViewUsage.IsEnabled && !File.Exists(file),"no diagnostics by default and no silent preference write");
                File.WriteAllText(file,"1"+new string(' ',128));
                Assert(!Launcher.ReadMonitoringChoice(file),"oversized preference ignored");
                File.WriteAllText(file,"bad");
                Assert(!Launcher.ReadMonitoringChoice(file),"malformed monitor preference fails closed");
                File.WriteAllText(file,"1");
                Assert(Launcher.ReadMonitoringChoice(file),"existing monitoring opt-in respected");
                File.WriteAllText(file,"0");
                Assert(l.OpenStep.Text=="打开 Codex","launcher names the correct desktop client");
                Assert(l.ProductTitle.Text=="对话文件助手" && l.Title==l.ProductTitle.Text && l.Tray.Text==l.Title,"Chinese product, title and tray");
                Assert(l.Files.Keyword.IsVisible && l.Files.RecentFiles.IsVisible && l.Files.FromChat.IsVisible &&
                    l.Files.ActualHeight>l.Panel.ActualHeight*0.38 &&
                    l.Files.TranslatePoint(new Point(0,l.Files.ActualHeight),l.Panel).Y<l.ViewUsage.TranslatePoint(new Point(0,0),l.Panel).Y,
                    "file search above usage and startup");
                Save(l,"idle");
                Click(l.LanguageButton);await Task.Delay(80);
                Assert(l.MainAction.Content.ToString()=="Check account" && l.Files.FromChat.Content.ToString()=="Chat files","English UI switch");
                Assert(l.OpenStep.Text=="Open Codex","English launcher names Codex");
                Assert(l.ProductTitle.Text=="Chat File Finder" && l.Title==l.ProductTitle.Text && l.Tray.Text==l.Title,"English product, title and tray");
                Save(l,"idle-en");
                Assert(l.ExitButton.TranslatePoint(new Point(),l.Panel).X<l.Alt.TranslatePoint(new Point(),l.Panel).X &&
                    l.TrayButton.TranslatePoint(new Point(l.TrayButton.ActualWidth,0),l.Panel).X<l.Alt.TranslatePoint(new Point(),l.Panel).X,
                    "English action buttons do not overlap");
                Click(l.LanguageButton);await Task.Delay(80);
                Assert(l.MainAction.Content.ToString()=="检查账户" && !Ui.English,"restore Chinese UI");
                using (var updates=new UpdateController(l)){
                    var dialog=new Updates(updates){Left=-2400,Top=-1200,WindowStartupLocation=WindowStartupLocation.Manual};
                    dialog.Render();
                    dialog.Show();await Task.Delay(100);
                    Assert(!dialog.Apply.IsEnabled,"no unsigned install");
                    if(ReleaseSource.OnlineRoot=="")Assert(!dialog.Online.IsEnabled,"offline preview");
                    SaveVisual((FrameworkElement)dialog.Content,"updates");
                    var license=new LicenseWindow{Left=-2400,Top=-1200,WindowStartupLocation=WindowStartupLocation.Manual};
                    license.Show();await Task.Delay(60);
                    Assert(license.Terms.IsReadOnly && license.Terms.Text==File.ReadAllText("LICENSE"),"MPL text from embedded resource");
                    SaveVisual((FrameworkElement)license.Content,"license");
                    LanguagePack.Apply(true,false);
                    Assert(license.SaveSource.Content.ToString()=="Export source ZIP","English source access");
                    LanguagePack.Apply(false,false);
                    license.Close();
                    dialog.Close();
                }
                await OnlineChecks.Run(l,tmp.FullName,Assert,SaveVisual);
                HealthChecks.Run(Assert,tmp.FullName);
                await OfficeRouting(tmp.FullName);
                await InsightsTests(tmp.FullName);
                await BoardTests(tmp.FullName);
                await PhaseThree.Test(tmp.FullName,Assert,SaveVisual);
                DirectFiles(l,tmp.FullName);
                await ChatFiles(tmp.FullName);
                Click(l.MainAction);await Wait(l);
                Assert(l.MainAction.Content.ToString()=="打开 Codex" && ops.Checks==1 && ops.Opens==0 && ops.Diagnostics==0,"manual check only");
                Save(l,"ready");
                Click(l.LanguageButton);await Task.Delay(80);
                Assert(l.MainAction.Content.ToString()=="Open Codex" && ops.Checks==1,"preserve account readiness");
                Save(l,"ready-en");
                Click(l.LanguageButton);
                void Toggle(bool value) {
                    l.MonitorToggle.IsChecked=value;
                    l.MonitorToggle.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
                }
                Toggle(false);
                Assert(File.ReadAllText(file)=="0" && !l.ViewMonitor.IsEnabled && l.ViewUsage.IsEnabled,"switch off");
                Save(l,"usage-off");
                var localPath=Path.Combine(sessions.FullName,"rollout-A.jsonl");
                string NewUsage(string response)=>JsonSerializer.Serialize(new{timestamp=DateTimeOffset.UtcNow,type="token_usage_record",
                    payload=new{turn_id="test-A",thread_id="example-A",response_id=response,model="sample-model",
                    usage=new{input_tokens=20,output_tokens=5,cached_input_tokens=12,reasoning_output_tokens=2}}});
                File.AppendAllLines(localPath,[NewUsage("resp_qa_a")]);
                Click(l.ViewUsage);
                var usage=l.analysis!;
                usage.Left=-2450;usage.Top=-1500;
                for(int i=0;i<80&&usage.SumVal.Text!="25";i++)await Task.Delay(50);
                Assert(usage.LocalOnly && usage.IsVisible && usage.SumVal.Text=="25" && usage.Timeline.Items.Count==1 &&
                    l.Viewer==null && ops.Diagnostics==0 && ops.Opens==0 && ops.Checks==1,"usage with switch off loads tokens only, no viewer or launch");
                Assert(usage.Diff.Visibility==Visibility.Collapsed && usage.InColumn.Visibility==Visibility.Visible &&
                    usage.HeaderColumn.Visibility==Visibility.Collapsed,"local mode uses token columns, no report columns");
                usage.Tabs.SelectedIndex=1;
                await Task.Delay(100);
                SaveVisual((FrameworkElement)usage.Content,"local-usage");
                Click(l.LanguageButton);await Task.Delay(100);
                Assert(usage.HistoryTab.Header.ToString()=="Usage details" && usage.Title=="Usage analytics","standalone English labels");
                SaveVisual((FrameworkElement)usage.Content,"local-usage-en");
                Click(l.LanguageButton);
                Click(l.ViewUsage);
                Assert(l.analysis==usage && File.ReadAllText(file)=="0","one usage window, monitor preference unchanged");
                File.AppendAllLines(localPath,[NewUsage("resp_qa_b")]);
                for(int i=0;i<80&&usage.SumVal.Text!="50";i++)await Task.Delay(50);
                Assert(usage.SumVal.Text=="50" && l.Viewer==null,"usage updates without model monitoring");
                usage.Query.Text="sample-model";
                Click(l.MainAction);await Wait(l);
                Assert(ops.Opens==1&&ops.Diagnostics==0&&l.IsVisible&&l.Tray.Visible,"normal launch stays open");
                Save(l,"normal");
                ops.Active=false;Toggle(true);
                await l.Launch();
                Assert(ops.Diagnostics==1&&l.Tray.Visible&&l.Viewer?.IsVisible==true,"diagnostic launch keeps application");
                var w=l.Viewer!;
                w.Left=-2500;
                await Task.Delay(800);
                Assert(l.analysis==usage && !usage.LocalOnly && usage.SumVal.Text=="50" &&
                    usage.HistoryTab.Header.ToString()=="调用时间轴","monitor reuses usage window without duplicate totals");
                SaveVisual((FrameworkElement)w.Content,"monitor");
                w.Threads.SelectedIndex=1;
                var selectedId=w.CurrentThread;
                Click(w.MiniButton);
                await Task.Delay(90);
                Assert(w.mini is {Topmost:true,IsVisible:true} && !w.IsVisible,"mini switches without a second engine");
                SaveVisual((FrameworkElement)w.mini!.Content,"mini");
                w.RestoreWindow();
                Assert(w.CurrentThread==selectedId && !w.mini.IsVisible && w.IsVisible,"expand preserves pinned thread");
                Click(l.LanguageButton);await Task.Delay(800);
                SaveVisual((FrameworkElement)w.Content,"monitor-en");
                Assert(w.Requested.Text=="sample-model" && w.Reported.Text=="Unknown","English monitor preserves model identity");
                Assert(w.CurrentThread==selectedId && selectedId!=null && w.Pin.IsChecked==true,"pinned thread survives language switch");
                Click(l.LanguageButton);await Task.Delay(650);
                var detail=new WatchDesktop.Details(w,Profile.Open(tmp.FullName)) {Left=-2800,Top=-1800,WindowStartupLocation=WindowStartupLocation.Manual};
                detail.UpdateData(w.Data!,null,true);
                detail.Show();
                for(int i=0;i<4;i++){
                    detail.Sections.SelectedIndex=i;
                    await Task.Delay(70);
                    SaveVisual((FrameworkElement)detail.Content,"detail"+i);
                }
                Click(l.LanguageButton);await Task.Delay(800);
                detail.UpdateData(w.Data!,null,true);
                Assert(detail.Projects.Columns[0].Header.ToString()=="Project" && detail.Items.Columns[0].Header.ToString()=="Type","English labels for open grid and inactive tab");
                for(int i=0;i<4;i++){
                    detail.Sections.SelectedIndex=i;
                    await Task.Delay(80);
                    SaveVisual((FrameworkElement)detail.Content,"details-en"+i);
                }
                Click(l.LanguageButton);
                detail.Close();
                foreach(var scale in new[]{1d,1.5d,2d}) {
                    double height=1040/scale,width=1920/scale;
                    Graphite.FitToArea(w,width,height);
                    l.Fit.MaxHeight=height-62;
                    w.UpdateLayout();l.UpdateLayout();
                    await Task.Delay(80);
                    Assert(l.Fit.ActualHeight<=height-60 && w.ActualHeight<=height && w.OpenDetails.IsVisible &&
                        w.OpenDetails.TranslatePoint(new Point(0,w.OpenDetails.ActualHeight),w).Y<=w.ActualHeight,
                        $"launcher and monitor work area at {scale*100}%");
                }
                l.Restore();
                Assert(l.IsVisible && !l.Viewer!.IsVisible,"back to launcher");
                await l.Launch();
                Assert(ops.Diagnostics==1&&ops.Opens==2,"existing client only reactivated");
                ops.Active=false;ops.Blocked=true;
                await l.Launch();
                Assert(ops.Diagnostics==1&&ops.Opens==2,"busy guard");
                ops.Blocked=false;ops.Safe=false;
                await l.Launch();
                Assert(ops.Diagnostics==1&&l.MainAction.Content.ToString()=="普通打开","hash mismatch no auto fallback");
                ops.Safe=true;Toggle(false);
                Assert(usage.IsVisible && usage.LocalOnly && usage.Query.Text=="sample-model" && usage.SumVal.Text=="50" &&
                    usage.Timeline.Items.Count==2 && l.Viewer==null,"switching off keeps window, query and totals");
                File.AppendAllLines(localPath,[NewUsage("resp_qa_c")]);
                for(int i=0;i<80&&usage.SumVal.Text!="75";i++)await Task.Delay(50);
                Assert(usage.SumVal.Text=="75" && usage.Timeline.Items.Cast<UsageItem>().All(x=>x.Report==null &&
                    x.Original.Kind==Signal.Usage),"local reading continues after monitor closes");
                usage.Close();
                Assert(l.analysis==null && !usage.LocalOnly && l.Viewer==null,"close stops independent reader");
                var workers=new List<Task>();
                for(int cycle=0;cycle<12;cycle++){
                    var probe=new WatchDesktop.UsageWindow(Profile.Open(tmp.FullName)){
                        Left=-2400,Top=-1200,WindowStartupLocation=WindowStartupLocation.Manual,ShowActivated=false};
                    probe.UseLocal();workers.Add(probe.ReaderTask!);
                    probe.Show();
                    if(cycle%3==0)await Task.Delay(12);
                    probe.Close();
                }
                await Task.WhenAll(workers).WaitAsync(TimeSpan.FromSeconds(5));
                Assert(workers.All(t=>t.IsCompletedSuccessfully),"12 rapid open/close cycles end all local workers");
                ops.Startup=DesktopStatus.TimedOut;
                await l.Launch();
                Assert(l.IsVisible && l.Heading.Text.Contains("等待账户"),"desktop timeout stays open");
                ops.Outcome=Result.SignedOut;Click(l.Alt);await Wait(l);
                Assert(l.Heading.Text.Contains("登录")&&ops.Opens==3,"signed out waits for user");
                l.Files.PathBox.Text="sample";l.Files.PathBox.Clear();
                ops.Active=false;ops.Missing=true;
                int probes=ops.Checks;
                await l.Launch(true);
                Assert(l.Heading.Text=="未找到 Codex 桌面版" && ops.Opens==3 && l.Files.IsEnabled && l.ViewUsage.IsEnabled,
                    "missing package never opens Explorer or enters startup wait");
                Save(l,"missing");
                Click(l.MainAction);await Wait(l);
                Assert(ops.Checks==probes && l.Value0.Text=="未安装" && l.Value2.Text=="未启动","no account probe without registered package");
                Click(l.LanguageButton);
                Assert(l.Heading.Text=="Codex desktop not found" && l.MainAction.Content.ToString()=="Recheck","missing package in English");
                Save(l,"missing-en");
                Click(l.LanguageButton);
                ops.Missing=false;ops.WaitForCancel=true;
                Click(l.MainAction);
                for(int i=0;i<100 && ops.Checks==probes;i++)await Task.Delay(20);
                Assert(l.Busy && ops.Checks==probes+1,"manual probe started once");
                await l.Launch();
                Click(l.MainAction);await Wait(l);
                Assert(l.Heading.Text=="已取消检查" && ops.Opens==3 && ops.Checks==probes+1,"cancel check and suppress simultaneous launch");
                ops.WaitForCancel=false;ops.Startup=DesktopStatus.Waiting;
                var waiting=l.Launch(true);
                for(int i=0;i<100 && ops.Opens==3;i++)await Task.Delay(20);
                Click(l.MainAction);await waiting.WaitAsync(TimeSpan.FromSeconds(3));
                Assert(l.Heading.Text=="已停止等待" && ops.Active && ops.Opens==4,"cancel startup wait leaves client alone");
                l.Close();
                Assert(!l.IsVisible && l.Tray.Visible,"close hides to tray");
                l.Restore();
                Assert(l.IsVisible,"restore from tray");
                Console.WriteLine($"PASS {pass} checks");exit=0;
            }catch(Exception e){Console.Error.WriteLine(e);}
            finally {launcher.Quit();}
        },DispatcherPriority.Background);
        app.Run();
        return exit;
    }
}
