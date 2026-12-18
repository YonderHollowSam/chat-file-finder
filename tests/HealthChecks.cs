// SPDX-License-Identifier: MPL-2.0
using System.IO;
using System.Text;
using System.Text.Json;
using Watch;
using CodexLaunch;
using WatchDesktop;

internal static class HealthChecks
{
    public static void Run(Action<bool,string> ok,string tmp)
    {
        // Feed the same UTF-8 stream at every possible split, including CR/LF and multi-byte text.
        var bytes=Encoding.UTF8.GetBytes("中\nabc\r\n\n123456789\nxyz\n尾");
        for(int i=0;i<=bytes.Length;i++){
            var buffer=new LineBuffer(8);
            var output=new List<string>();
            void Take(ReadOnlyMemory<byte> line)=>output.Add(Encoding.UTF8.GetString(line.Span));
            buffer.FeedBlock(bytes.AsMemory(0,i),Take);
            buffer.FeedBlock(bytes.AsMemory(i),Take);buffer.Finish(Take);
            if(buffer.Dropped!=1 || !output.SequenceEqual(["中","abc","xyz","尾"]))throw new Exception("boundary "+i);
        }
        ok(true,"all UTF-8/CRLF/oversize block splits");
        var now=DateTimeOffset.Now;
        var who=new Identity("fixture","thread-test","Example","主任务","桌面");
        var e=new Evidence(who,"a",now,Signal.Usage,"fixture","model",Response:"resp_a");
        var ledger=new Ledger();
        ledger.Add(e);
        var original=ledger.Snapshot([],"test");
        var again=ledger.Snapshot(["health"],"test");
        ok(ReferenceEquals(original.Lanes,again.Lanes) && again.Sources.Single()=="health","idle ledger reuses immutable rows with fresh source status");
        ledger.Add(e with{Turn="b",Response="resp_b",At=now.AddSeconds(1)});
        ledger.Add(e with{Kind=Signal.Different,At=now.AddSeconds(2),Server="delayed"});
        var view=ledger.Snapshot([],"test");
        ok(view.Lanes.Single().Turn=="b" && original.Lanes.Single().Turn=="a","late old response cannot replace a newer turn");
        var book=new UsageBook();
        var cost=new Tokens(8,2,3,1,10);
        book.Add(e,cost);
        var before=book.Snapshot();
        var expected=new List<Evidence>{e};
        var random=new Random(42);
        for(int i=0;i<650;i++){
            var sample=e with{At=now.AddMilliseconds(random.Next(180)),Response=$"resp_sample{i}"};
            book.Add(sample,cost);expected.Add(sample);
            if(i%37==0)book.Snapshot();
        }
        var after=book.Snapshot();
        ok(before.Items.Length==1 && after.Items.Select(x=>x.Original).SequenceEqual(expected.OrderByDescending(x=>x.At)),
            "incremental sort agrees with stable reference including out-of-order timestamps");
        book.Quota(new Limits(now,new(300,25,null),null,true));
        ok(ReferenceEquals(after.Items,book.Snapshot().Items),"quota-only refresh keeps timeline rows");
        book.Add(e with{Kind=Signal.Wire,Server="new",Wire=new("new","new",[],"标识不同")});
        ok(book.Snapshot().Items.Single(x=>x.Original==e).Reported=="new" && before.Items[0].Report==null,"late wire updates invalidate only the next snapshot");
        var trace=new TraceJoin();
        var run=Guid.NewGuid().ToString("N");
        // Repeating dictionary evictions must retire the oldest insertions, not the most recent.
        for(int i=0;i<9500;i++)trace.Add(e with{Response="resp_"+i});
        for(int i=0;i<3200;i++)trace.Add(new Sample("WS",run,"resp_"+(6300+i),"model","response.created",[]));
        trace.Add(new Sample("WS",run,"resp_9400","model","response.completed",[]));
        var linked=new List<Evidence>();trace.Flush(linked.Add);
        ok(linked.Count(x=>x.Response=="resp_9400" && x.Wire?.Created=="model")==1,"diagnostic FIFO retains recent responses after several rotations");
        trace.Add(new Sample("closed",run));
        for(int i=0;i<600;i++)trace.Add(new Sample("beat",Guid.NewGuid().ToString("N"),Dropped:int.MaxValue));
        ok(trace.ActiveRuns<=256 && trace.Status.Length>0,"bounded relay state and overflow-safe loss totals");

        var home=Directory.CreateDirectory(Path.Combine(tmp,"health"));
        var dir=home.CreateSubdirectory("sessions");
        var path=Path.Combine(dir.FullName,"rollout-thread-test.jsonl");
        string Row(string type,object payload)=>JsonSerializer.Serialize(new{type,timestamp=now,payload});
        var header=Row("session_meta",new{id="thread-test",cwd="Z:/sample"});
        string Usage(string response_id,string thread_id="thread-test")=>Row("token_usage_record",
            new{turn_id="t",thread_id,response_id,usage=new{input_tokens=8,output_tokens=2}});
        using var engine=Engine.ForUsage(Profile.Open(home.FullName),false);
        File.WriteAllText(path,header+"\n"+Usage("resp_1")+"\n"+Usage("resp_2")[..20]);
        ok(engine.ScanUsage().Items.Length==1,"unfinished tail deferred");
        File.AppendAllText(path,Usage("resp_2")[20..]+"\n");
        ok(engine.ScanUsage().Items.Length==2,"reassembled append counted once");
        File.WriteAllText(path,header+"\n"+Usage("resp_3")+"\n");
        var stamp=File.GetLastWriteTimeUtc(path);
        ok(engine.ScanUsage().Items.Length==3,"truncated session recovers");
        var replacement=Path.Combine(dir.FullName,"next.tmp");
        File.WriteAllText(replacement,header+"\n"+Usage("resp_4")+"\n");
        File.SetLastWriteTimeUtc(replacement,stamp);
        File.Move(replacement,path,true);
        ok(engine.ScanUsage(true).Items.Length==4,"same-size and timestamp replacement detected by file identity");
        File.AppendAllLines(path,["{bad json}",Usage("resp_x","other"),Usage("resp_y","invalid id"),
            new string('x',270000),Usage("resp_5"),Usage("resp_5")]);
        var recovered=engine.ScanUsage();
        ok(recovered.Items.Length==5 && recovered.Duplicates==1,"bad lines and unrelated threads do not corrupt usage");
        File.AppendAllLines(path,[Row("event_msg",new{padding=new string('x',320),type="token_count",
            rate_limits=new{limit_id="codex",primary=new{window_minutes=300,used_percent=26}}})]);
        ok(engine.ScanUsage().Quota?.Five?.Used==26,"quota after a long metadata field");
        File.Delete(path);engine.ScanUsage();
        File.WriteAllText(path,header+"\n"+Usage("resp_6")+"\n");
        ok(engine.ScanUsage(true).Items.Length==6,"deleted and recreated session is rediscovered");
        var id=Guid.NewGuid().ToString("N");
        using(var watcher=new Engine(Profile.Open(home.FullName),true)){
            watcher.Scan();
            File.AppendAllLines(path,[Usage("resp_"+id)]);
            bool detected=false;
            for(int i=0;i<30 && !detected;i++){
                watcher.Wait(75);
                detected=watcher.Scan(false).Usage!.Items.Any(x=>x.Original.Response=="resp_"+id);
            }
            ok(detected,"file watcher and fallback observe appended response");
        }
        using(var exclusive=File.Open(path,FileMode.Open,FileAccess.ReadWrite,FileShare.None))
            ok(exclusive.Length>0,"reader releases file handles after scan");
        using(var stopped=new Engine(Profile.Open(home.FullName),false,new CancellationToken(true))){
            bool cancelled=false;
            try{stopped.Scan();}catch(OperationCanceledException){cancelled=true;}
            ok(cancelled,"cancelled scanner does not start a new sweep");
        }
        var chat=new Conversation("thread-test",home.FullName,"demo",path,now);
        var other=Path.Combine(home.FullName,"foreign.txt");
        File.WriteAllText(other,"example");
        File.AppendAllLines(path,[Row("event_msg",new{type="agent_message",thread_id="other",message=other}),
            Row("event_msg",new{type="task_complete",thread_id="other",last_agent_message=other})]);
        ok(ConversationFiles.Read(chat,true,default).Hits.Length==0,"foreign agent and completion messages ignored");
    }
}
