// SPDX-License-Identifier: MPL-2.0
using System.Text.Json;

namespace Watch;

// No arbitrary header keys, log messages or payload data cross the local pipe.
public sealed record ModelHeader(string Event,string Path,string Name,string Value)
{
    public bool Valid() => (Path is "headers" or "response.headers") &&
        (Name is "openai-model" or "x-openai-model") && Value is {Length:>0} &&
        Safe.Model(Value)==Value && Event==Sample.EventName(Event);
}

public sealed record Sample(string Kind,string Run,string Response="",string Body="",
                            string Event="",ModelHeader[]? Headers=null,int Dropped=0)
{
    public bool Valid() => Guid.TryParseExact(Run,"N",out _) && Dropped>=0 &&
        ((Kind is "connected" or "closed" or "beat" or "incomplete" &&
          Response=="" && Body=="" && Event=="" && Headers is null or {Length:0}) ||
         (Kind is "WS" or "SSE" && Event!="" && Safe.Id(Response)==Response && Safe.Model(Body)==Body &&
          EventName(Event)==Event && Headers is {Length:<=8} && Headers.All(h=>h!=null && h.Valid() && h.Event==Event)));

    // Unknown protocol event names are collapsed to a constant, never exported verbatim.
    public static string EventName(string type) => type switch {
        "response.created" or "response.completed" or "response.in_progress" or "response.failed" or
        "response.incomplete" or "response.cancelled" or "response.queued" or "response.metadata" or
        "codex.response.metadata" or "response.output_item.done" or "response.output_item.added" or
        "response.output_text.delta" or "response.output_text.done" or "error" or "codex.rate_limits" => type,
        _ => "other"
    };

    private static void ReadHeaders(JsonElement parent,string path,string type,List<ModelHeader> found)
    {
        if(parent.ValueKind!=JsonValueKind.Object || !parent.TryGetProperty("headers",out var headers)
            || headers.ValueKind!=JsonValueKind.Object)return;
        foreach(var prop in headers.EnumerateObject()) {
            if(!prop.Name.Equals("openai-model",StringComparison.OrdinalIgnoreCase) &&
               !prop.Name.Equals("x-openai-model",StringComparison.OrdinalIgnoreCase)) continue;
            void Read(JsonElement value) {
                if(value.ValueKind!=JsonValueKind.String)return;
                if(value.GetRawText().Length>800)return;
                var model=Safe.Model(value.GetString()?.Trim());
                if(model=="")return;
                var mark=new ModelHeader(type,path,prop.Name.ToLowerInvariant(),model);
                if(!found.Contains(mark))found.Add(mark);
            }
            if(prop.Value.ValueKind==JsonValueKind.Array) {
                foreach(var v in prop.Value.EnumerateArray()) {
                    Read(v);
                    if(found.Count>8) return;
                }
            } else Read(prop.Value);
            if(found.Count>8)return;
        }
    }

    public static Sample? Decode(ReadOnlyMemory<byte> line,string run)
    {
        try {
            if(line.Length>4194304)return new("incomplete",run);
            // Skip ordinary token deltas before allocating the decoded inner JSON.
            var bytes=line.Span;
            if(bytes.IndexOf("headers"u8)<0 && bytes.IndexOf("response.metadata"u8)<0 &&
               bytes.IndexOf("response.created"u8)<0 && bytes.IndexOf("response.completed"u8)<0)return null;
            using var outer=JsonDocument.Parse(line);
            var record=outer.RootElement;
            if (!Parsing.Object(record) || record.Str("level")!="TRACE" ||
                !record.TryGetProperty("fields",out var fields) || !Parsing.Object(fields))return null;
            string target=record.Str("target"), sub=fields.Str("log.target");
            if(target=="log")target=sub;
            else if(sub!="" && sub!=target)return null;
            var wire=target switch {
                "tungstenite::protocol"=>"WS","codex_api::sse::responses"=>"SSE",_=>""
            };
            if(wire=="")return null;
            var prefix=wire=="WS"?"Received message ":"SSE event: ";
            string msg=fields.Str("message");
            if(!msg.StartsWith(prefix,StringComparison.Ordinal))return null;
            using var inner=JsonDocument.Parse(msg.AsMemory(prefix.Length));
            var root=inner.RootElement;
            if(!Parsing.Object(root))return null;
            string rawType=root.Str("type");
            if(!rawType.StartsWith("response.",StringComparison.Ordinal) &&
               !rawType.StartsWith("codex.",StringComparison.Ordinal) && rawType!="error")return null;
            var type=EventName(rawType);
            bool boundary=type is "response.created" or "response.completed";
            bool metadata=type is "codex.response.metadata" or "response.metadata";
            if(root.TryGetProperty("response",out var obj) && obj.ValueKind!=JsonValueKind.Null && !Parsing.Object(obj))
                return new("incomplete",run);
            List<ModelHeader> headers=[];
            ReadHeaders(root,"headers",type,headers);
            ReadHeaders(obj,"response.headers",type,headers);
            if(headers.Count>8)return new("incomplete",run);
            if(!boundary && !metadata && headers.Count==0)return null;
            string nested=obj.Str("id"), outerId=root.Str("response_id");
            string rid=nested!=""?nested:outerId;
            if((nested!="" && outerId!="" && nested!=outerId) || Safe.Id(rid)!=rid)
                rid=""; // no guessing from sequence numbers, timestamps or the last active lane
            if(rid=="" && boundary && headers.Count==0)return new("incomplete",run);
            return new(wire,run,rid,boundary?Safe.Model(obj.Str("model")):"",type,headers.ToArray());
        } catch (Exception e) when(e is JsonException or InvalidOperationException or ArgumentException){return new("incomplete",run);}
    }
}

