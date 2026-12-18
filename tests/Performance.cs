// SPDX-License-Identifier: MPL-2.0
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using Watch;
using CodexLaunch;
using WatchDesktop;

internal static class Performance
{
    static void Measure(string name,int repeats,Action<int> work)
    {
        var elapsed=new double[repeats];
        var start=GC.GetAllocatedBytesForCurrentThread();
        for(int i=0;i<repeats;i++){
            var t=Stopwatch.GetTimestamp();
            work(i);
            elapsed[i]=Stopwatch.GetElapsedTime(t).TotalMilliseconds;
        }
        long bytes=(GC.GetAllocatedBytesForCurrentThread()-start)/repeats;
        Array.Sort(elapsed);
        Console.WriteLine(FormattableString.Invariant($"{name} n={repeats} median_ms={elapsed[repeats/2]:F3} p95_ms={elapsed[(int)Math.Ceiling(repeats*.95)-1]:F3} alloc_bytes_per_op={bytes}"));
    }
    public static int Run()
    {
        using var process=Process.GetCurrentProcess();
        try{process.PriorityClass=ProcessPriorityClass.BelowNormal;}catch{}
        var root=Directory.CreateTempSubdirectory("usage-bench-");
        try{
            Console.WriteLine("SYNTHETIC benchmark "+Versions.Current);
            var profile=Profile.Open(root.FullName);
            var dir=root.CreateSubdirectory("sessions");
            var at=DateTimeOffset.Now;
            string Row(string type,object payload)=>JsonSerializer.Serialize(new{type,payload,timestamp=at});
            string PathOf(int i)=>Path.Combine(dir.FullName,$"rollout-example-{i}.jsonl");
            string Call(int i,int j)=>Row("token_usage_record",new{turn_id=$"t-{j}",thread_id=$"example-{i}",
                response_id=$"resp_{i}_{j}",model="sample",usage=new{input_tokens=40,output_tokens=12,total_tokens=52}});
            var filler=Row("response_item",new{padding=new string('x',96*1024)});
            for(int i=0;i<160;i++){
                using var writer=new StreamWriter(PathOf(i));
                writer.WriteLine(Row("session_meta",new{id=$"example-{i}",cwd=$"Z:/demo/P{i%16}"}));
                writer.WriteLine(filler);
                for(int j=0;j<24;j++)writer.WriteLine(Call(i,j));
            }
            using(var warm=new Engine(profile))warm.Scan();
            long baseline=GC.GetTotalMemory(true);
            using(var engine=new Engine(profile)){
                View? view=null;
                Measure("initial",1,_=>view=engine.Scan());
                if(view!.Lanes.Length!=160 || view.Usage!.Items.Length!=3840)throw new Exception("Initial count");
                Console.WriteLine("retained_managed_bytes="+(GC.GetTotalMemory(true)-baseline));
                Measure("idle_fallback",35,_=>view=engine.Scan(false));
                Measure("force_recheck",10,_=>view=engine.Scan(true));
                Measure("append",36,i=>{
                    File.AppendAllLines(PathOf(i),[Call(i,24)]);
                    view=engine.Scan(false);
                    if(view.Usage!.Items.Length!=3841+i)throw new Exception("Lost append");
                });
            }
            using(var watcher=new Engine(profile,true)){
                watcher.Scan();
                Measure("idle_watched",80,_=>watcher.Scan(false));
            }
            var app=new App();app.InitializeComponent();LanguagePack.Apply(false,false);
            var panel=new UsageWindow(profile);
            panel.Range.SelectedIndex=3;
            var book=new UsageBook();
            var threads=Enumerable.Range(0,160).Select(i=>new Identity("demo","thread-"+i,"project-"+(i%16),"主任务","桌面")).ToArray();
            void Add(int i)=>book.Add(new Evidence(threads[i%160],"t"+i,at.AddMilliseconds(i),Signal.Usage,
                "test","sample-"+(i%8),Response:"resp_"+i),new Tokens(40,12,10,2,52));
            for(int i=0;i<49000;i++)Add(i);
            panel.UpdateData(book.Snapshot(),null);
            Measure("snapshot_49k",30,i=>{ Add(49000+i);book.Snapshot(); });
            panel.UpdateData(book.Snapshot(),null);
            Measure("filter_49k",20,i=>panel.Query.Text=i%2==0?"project-12":"sample");
            panel.Query.Text="";
            if(panel.SumVal.Text!=Tokens.Number(49030L*52))throw new Exception("Incorrect totals "+panel.SumVal.Text+" count="+book.Snapshot().Items.Length);
            panel.Close();
            return 0;
        } finally {root.Delete(true);}
    }
}
