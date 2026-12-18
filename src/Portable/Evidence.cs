// SPDX-License-Identifier: MPL-2.0
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Watch;

public enum Signal { Start, Context, Usage, Match, Different, Route, End, Abort, Wire }

public sealed record Identity(string Instance, string Thread, string Project, string Role, string Client,string? ProjectKey=null)
{
    public static string Short(string id) => id.Length > 8 ? id[^8..] : id;
    public string ClientLabel=>Ui.T(Client);
    public string RoleLabel=>Ui.T(Role);
    public string Caption => $"{ClientLabel}  ·  {(Project.Length > 0 ? Project : Ui.T("未知项目"))}  ·  {RoleLabel}  ·  {(Thread.Length > 0 ? Short(Thread) : Ui.T("未归属"))}";
}

public sealed record Evidence(Identity Owner, string Turn, DateTimeOffset At, Signal Kind,
    string Source, string Request = "", string Server = "", string Effort = "",
    string Response = "", string Reason = "", bool Replay = false, bool Paired = false, WireFields? Wire=null)
{
    public bool HasModel => Request != "" || Server != "";
    public bool Confirmed => Kind == Signal.Route;
    public string Lane => Owner.Instance + "|" + Owner.Thread + (Turn == "" ? "|thread-only" : "|turns");
    public string Scope => Owner.Thread == "" ? Ui.T("未归属") : Turn == "" ? Ui.T("仅线程") :
        Turn.StartsWith("local-") ? Ui.T("进程内")+" " + Turn[6..] : Identity.Short(Turn);
    public string Label => Kind switch {
        Signal.Wire => Wire!.DisplayStatus,
        Signal.Context => Ui.T("轮次设置"), Signal.Usage => Ui.T("采样用量"), Signal.Match => Ui.T("报告一致"),
        Signal.Different => Ui.T("标识不同"), Signal.Route => Ui.T("明确改道"), Signal.Start => Ui.T("开始"),
        Signal.End => Ui.T("结束"), _ => Ui.T("中断")
    };
    public string Verdict => Kind switch {
        Signal.Wire => Wire!.DisplayStatus+Ui.Pick("，未取得明确改道通知"," · No reroute notice"),
        Signal.Route => Ui.Pick($"Codex 报告改道，{Request} → {Server}",$"Rerouted: {Request} → {Server}"),
        Signal.Different => Ui.T("模型标识不同，未见改道通知"),
        Signal.Match => Ui.T("本次报告一致"),
        _ when Request.Length != 0 => Ui.T("只有请求记录，路由未知"),
        _ => Ui.T("尚未观测到模型信息")
    };
    public string SourceLabel=>Source.Replace(" 诊断"," "+Ui.T("诊断"));
    public string Clock => At.ToLocalTime().ToString("MM-dd HH:mm:ss");
    public string Epoch => Replay ? Ui.T("历史") : Ui.T("实时");
    public string ReportNote => Kind switch {
        Signal.Wire => Wire!.Description,
        Signal.Match => Paired ? Ui.T("同一响应 ID 核对") : Ui.T("由一致日志推得请求名"),
        Signal.Route => Ui.T("原因枚举")+" " + (Reason.Length == 0 ? Ui.T("未知") : Reason),
        Signal.Usage => Ui.T("用量模型不代表服务端报告"),
        _ => ""
    };
}

public sealed record Lane(string Id, Identity Owner, string Turn, Evidence Best, DateTimeOffset Last,
    string Effort, bool Replay, bool Finished, int Reports, int Changes)
{
    public string Caption => $"{Owner.Caption}  ·  {(Turn == "" ? Ui.T("仅线程") : Best.Scope)}";
    public string Status => Finished ? Ui.T("已结束") : Replay ? Ui.T("历史") : Ui.T("最近活动");
    public string ThreadShort=>Owner.Thread=="" ? Ui.T("未归属") : Identity.Short(Owner.Thread);
    public string RequestLabel=>WireFields.Show(Best.Request);
    public string ServerLabel=>Best.Wire?.Status.StartsWith("标识冲突")==true?Ui.T("标识冲突"):WireFields.Show(Best.Server);
    public string Activity=>Last.ToLocalTime().ToString("MM-dd HH:mm:ss");
}

public sealed record View(Lane[] Lanes, Evidence[] Recent, string[] Sources, string Environment,
                          long Total, long Live, DateTimeOffset Scan, int Reports, int Routes,
                          string Diagnostic="",bool Connected=false,int Linked=0,HeaderReading[]? Headers=null,
                          Activity? Usage=null);