public sealed record HeaderReading(string Time,string Wire,string Response,string Event,string Path,string Name,
                                   string Value,string Assignment,string Project,string Thread);

public sealed class TraceJoin
{
    private sealed class Pair {
        public Sample? Begin,End;
        public List<ModelHeader> Headers = new();
        public bool Emitted,Dirty;
        public DateTimeOffset Seen;
        public string Wire="";
    }
    private sealed record Arrival(DateTimeOffset At,string Transport,string Response,ModelHeader Header);
    private readonly Queue<Arrival> recent=new();
    private readonly Dictionary<string,Evidence> usage=new();
    private readonly Dictionary<string,Pair> frames=new();
    private readonly HashSet<string> conflicts=new();
    private readonly Queue<string> usageOrder=new(),frameOrder=new();
    private long dropped;
    internal int ActiveRuns=>alive.Count;
    private void ForgetConflict(string response){
        if(!frames.ContainsKey(response) && !usage.ContainsKey(response))conflicts.Remove(response);
    }
    private readonly Dictionary<string,string> runs=new();
    private readonly Dictionary<string,long> alive=new();
    private readonly Dictionary<string,int> skipped=new();
    public int Linked {get;private set;}
    public int Events {get;private set;}
    public int Metadata {get;private set;}
    public int HeaderEvents {get;private set;}
    public int NoId {get;private set;}
    public int Pending => frames.Values.Count(p=>!p.Emitted);
    public bool Active=>alive.Values.Any(t=>Environment.TickCount64-t<16000);
    public int Incomplete {get;private set;}
    public string Summary => Ui.English ? $"{(Active?"Connected":"Offline")} · {Linked} linked · {Pending} pending · {HeaderEvents} with headers" : $"{(Active?"诊断已连接":"诊断未连接")} · 已关联 {Linked} · 未归属 {Pending} · 含模型头 {HeaderEvents} 条";
    public string Status => Ui.English ? Summary+$"\n{Events} events, {Metadata} metadata. {NoId} header events have no reliable ID.\nLost or partial {Incomplete+dropped}, conflicts {conflicts.Count}. Pending includes warmups and missing usage." : Summary+$"\n本次接收 {Events} 条候选事件，含 {Metadata} 条 metadata。模型头事件中 {NoId} 条无可靠响应 ID，已单列。"+
        $"\n丢失或不完整 {Incomplete+dropped}，冲突 {conflicts.Count}。未归属包括预热及尚无对应响应 ID 的事件。";
    public HeaderReading[] Readings()=>recent.Reverse().Select(r=>{
        usage.TryGetValue(r.Response,out var owner);
        bool conflict=conflicts.Contains(r.Response);
        if(conflict)owner=null;
        string assignment=r.Response.Length==0?"缺少可靠 ID":conflict?"归属冲突":owner==null?"等待关联":"已关联";
        return new HeaderReading(r.At.ToLocalTime().ToString("MM-dd HH:mm:ss"),r.Transport,
            r.Response==""?Ui.T("未知"):Identity.Short(r.Response),r.Header.Event,r.Header.Path,
            r.Header.Name,r.Header.Value,Ui.T(assignment),owner?.Owner.Project??"—",
            owner==null?"—":Identity.Short(owner.Owner.Thread));
    }).ToArray();
    public void Add(Evidence e)
    {
        if(e.Kind!=Signal.Usage || e.Response=="" || e.Owner.Thread=="" || e.Turn=="")return;
        if(usage.TryGetValue(e.Response,out var prev) && (prev.Lane!=e.Lane || prev.Turn!=e.Turn)) {
            conflicts.Add(e.Response);return;
        }
        if(prev==null)usageOrder.Enqueue(e.Response);
        usage[e.Response]=e;
        if(usageOrder.Count>8192){
            var old=usageOrder.Dequeue();
            usage.Remove(old);ForgetConflict(old);
        }
    }
    public void Add(Sample s)
    {
        if(!s.Valid())return;
        var previous=skipped.GetValueOrDefault(s.Run);
        dropped+=Math.Max(0,s.Dropped-previous);
        if(s.Kind=="closed"){
            alive.Remove(s.Run);skipped.Remove(s.Run);return;
        }
        alive[s.Run]=Environment.TickCount64;
        skipped[s.Run]=Math.Max(previous,s.Dropped);
        if(alive.Count>256){
            var oldest=alive.MinBy(pair=>pair.Value).Key;
            alive.Remove(oldest);skipped.Remove(oldest);
        }
        if(s.Kind=="incomplete"){Incomplete++;return;}
        if(s.Kind is not ("WS" or "SSE"))return;
        Events++;
        if(s.Event is "codex.response.metadata" or "response.metadata")Metadata++;
        var now=DateTimeOffset.UtcNow;
        var marks=s.Headers!;
        if(marks.Length>0) {
            HeaderEvents++;
            if(s.Response=="")NoId++;
            foreach(var h in marks) {
                recent.Enqueue(new(now,s.Kind,s.Response,h));
                if(recent.Count>100)recent.Dequeue();
            }
        }
        bool boundary=s.Event is "response.created" or "response.completed";
        if(s.Response=="" || (!boundary && marks.Length==0))return;
        if(runs.TryGetValue(s.Response,out string? session) && session!=s.Run) {
            conflicts.Add(s.Response);return;
        }
        runs[s.Response]=s.Run;
        if(!frames.TryGetValue(s.Response,out var pair)){
            frames[s.Response]=pair=new(){Wire=s.Kind};
            frameOrder.Enqueue(s.Response);
        }
        if(pair.Wire!=s.Kind){conflicts.Add(s.Response);return;}
        if(boundary) {
            ref Sample? slot=ref (s.Event=="response.completed"?ref pair.End:ref pair.Begin);
            if(slot!=null && slot.Body!=s.Body){conflicts.Add(s.Response);return;}
            if(slot==null) {slot=s;pair.Dirty=true;}
        }
        foreach(var h in marks) {
            if(pair.Headers.Contains(h))continue;
            if(pair.Headers.Count>=32) {Incomplete++;break;}
            pair.Headers.Add(h);
            pair.Dirty=true;
        }
        if(pair.Dirty)pair.Seen=now;
        if(frameOrder.Count>2048){
            var old=frameOrder.Dequeue();
            frames.Remove(old);runs.Remove(old);ForgetConflict(old);
        }
    }
    public void Flush(Action<Evidence> publish)
    {
        if(alive.Count>0){
            long now=Environment.TickCount64;
            foreach(var (run,last) in alive){
                if(now-last>60000){alive.Remove(run);skipped.Remove(run);}
            }
        }
        foreach(var (id,pair) in frames) {
            if(!pair.Dirty || conflicts.Contains(id) || !usage.TryGetValue(id,out var entry))continue;
            var a=pair.Begin; var b=pair.End;
            if((a==null || b==null) && pair.Headers.Count==0 && (DateTimeOffset.UtcNow-pair.Seen).TotalSeconds<10)continue;
            var headers=pair.Headers.ToArray();
            var tags=headers.Select(h=>h.Value).Concat([a?.Body??"",b?.Body??""])
                .Where(s=>s!="").Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            var name=tags.FirstOrDefault()??"";
            var status=tags.Length>1 ? "标识冲突" : name=="" ? "未见模型字段" :
                entry.Request=="" ? "缺请求标识" : name.Equals(entry.Request,StringComparison.OrdinalIgnoreCase) ? "标识一致" : "标识不同";
            if(a==null || b==null) status+=" · 事件不完整";
            var fields=new WireFields(a?.Body??"",b?.Body??"",headers,status,pair.Emitted);
            publish(entry with {Kind=Signal.Wire, Source=pair.Wire+" 诊断",At=pair.Seen,
                Server=name,Replay=false,Paired=true,Wire=fields});
            if(!pair.Emitted)Linked++;
            pair.Emitted=true;pair.Dirty=false;
        }
    }
}
public sealed record WireFields(string Created,string Completed,ModelHeader[] Headers,string Status,bool Revision=false)
{
    public string DisplayStatus=>string.Join(" · ",Status.Split(" · ").Select(Ui.T));
    public string HeaderText=>Headers.Length==0?Ui.T("未观测到"):string.Join(" / ",Headers.Select(h=>h.Value).Distinct());
    public string Description => Ui.English?$"Created {Show(Created)} | Completed {Show(Completed)} | Headers {HeaderText}":$"创建 {Show(Created)}  |  完成 {Show(Completed)}  |  事件头 {HeaderText}";
    public static string Show(string value)=>value.Length==0?Ui.T("未知"):value;
}
