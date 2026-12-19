// SPDX-License-Identifier: MPL-2.0
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using CodexLaunch;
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
        LanguagePack.Apply(false,false);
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