public sealed class Ledger
{
    private sealed class State(Evidence item)
    {
        public Evidence Best = item;
        public Evidence Latest = item;
        public DateTimeOffset First = item.At;
        public string Effort = "";
        public bool Ended;
        public int Reports, Routes;
        public void Apply(Evidence e)
        {
            if (e.At >= Latest.At) Latest = e;
            if (e.At < First) First = e.At;
            if (e.Effort != "") Effort = e.Effort;
            if (e.Kind is Signal.End or Signal.Abort) Ended = true;
            if (e.Server != "" && e.Wire?.Revision!=true) Reports++;
            if (e.Confirmed) Routes++;
            static int Rank(Evidence e) => e.Kind switch {
                Signal.Route => 8,
                Signal.Wire when e.Wire!.Headers.Length>0 &&
                    (e.Wire.Status.StartsWith("标识不同") || e.Wire.Status.StartsWith("标识冲突"))=>7,
                Signal.Different => 6,
                Signal.Wire when e.Wire!.Status.StartsWith("标识不同") || e.Wire.Status.StartsWith("标识冲突")=>5,
                Signal.Wire when e.Server!="" => 4, Signal.Match => 3, Signal.Wire => 3,
                _ when e.Request != "" => 2, _ => 1
            };
            if (Rank(e) > Rank(Best) || (Rank(e) == Rank(Best) && e.At >= Best.At)) Best = e;
        }
        public Lane Row() => new(Latest.Lane, Latest.Owner, Latest.Turn, Best, Latest.At,
                                Effort, Latest.Replay, Ended, Reports, Routes);
    }

    private readonly Dictionary<(string lane,string turn),State> turns = new();
    private readonly List<Evidence> recent = new();
    private readonly HashSet<string> notices = new();
    private readonly Queue<string> noticeOrder=new();
    private readonly HashSet<(string lane,string turn,string response)> responses=new();
    private readonly Queue<(string lane,string turn,string response)> responseOrder=new();
    private Lane[]? laneSnapshot;
    private Evidence[]? recentSnapshot;
    private readonly Dictionary<(string lane,string turn,string response),string> namedRequests = new();
    public int Reports { get; private set; }
    public int Routes { get; private set; }
    public long Total { get; private set; }
    public long Live { get; private set; }
    public event Action<Evidence>? Alert;
    public void Add(Evidence e)
    {
        if(e.Confirmed){
            string keyText=string.Join("|",e.Lane,e.Turn,e.Response,e.Request,e.Server,e.Reason);
            if(!notices.Add(keyText))return;
            noticeOrder.Enqueue(keyText);
            if(noticeOrder.Count>8192)notices.Remove(noticeOrder.Dequeue());
        }
        var correlation=(e.Lane,e.Turn,e.Response);
        if(e.Kind==Signal.Usage && e.Response!=""){
            if(!responses.Add(correlation))return;
            responseOrder.Enqueue(correlation);
            if(responseOrder.Count>50000){
                var old=responseOrder.Dequeue();
                responses.Remove(old);namedRequests.Remove(old);
            }
        }
        laneSnapshot=null;recentSnapshot=null;
        if (e.Turn!="" && e.Owner.Thread!="" && e.Response!="") {
            if (e.Kind==Signal.Usage && e.Request!="") {
                namedRequests[correlation]=e.Request;
                if (turns.TryGetValue((e.Lane,e.Turn),out var previous) &&
                    previous.Best.Response==e.Response) previous.Best=Pair(previous.Best,e.Request);
                for (int n=0;n<recent.Count;n++) {
                    var prior=recent[n];
                    if (prior.Response==e.Response && prior.Turn==e.Turn && prior.Lane==e.Lane)
                        recent[n]=Pair(prior,e.Request);
                }
            } else if (namedRequests.TryGetValue(correlation,out var independent)) e=Pair(e,independent);
        }
        Total++;
        if (!e.Replay) Live++;
        if (e.Server != "" && e.Wire?.Revision!=true) Reports++;
        if (e.Confirmed) Routes++;
        // Thread-only messages have no common turn key and cannot corroborate one another.
        var key = (correlation.Lane, e.Turn=="" ? "unbound-"+Total : e.Turn);
        if (!turns.TryGetValue(key,out var state)) turns[key] = state = new(e);
        state.Apply(e);
        if (turns.Count > 4096)
            foreach (var old in turns.OrderBy(p=>p.Value.Latest.At).Take(512).ToList()) turns.Remove(old.Key);
        int i = recent.FindIndex(r=>r.At <= e.At);
        recent.Insert(i < 0 ? recent.Count : i,e);
        if (recent.Count > 100) recent.RemoveAt(100);
        if (e.Confirmed && !e.Replay) Alert?.Invoke(e);
    }
    private static Evidence Pair(Evidence report,string request) =>
        report.Kind==Signal.Match && report.Server.Equals(request,StringComparison.OrdinalIgnoreCase)
        ? report with {Request=request,Paired=true} : report;

