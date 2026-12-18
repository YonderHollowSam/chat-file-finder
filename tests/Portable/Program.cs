// SPDX-License-Identifier: MPL-2.0
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
using Watch;

static class PortableChecks
{
    private sealed record Source(string Home,bool PosixPaths) : ISessionSource
    {
        public string Id=>Safe.Token(Home);
        public bool CanReadSessions(string directory)=>directory==Path.Combine(Home,"sessions");
    }

    static int count;
    static void Check(bool ok,string label)
    {
        if(!ok)throw new InvalidOperationException(label);
        Console.WriteLine("PASS "+label);count++;
    }
    static void Main()
    {
        var assembly=typeof(Ledger).Assembly;
        Check(assembly.GetReferencedAssemblies().All(a=>a.Name is not ("Core" or "WindowsBase" or "PresentationCore" or "PresentationFramework" or "System.Windows.Forms" or "System.Security.Principal.Windows")),"independent of Windows host and WPF");
        Check(!assembly.GetTypes().SelectMany(t=>t.GetMethods(BindingFlags.Static|BindingFlags.Public|BindingFlags.NonPublic))
            .Any(m=>(m.Attributes & MethodAttributes.PinvokeImpl)!=0),"no native imports");
        var clock=DateTimeOffset.UtcNow;
        JsonElement Row(string type,object payload)=>JsonSerializer.SerializeToElement(new {type,timestamp=clock,payload});
        Identity Project(string cwd,bool posix)=>Parsing.Header(Row("session_meta",new{id="demo-123",cwd}),"fixture",posix)!;
        Check(Project(@"C:\Dev\Atlas",false).ProjectKey==Project("c:/dev/atlas/",false).ProjectKey,"Windows path variants grouped");
        Check(Project("/work/Atlas",true).ProjectKey!=Project("/work/atlas",true).ProjectKey,"POSIX case preserved");
        Check(Project(@"/work/a\b",true).Project==@"a\b","POSIX backslash is a legal character");
        Check(Project("/项目/示例/",true).Project=="示例","Unicode project name");
        Check(Project("/a/Atlas",true).ProjectKey!=Project("/b/Atlas",true).ProjectKey,"same-name folders independent");
        FileHit[] files=[new("/demo/one/Report.pdf","回复链接",clock,true),
            new("/demo/two/Report.pdf","文件变动",clock.AddMinutes(1),true),
            new("/demo/one/sales.CSV","文件变动",clock,true)];
        Check(FileQuery.Filter(files,"REPORT one",null,"文档",0).Single()==files[0],"multi-term metadata filter");
        Check(FileQuery.Filter(files,"",null,"表格",0).Single()==files[2],"extension case");
        Check(FileQuery.Filter(files,"Report","文件变动",null,0).Single()==files[1],"same name evidence source");
        Check(FileQuery.Filter(files,"Report",null,null,0).First()==files[1],"most recent first");
        var root=Directory.CreateTempSubdirectory("portable-qa-");
        try{
            var dir=root.CreateSubdirectory("sessions");
            var file=Path.Combine(dir.FullName,"rollout-demo-123.jsonl");
            File.WriteAllLines(file,[
                Row("session_meta",new{id="demo-123",cwd="/work/Example"}).GetRawText(),
                Row("response_item",new{role="user",text="DO_NOT_EXPORT"}).GetRawText(),
                Row("token_usage_record",new{thread_id="demo-123",turn_id="turn-1",model="gpt-5.3-codex",response_id="resp_demo_1",
                    usage=new{input_tokens=20,output_tokens=8,cached_input_tokens=12,reasoning_output_tokens=4}}).GetRawText()]);
            var sample=History.Read(new Source(root.FullName,true),clock.AddMinutes(-1),default);
            Check(sample.Rows is [{Cost.Total:28,Cost.Cached:12,Cost.Reasoning:4,Project:"Example"}],"local history without desktop services");
            Check(!SessionFiles.UnlinkedDirectory(dir.FullName,root.FullName),"parent escape rejected");
            var original=sample.Rows.Single().Original;
            var book=new UsageBook();
            book.Merge(sample.Rows);book.Merge(sample.Rows);
            Check(book.Snapshot().Items.Length==1,"backfill deduplication");
            var ledger=new Ledger();
            string alias="private-deployment";
            var sampleWire=new WireFields(alias,"gpt-5.3-codex",[
                new("response.completed","headers","openai-model",alias),
                new("response.completed","headers","cookie","DO_NOT_EXPORT"),
                new("other","private-path","openai-model","private")],"标识不同");
            ledger.Add(original with {Kind=Signal.Wire,Request=alias,Server="gpt-5.3-codex",Wire=sampleWire,
                Reason="DO_NOT_EXPORT",Source="/private/path",Replay=false});
            var snapshot=ledger.Snapshot(["DO_NOT_EXPORT"],"private-user");
            string one=Ledger.Export(snapshot),two=Ledger.Export(snapshot);
            Check(!new[]{alias,"demo-123","turn-1","resp_demo_1","Example","private","DO_NOT_EXPORT","cookie"}
                .Any(x=>one.Contains(x,StringComparison.OrdinalIgnoreCase)),"export removes aliases, paths, raw IDs, secrets and unknown sources");
            var entry=JsonSerializer.Deserialize<JsonElement>(one)[0];
            var header=entry.GetProperty("wire").GetProperty("headers");
            Check(header.GetArrayLength()==1 && entry.Str("requested")==header[0].Str("value") &&
                entry.Str("reported")=="gpt-5.3-codex","same alias stays comparable only inside a report");
            Check(entry.Str("requested")!=JsonSerializer.Deserialize<JsonElement>(two)[0].Str("requested"),"alias cannot be linked across reports");
            var limits=Limits.Parse(JsonSerializer.SerializeToElement(new{limit_id="codex",primary=new{window_minutes=10080,used_percent=70}}),clock,false);
            Check(limits is {Five:null,Week.Used:70},"quota duration semantics");
        }finally{root.Delete(true);}
        foreach(string tag in new[]{"sk-","ghp_","github_pat_","sess-","Bearer","api_key","refresh_token-","xoxb-"}){
            var value=tag+"sample";
            Check(Safe.Model(value)=="" && Safe.Id("resp_"+value)=="","sensitive prefix "+tag);
        }
        var session=Guid.NewGuid().ToString("N");
        Check(!new Sample("beat",session,Body:"private").Valid(),"control messages carry no payload");
        Check(!new Sample("WS",session,"resp_x","model","response.completed",[null!]).Valid(),"null header rejected");
        foreach(var ws in new[]{true,false}){
            var payload=JsonSerializer.Serialize(new{type="response.completed",response=new{id="resp_x",model="gpt-5.3-codex",
                output_text="DO_NOT_EXPORT",headers=new Dictionary<string,string>{{"OpenAI-Model","gpt-5.3-codex"},{"Set-Cookie","DO_NOT_EXPORT"}}}});
            var message=(ws?"Received message ":"SSE event: ")+payload;
            var record=JsonSerializer.SerializeToUtf8Bytes(new{level="TRACE",target=ws?"tungstenite::protocol":"codex_api::sse::responses",fields=new{message}});
            var decoded=Sample.Decode(record,session);
            Check(decoded is {Headers.Length:1} && decoded.Valid() && !JsonSerializer.Serialize(decoded).Contains("DO_NOT_EXPORT"),
                "metadata-only "+(ws?"WS":"SSE"));
        }
        Console.WriteLine($"PASS {count} portable checks on {RuntimeInformation.OSDescription}");
    }
}
