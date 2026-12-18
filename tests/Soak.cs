// SPDX-License-Identifier: MPL-2.0
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using Watch;

internal static class Soak
{
    // Opt-in local test. All inputs belong to the disposable directory.
    internal static int Run(int seconds)
    {
        if(seconds is <5 or >600)return 2;
        using var self=Process.GetCurrentProcess();
        try{self.PriorityClass=ProcessPriorityClass.BelowNormal;}catch{}
        var root=Directory.CreateTempSubdirectory("helper-endurance-");
        try {
            var home=Profile.Open(root.FullName);
            var dir=root.CreateSubdirectory("sessions");
            const int lanes=8;
            string Id(int i)=>"bench-"+i;
            string PathOf(int i)=>Path.Combine(dir.FullName,"rollout-"+Id(i)+".jsonl");
            string Log(string type,object payload)=>JsonSerializer.Serialize(new{type,timestamp=DateTimeOffset.Now,payload})+"\n";
            for(int i=0;i<lanes;i++)
                File.WriteAllText(PathOf(i),Log("session_meta",new{id=Id(i),cwd="Z:/sample/"+Id(i)}));
            using var engine=new Engine(home,true);
            int calls=0,duplicates=0,scans=0,splits=0;
            var costs=new List<double>();
            var run=Guid.NewGuid().ToString("N");
            var watch=Stopwatch.StartNew();
            var cpu=self.TotalProcessorTime;
            int firstHandles=0,peakHandles=0;
            View Scan(bool force=false){
                long start=Stopwatch.GetTimestamp();
                var data=engine.Scan(force);
                costs.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
                scans++;return data;
            }
            Scan(true);
            int next=10;
            Console.WriteLine("SYNTHETIC soak: eight parallel local streams, no user profile or upstream calls");
            for(int round=0;watch.Elapsed.TotalSeconds<seconds;round++){
                bool split=round%11==0,repeat=round%17==0;
                if(round>0 && round%43==0){
                    engine.PostSample(new("closed",run));run=Guid.NewGuid().ToString("N");
                }
                var records=new string[lanes];
                Parallel.For(0,lanes,new ParallelOptions{MaxDegreeOfParallelism=2},i=>{
                    string model="model-"+i,id=$"resp_{round}_{i}";
                    string row=Log("token_usage_record",new{turn_id="turn-"+round,thread_id=Id(i),
                        response_id=id,model,usage=new{input_tokens=40,output_tokens=12,total_tokens=52}});
                    records[i]=row;
                    File.AppendAllText(PathOf(i),split?row[..(row.Length/2)]:row);
                    foreach(var phase in new[]{"response.completed","response.created"})
                        engine.PostSample(new("WS",run,id,model,phase,[]));
                });
                if(split){
                    if(Scan().Usage!.Items.Length!=calls)throw new Exception("Partial record counted");
                    for(int i=0;i<lanes;i++)File.AppendAllText(PathOf(i),records[i][(records[i].Length/2)..]);
                    splits+=lanes;
                }
                if(repeat){ File.AppendAllText(PathOf(1),records[1]);duplicates++; }
                if(round%23==0)File.AppendAllText(PathOf(0),"{invalid}\n");
                calls+=lanes;
                Thread.Sleep(35);
                var data=Scan();
                if(data.Usage!.Items.Length!=calls || data.Linked!=calls || data.Usage.Duplicates!=duplicates)
                    data=Scan(true);
                if(data.Usage!.Items.Length!=calls || data.Linked!=calls || data.Lanes.Length!=lanes || data.Usage.Duplicates!=duplicates)
                    throw new Exception("Mismatch in counts at "+round);
                if(round%12==0){
                    self.Refresh();
                    if(firstHandles==0)firstHandles=self.HandleCount;
                    peakHandles=Math.Max(peakHandles,self.HandleCount);
                }
                if(watch.Elapsed.TotalSeconds>=next){
                    Console.WriteLine($"elapsed={next}s calls={calls} linked={data.Linked} handles={self.HandleCount}");
                    next+=10;
                }
                Thread.Sleep(125);
            }
            engine.PostSample(new("closed",run));
            var result=Scan(true);
            var items=result.Usage!.Items;
            if(result.Connected || result.Routes!=0 || result.Linked!=calls || items.Length!=calls ||
                items.Sum(x=>x.Cost!.Total)!=52L*calls ||
                items.Any(x=>x.Report==null || x.Report.Server!=x.Model ||
                    x.Report.Owner.Thread!="bench-"+x.Model.Split('-')[1] || x.Report.Turn!=x.Original.Turn))
                throw new Exception("End-to-end correlation");
            costs.Sort();self.Refresh();
            Console.WriteLine(FormattableString.Invariant($"PASS seconds={watch.Elapsed.TotalSeconds:F1} calls={calls} duplicate={duplicates} split={splits} scans={scans} p95_ms={costs[(int)(.95*scans)]:F2} handles_start={firstHandles} handles_peak={peakHandles} handles_end={self.HandleCount} test_cpu_seconds={(self.TotalProcessorTime-cpu).TotalSeconds:F2}"));
            return 0;
        }finally{root.Delete(true);}
    }
}