    public View Snapshot(string[] sources, string environment)
    {
        // A delayed result of an older turn must not restore its report on a newer one.
        if(laneSnapshot==null){
            var latest=new Dictionary<string,State>(StringComparer.Ordinal);
            foreach(var (key,state) in turns){
                if(!latest.TryGetValue(key.lane,out var prior) || state.First>prior.First ||
                    (state.First==prior.First && state.Latest.At>prior.Latest.At))latest[key.lane]=state;
            }
            laneSnapshot=latest.Values.OrderByDescending(t=>t.Latest.At).Select(t=>t.Row()).ToArray();
        }
        return new(laneSnapshot,recentSnapshot??=recent.ToArray(),sources,environment,Total,Live,DateTimeOffset.Now,Reports,Routes);
    }

    public static string Export(View view)
    {
        byte[] salt = RandomNumberGenerator.GetBytes(32);
        string Hash(string value) => value == "" ? "" :
            Convert.ToHexString(HMACSHA256.HashData(salt, Encoding.UTF8.GetBytes(value)))[..12];
        // Unknown aliases are still comparable within one report, never between reports.
        string Model(string raw){
            if(string.IsNullOrEmpty(raw))return "";
            var safe=Safe.ExportModel(raw);
            return safe=="[hidden]"?"alias-"+Hash(raw):safe;
        }
        static string Source(string value)=>value switch {
            "SQLite" or "TUI" or "App Server" or "CLI JSONL" or "WS 诊断" or "SSE 诊断" or
            "WS" or "SSE" or "turn_context" or "token_usage_record" or "event_msg"=>value,
            _=>"other"
        };
        var events = view.Recent.Select(e => new {
            time = e.At.ToUniversalTime(), live = !e.Replay, type = e.Kind.ToString(),
            source = Source(e.Source), instance = Hash(e.Owner.Instance), thread = Hash(e.Owner.Thread),
            turn = Hash(e.Turn), response = Hash(e.Response),
            requested = Model(e.Request), reported = Model(e.Server),
            inferred = e.Kind == Signal.Match && !e.Paired,
            wire=e.Wire==null?null:new {
                created=Model(e.Wire.Created),completed=Model(e.Wire.Completed),
                headers=e.Wire.Headers.Where(h=>h is not null && h.Valid()).Select(h=>new {h.Event,h.Path,h.Name,value=Model(h.Value)}),
                revision=e.Wire.Revision
            }
        });
        return JsonSerializer.Serialize(events,new JsonSerializerOptions{WriteIndented=true});
    }
}

public static class Safe
{
    static readonly Regex ModelToken = new(@"\A[A-Za-z0-9][A-Za-z0-9_.:+/-]{0,127}\z",RegexOptions.CultureInvariant);
    static readonly Regex IdToken = new(@"\A[a-zA-Z0-9_.:-]{1,160}\z");
    static readonly Regex Secret = new(
        @"(?:^|[^a-z0-9])(?:sk-|sess-|gh[pousr]_|github_pat_|bearer|api[_-]?key|secret|(?:access[_-]?|refresh[_-]?)?token[-_]|xox[baprs]-|eyJ[a-zA-Z0-9_-]{6,}\.)",
        RegexOptions.CultureInvariant|RegexOptions.IgnoreCase|RegexOptions.NonBacktracking);
    static readonly Regex Opaque = new(@"[a-zA-Z0-9]{40,}",RegexOptions.CultureInvariant|RegexOptions.NonBacktracking);
    static readonly Regex PublicModel = new(
        @"\A(?:gpt-[0-9]+(?:\.[0-9]+)?|gpt-4o|o[0-9]+|codex)(?:-(?:codex|mini|nano|pro|max|high|low|medium|latest|spark|preview|[0-9]{2,4}))*\z",
        RegexOptions.CultureInvariant|RegexOptions.NonBacktracking);
    public static string Id(string? text) => text is {Length:>0 and <=160} && IdToken.IsMatch(text) &&
        !Secret.IsMatch(text) && (text.StartsWith("resp_",StringComparison.Ordinal) || !Opaque.IsMatch(text)) ? text : "";
    public static string Model(string? text) => text is {Length:>0 and <=128} && ModelToken.IsMatch(text) &&
        !text.Contains("..",StringComparison.Ordinal) && !text.Contains(":/",StringComparison.Ordinal) &&
        !Secret.IsMatch(text) && !Opaque.IsMatch(text) ? text : "";
    public static string ExportModel(string name) => Model(name)==name && PublicModel.IsMatch(name)?name:"[hidden]";
    public static string Project(string cwd,bool posix=false)
    {
        string last = posix ? cwd.TrimEnd('/').Split('/').Last() : cwd.TrimEnd('/','\\').Split('/','\\').LastOrDefault() ?? "";
        if (last.Length > 50) last = last[..48] + "…";
        return Secret.IsMatch(last) || Opaque.IsMatch(last) || last.Any(char.IsControl) ? "" : last;
    }
    public static string Str(this JsonElement e,string field) => e.ValueKind == JsonValueKind.Object &&
        e.TryGetProperty(field,out var s) && s.ValueKind == JsonValueKind.String ? s.GetString() ?? "" : "";
    public static string Token(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)))[..18];
}
