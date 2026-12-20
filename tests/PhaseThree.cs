// SPDX-License-Identifier: MPL-2.0
using System.IO;
using System.Text.Json;
using System.Windows;
using WatchDesktop;
using Watch;
using CodexLaunch;

internal static class PhaseThree
{
    static JsonElement Json(string raw)=>JsonSerializer.Deserialize<JsonElement>(raw);
    internal static int Summary()
    {
        // Deliberately opt in. No model names, paths, IDs, account values or content in stdout.
        using var engine=Engine.ForUsage(Profile.Open(),false);
        var stats=engine.ScanUsage();
        var rows=stats.Items.Where(x=>x.Cost!=null).ToArray();
        Console.WriteLine($"Local tail sample only. Count={rows.Length} projects={rows.Select(x=>x.ProjectKey).Distinct().Count()} threads={rows.Select(x=>x.Original.Lane).Distinct().Count()} 5h={stats.Quota?.Five!=null} 7d={stats.Quota?.Week!=null} duplicates={stats.Duplicates} missing={stats.Skipped} balanced={rows.Count(x=>x.Cost!.Total==x.Cost.Input+x.Cost.Output)}");
        return rows.Length>0?0:2;
    }
    internal static async Task Test(string tmp,Action<bool,string> check,Action<FrameworkElement,string> save)
    {
        var now=DateTimeOffset.Now;
        var owner=new Identity("sample","sample-01","Example","主任务","桌面","one");
        var a=new Evidence(owner,"turn-a",now,Signal.Usage,"token_usage_record","example-A",Response:"resp_example1");
        var b=a with {Owner=owner with {Thread="sample-02",ProjectKey="two",Role="子任务"},Response="resp_example2",Request="example-B",Replay=true};
        var book=new UsageBook();
        var cost=Tokens.Parse(Json("""{"usage":{"input_tokens":1200,"output_tokens":300,"cached_input_tokens":900,"reasoning_output_tokens":160}}"""))!;
        check(cost.Total==1500 && cost.Cached==900 && cost.Reasoning==160,"cache and reasoning included exactly once");
        check(Tokens.Parse(Json("""{"usage":{"input_tokens":2,"output_tokens":3,"cached_input_tokens":9}}"""))==null,"invalid subset ignored");
        check(Tokens.Sum([cost,new Tokens(1,2,null,null,3)]) is {Cached:null,Reasoning:null,Total:1503},"incomplete subtotal stays unknown");
        var second=new Tokens(270,30,200,10,300);
        book.Add(a,cost);book.Add(b,second);book.Add(b,second);book.Add(a with {Response=""},cost);
        var wire=a with {Kind=Signal.Wire,Server="example-C",Source="WS",Wire=new("example-C","example-C",
            [new ModelHeader("response.created","headers","openai-model","example-C")],"标识不同")};
        book.Add(wire with {Turn="turn-b"});
        check(book.Snapshot().Items.All(x=>x.Report==null),"different turn not paired");
        book.Add(wire);
        var data=book.Snapshot();
        check(data is {Items.Length:2,Duplicates:1,Skipped:1} && data.Items.Single(x=>x.Report!=null).Header=="example-C","response deduplication and timeline update");
        var conflicting=new UsageBook();
        conflicting.Add(a,cost);conflicting.Add(wire);conflicting.Add(b with{Response=a.Response},cost);
        check(conflicting.Snapshot() is {Items.Length:0,Skipped:1},"conflicting ownership excluded");
        check(Tokens.Parse(Json("""{"usage":{"input_tokens":9,"output_tokens":3,"total_tokens":20}}"""))==null,"inconsistent totals excluded");
        conflicting.Add(b,second);conflicting.Add(b,cost);
        check(conflicting.Snapshot() is {Items.Length:0,Skipped:2},"conflicting counts excluded");
        var current=new Lane(a.Lane,owner,a.Turn,a,now,"",false,false,0,0);
        foreach(int idx in new[]{1,2,3})
            check(Activity.Filter(data.Items,3,now,current,idx).Single().Original==a,"independent scope "+idx);
        check(Activity.Filter(data.Items,2,now,current,0).Count()==1,"live excludes replay");
        check(!Activity.Filter(data.Items,1,now.AddDays(7),current,0).Any(),"local seven day boundary");
        var local=Limits.Parse(Json("""{"limit_id":"codex","primary":{"window_minutes":10080,"used_percent":29}}"""),now,false);
        check(local is {Five:null,Week.Used:29},"weekly window never substituted for 5h");
        check(Limits.Parse(Json("""{"limit_id":"aux","primary":{"window_minutes":300,"used_percent":9}}"""),now,false)==null,"auxiliary bucket ignored");
        var official=Limits.Parse(Json("""{"rateLimitsByLimitId":{"codex":{"secondary":{"windowDurationMins":300,"usedPercent":15},"primary":{"windowDurationMins":10080,"usedPercent":44}}}}"""),now.AddSeconds(1),true);
        check(official is {Five.Used:15,Week.Used:44,Live:true},"manual quota buckets by duration");
        book.Quota(official);book.Quota(local);
        check(book.Snapshot().Quota==official && LimitWindow.Remaining(new(300,10,now),now)=="待刷新","newest complete snapshot and expired reset");
        var resetBook=new UsageBook();
        var due=now.AddMinutes(-3);
        resetBook.Quota(new(due.AddMinutes(-1),new(300,72,due),new(10080,25,due),false));
        resetBook.Quota(new(due.AddMinutes(-4),new(300,35,due),null,false));
        resetBook.Quota(new(due,new(300,0,due),null,false));
        resetBook.Quota(new(now,new(300,9,now.AddHours(4)),null,true));
        resetBook.Quota(new(due.AddMinutes(-8),new(300,10,due.AddSeconds(3)),null,false));
        var saved=resetBook.Snapshot().Resets;
        check(saved.Length==3 && saved.Single(r=>r.Minutes==300 && r.Reset==due).Left=="28%" &&
            saved.Single(r=>r.Minutes==10080).Left=="75%","separate windows, out-of-order samples and exact boundary");
        var root=Directory.CreateDirectory(Path.Combine(tmp,"analytics")).FullName;
        var profile=Profile.Open(root);
        var folder=Directory.CreateDirectory(Path.Combine(root,"sessions"));
        string Log(string type,object payload)=>JsonSerializer.Serialize(new {timestamp=now,type,payload});
        string id="thread-demo";
        var path=Path.Combine(folder.FullName,"rollout-"+id+".jsonl");
        string Usage(string response_id)=>Log("token_usage_record",new {response_id,turn_id="turn-sample",thread_id=id,
            usage=new{input_tokens=21,output_tokens=6,total_tokens=27}});
        File.WriteAllLines(path,[Log("session_meta",new{id,cwd="Z:/sample"}),Usage("resp_A"),Usage("resp_A"),
            Log("event_msg",new{type="token_count",info=new{total_tokens=900},rate_limits=new {limit_id="codex",primary=new{window_minutes=300,used_percent=20}}})]);
        var history=History.Read(profile,now.AddDays(-1),default);
        check(history.Rows.Length==1 && history.Rows[0].Model=="未知","backfill once, no fabricated model");
        using(var engine=new Engine(profile)){
            var before=engine.Scan().Usage!;
            check(before.Quota?.Five?.Used==20 && before.Items.Single().Cost?.Total==27,"file parser ignores cumulative totals");
            engine.Backfill(history.Rows);
            File.AppendAllLines(path,[Usage("resp_B")]);
            var after=engine.Scan().Usage!;
            check(after.Items.Length==2 && after.Items.Count(x=>x.Original.Replay)==1,"new response while backfilling");
        }
        var canceled=false;
        try{History.Read(profile,now,new CancellationToken(true));}catch(OperationCanceledException){canceled=true;}
        check(canceled,"history cancellation");
        string FileAt(string name, string text){var p=Path.Combine(root,name);File.WriteAllText(p,text);return p;}
        var textFile=FileAt("sample report.md","sample\n"+new string('a',70000));
        check(PreviewData.Read(textFile) is {Truncated:true,Text.Length:65536},"bounded plain preview");
        check(PreviewData.Read(FileAt("auth.json","{}"))==null && PreviewData.Read(FileAt("test.html","test"))==null &&
            PreviewData.Read(FileAt("binary.txt","a\0b"))==null && PreviewData.Read(@"\\server\example.md")==null,"preview excludes credentials, html, binary and network shares");
        // Source archives can be built inside a dot-directory. Keep the preview fixture
        // in the same disposable project as the other files, with privacy checks intact.
        var image=Path.Combine(root,"test.png");
        File.Copy("artifacts/checks/idle.png",image);
        check(PreviewData.Read(image)?.Picture?.PixelWidth>0 && PreviewData.Read(FileAt("broken.jpg","invalid"))==null,"raster preview and invalid image");
        check(ConversationFiles.Search(root,null,"REPORT sample .md",default).Hits.Single().FullPath==textFile,"multi-term project search");
        var thumbnail=ImageTile.Decode(image);
        check(thumbnail!=null && thumbnail.IsFrozen && Math.Max(thumbnail.PixelWidth,thumbnail.PixelHeight)<=96 &&
            ImageTile.Decode(textFile)==null,"image thumbnail size, immutable and format limited");
        var textHit=new FileHit(textFile,"",default,true);
        var imageHit=new FileHit(image,"",default,true);
        var items=FileInteractions.Payload([textHit,imageHit,textHit]);
        check(items?.GetData(DataFormats.FileDrop) is string[] paths && paths.SequenceEqual(new[]{textFile,image}) &&
            items.GetData("Preferred DropEffect") is MemoryStream effect && BitConverter.ToInt32(effect.ToArray())==1,"copy-only file array without clipboard side effects");
        check(FileInteractions.Payload([textHit,imageHit with{Missing=true}])==null &&
            FileInteractions.Payload([textHit,imageHit with{FullPath=@"\\server\share\file.jpg"}])==null,"reject entire missing or remote selection");
        foreach(var ext in new[]{"docx","pptx","xlsx","pdf","doc","xls","ppt"}){
            var bad=FileAt("broken."+ext,"not a document");
            bool rejected=false;
            try{using var test=DocumentView.Validate(bad);}catch(InvalidDataException){rejected=true;}
            check(PreviewData.Accepts(bad) && rejected,"validate local document "+ext);
        }
        check(!PreviewData.Accepts(Path.Combine(root,"unsafe.docm")) && !PreviewData.Accepts(Path.Combine(root,"secret.xlsx")),"exclude macros and sensitive documents");
        var preview=new PreviewWindow(textFile){Left=-2500,Top=-1500,WindowStartupLocation=WindowStartupLocation.Manual,ShowActivated=false};
        preview.Show();
        for(int i=0;i<50 && preview.Plain.Text.Length==0;i++)await Task.Delay(20);
        check(preview.Plain.IsReadOnly && preview.Plain.Text.StartsWith("sample"),"preview renders read-only text");
        preview.Close();
        var win=new UsageWindow(profile){Left=-2500,Top=-1500,WindowStartupLocation=WindowStartupLocation.Manual,ShowActivated=false};
        win.Show();win.Range.SelectedIndex=3;
        win.UpdateData(resetBook.Snapshot(),current);
        win.Tabs.SelectedIndex=2;await Task.Delay(100);save((FrameworkElement)win.Content,"reset-zh");win.Tabs.SelectedIndex=0;
        check(win.ResetRows.Items.Count==2,"expired windows only in reset history");
        win.UpdateData(book.Snapshot(),current);
        await Task.Delay(100);
        check(win.Totals.Items.Count==2 && win.SumVal.Text=="1,800" && !win.Refresh.IsEnabled,"same folder name stays separate, local source offline");
        save((FrameworkElement)win.Content,"usage");
        win.Query.Text="example-B";
        check(win.SumVal.Text=="300","usage text filter");
        win.Query.Clear();
        win.Diff.IsChecked=true;win.Diff.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.CheckBox.ClickEvent));
        check(win.Timeline.Items.Count==1,"timeline differences without double counting");
        LanguagePack.Apply(true,false);
        win.Tabs.SelectedIndex=1;
        await Task.Delay(100);
        check(win.Timeline.Columns[0].Header.ToString()=="Time","timeline language");
        save((FrameworkElement)win.Content,"timeline-en");
        LanguagePack.Apply(false,false);
        foreach(double scale in new[]{1d,1.5d,2d}) {
            Graphite.FitToArea(win,1920/scale,1040/scale);
            win.UpdateLayout();
            await Task.Delay(45);
            check(win.ActualHeight<=1040/scale && win.Timeline.ActualHeight>80 &&
                win.Coverage.TranslatePoint(new Point(0,win.Coverage.ActualHeight),win).Y<win.ActualHeight,
                $"usage panel at {scale*100}%");
        }
        win.Close();
    }
}
