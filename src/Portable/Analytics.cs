// SPDX-License-Identifier: MPL-2.0
using System.Globalization;
using System.Text.Json;

namespace Watch;

// Cached input is part of input. Reasoning is part of output. Never sum either twice.
public sealed record Tokens(long Input,long Output,long? Cached,long? Reasoning,long Total)
{
    static long? Value(JsonElement item,string key) =>
        item.TryGetProperty(key,out var n) && n.ValueKind==JsonValueKind.Number && n.TryGetInt64(out long v)
            && v>=0 && v<=1_000_000_000_000L ? v : null;
    public static Tokens? Parse(JsonElement p)
    {
        if(!p.TryGetProperty("usage",out var u) || !Parsing.Object(u))return null;
        if(Value(u,"input_tokens") is not long input || Value(u,"output_tokens") is not long output)return null;
        var cache=Value(u,"cached_input_tokens");
        var reason=Value(u,"reasoning_output_tokens");
        long total=Value(u,"total_tokens")??(input+output);
        if(total!=input+output || cache>input || reason>output)return null;
        return new(input,output,cache,reason,total);
    }
    public static Tokens? Sum(IEnumerable<Tokens> source)
    {
        long input=0,output=0,total=0;long? cache=0,reason=0;
        bool any=false;
        foreach(var t in source){
            any=true;input+=t.Input;output+=t.Output;total+=t.Total;
            cache+=t.Cached;reason+=t.Reasoning;
        }
        return any?new(input,output,cache,reason,total):null;
    }
    public static string Number(long? n)=>n?.ToString("N0",CultureInfo.InvariantCulture)??"—";
}

public sealed record LimitWindow(int Minutes,double Used,DateTimeOffset? Reset)
{
    public bool Expired(DateTimeOffset now)=>Reset is {} r && r<=now;
    public static string Remaining(LimitWindow? w,DateTimeOffset now)=>w==null?Ui.Pick("未提供","N/A"):
        w.Expired(now)?Ui.Pick("待刷新","Refresh"):Math.Clamp(100-w.Used,0,100).ToString("0.#",CultureInfo.InvariantCulture)+"%";
}

public sealed record Limits(DateTimeOffset At,LimitWindow? Five,LimitWindow? Week,bool Live)
{
    public static Limits? Parse(JsonElement data,DateTimeOffset at,bool live)
    {
        if(!Parsing.Object(data))return null;
        if(live) {
            if(data.TryGetProperty("rateLimitsByLimitId",out var buckets) && Parsing.Object(buckets) &&
                buckets.TryGetProperty("codex",out var main))data=main;
            else if(!data.TryGetProperty("rateLimits",out data))return null;
        }
        if(!Parsing.Object(data))return null;
        var id=data.Str(live?"limitId":"limit_id");
        if(id!="" && id!="codex")return null;
        LimitWindow? five=null,week=null;
        foreach(string key in new[]{"primary","secondary"}) {
            if(!data.TryGetProperty(key,out var w)||!Parsing.Object(w) ||
                !w.TryGetProperty(live?"windowDurationMins":"window_minutes",out var m) ||
                m.ValueKind!=JsonValueKind.Number || !m.TryGetInt32(out var mins) || mins is not (300 or 10080) ||
                !w.TryGetProperty(live?"usedPercent":"used_percent",out var u) ||
                u.ValueKind!=JsonValueKind.Number || !u.TryGetDouble(out var used) ||
                !double.IsFinite(used) || used<0)continue;
            DateTimeOffset? reset=null;
            if(w.TryGetProperty(live?"resetsAt":"resets_at",out var r) && r.ValueKind==JsonValueKind.Number &&
               r.TryGetInt64(out long sec) && sec is >0 and <253402300800)reset=DateTimeOffset.FromUnixTimeSeconds(sec);
            if(mins==300)five=new(mins,used,reset);else week=new(mins,used,reset);
        }
        return five==null && week==null?null:new(at,five,week,live);
    }
}

public sealed record UsageItem(Evidence Original,Tokens? Cost,Evidence? Report=null)
{
    public Evidence Evidence=>Report??Original;
    public string Model=>Original.Request.Length==0?Ui.T("未知"):Original.Request;
    public string Project=>Original.Owner.Project.Length>0?Original.Owner.Project:Ui.T("未知项目");
    public string Thread=>Identity.Short(Original.Owner.Thread);
    public string Response=>Original.Response==""?"—":Identity.Short(Original.Response);
    public string Reported=>Evidence.Wire?.Status.StartsWith("标识冲突")==true?Ui.T("标识冲突"):WireFields.Show(Evidence.Server);
    public string Created=>WireFields.Show(Evidence.Wire?.Created??"");
    public string Completed=>WireFields.Show(Evidence.Wire?.Completed??"");
    public string Header=>Evidence.Wire?.HeaderText??"—";
    public string State=>Evidence.Kind==Signal.Usage?Ui.Pick("仅用量","Usage only"):Evidence.Label;
    public string InputCount=>Tokens.Number(Cost?.Input);
    public string CachedCount=>Tokens.Number(Cost?.Cached);
    public string OutputCount=>Tokens.Number(Cost?.Output);
    public string ReasonCount=>Tokens.Number(Cost?.Reasoning);
    public string Amount=>Tokens.Number(Cost?.Total);
    public string Clock=>Original.Clock;
    public string Source=>Evidence.SourceLabel;
    public string Origin=>Original.Epoch;
    public string Role=>Original.Owner.RoleLabel;
    public string Turn=>Original.Scope;
    public string LaneKey {get;}=Original.Lane;
    public bool Matches(string term){
        const StringComparison cmp=StringComparison.OrdinalIgnoreCase;
        return term.Length==0 || Project.Contains(term,cmp) || Original.Owner.Thread.Contains(term,cmp) ||
            Model.Contains(term,cmp) || Original.Response.Contains(term,cmp) || Reported.Contains(term,cmp);
    }
    public string ProjectKey=>Original.Owner.ProjectKey??Project;
}
public sealed record ResetPoint(int Minutes,DateTimeOffset Reset,DateTimeOffset At,double Used,bool Live)
{
    // Reported deadlines often jitter by seconds. Keep an actual sample, never an average.
    public static ResetPoint[] Latest(IEnumerable<ResetPoint> samples){
        var retained=new List<ResetPoint>();
        foreach(var group in samples.GroupBy(x=>x.Minutes)){
            var ordered=group.OrderByDescending(x=>x.Reset);
            ResetPoint? best=null;
            DateTimeOffset anchor=default;
            foreach(var item in ordered){
                if(best==null || anchor-item.Reset>TimeSpan.FromMinutes(10)){
                    if(best!=null)retained.Add(best);
                    best=item;anchor=item.Reset;
                }else if(item.At>best.At)best=item;
            }
            if(best!=null)retained.Add(best);
        }
        return retained.OrderByDescending(x=>x.Reset).Take(256).ToArray();
    }
    public string Window=>Minutes==300?Ui.Pick("5 小时","5 hours"):Ui.Pick("7 天","7 days");
    public string Due=>Reset.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss");
    public string Seen=>At.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss");
    public string Left=>Math.Clamp(100-Used,0,100).ToString("0.##",CultureInfo.InvariantCulture)+"%";
    public string Gap=>(Reset-At).ToString(@"d\.hh\:mm\:ss");
    public string Source=>Live?Ui.Pick("账户查询","Account query"):Ui.Pick("本地记录","Local");
}
public sealed record Activity(UsageItem[] Items,Limits? Quota,int Duplicates,int Skipped,bool Truncated)
{
    public Limits[] Samples {get;init;}=[];
    public ResetPoint[] Resets {get;init;}=[];
    public static readonly Activity Empty=new([],null,0,0,false);
    public static DateTimeOffset Since(int range,DateTimeOffset now)=>range switch {
        0=>new DateTimeOffset(now.LocalDateTime.Date),1=>new DateTimeOffset(now.LocalDateTime.Date.AddDays(-6)),
        4=>new DateTimeOffset(now.LocalDateTime.Date.AddDays(-29)),
        5=>new DateTimeOffset(now.LocalDateTime.Date.AddDays(-89)),
        _=>DateTimeOffset.MinValue
    };
    public static IEnumerable<UsageItem> Filter(IEnumerable<UsageItem> items,int range,DateTimeOffset now,Lane? current,int scope)
    {
        var since=Since(range,now);
        return items.Where(x=>x.Original.At>=since && (range!=2 || !x.Original.Replay) && (scope switch {
            1=>current!=null && x.ProjectKey==(current.Owner.ProjectKey??current.Owner.Project),
            2=>x.LaneKey==current?.Id,
            3=>x.Original.Owner.Role=="主任务",
            _=>true
        }));
    }
}

public sealed class UsageBook
{
    private const int Capacity=50000;
    private readonly Dictionary<string,UsageItem> replies=new(StringComparer.Ordinal);
    private readonly HashSet<string> conflicts=new(StringComparer.Ordinal);
    private readonly Queue<string> conflictOrder=new();
    private readonly Queue<UsageItem> signals=new();
    private int duplicates,skipped;
    private bool truncated;
    private Limits? quota;
    private Activity? cached;
    private UsageItem[]? ordered;
    private readonly List<UsageItem> appended=new();
    private void Reorder(){ordered=null;appended.Clear();}
    private void Append(UsageItem row){
        if(ordered==null)return;
        if(appended.Count>=256)Reorder();
        else appended.Add(row);
    }
    readonly Queue<Limits> samples=new();
    Limits[]? sampleSnapshot;
    readonly Dictionary<(int,DateTimeOffset),ResetPoint> windows=new();
    public void Quota(Limits? sample)
    {
        if(sample==null)return;
        samples.Enqueue(sample);
        if(samples.Count>50000)samples.Dequeue();
        sampleSnapshot=null;cached=null;
        foreach(var window in new[]{sample.Five,sample.Week}){
            if(window?.Reset is not {} end || sample.At>=end ||
                end-sample.At>TimeSpan.FromMinutes(window.Minutes+2))continue;
            var key=(window.Minutes,end);
            if(windows.TryGetValue(key,out var prior) && prior.At>=sample.At)continue;
            windows[key]=new(window.Minutes,end,sample.At,window.Used,sample.Live);
            if(windows.Count>2048){
                var compact=ResetPoint.Latest(windows.Values);
                windows.Clear();
                foreach(var row in compact)windows[(row.Minutes,row.Reset)]=row;
            }
            cached=null;
        }
        // Replace the snapshot as a whole. Never mix two different account windows.
        if(sample!=null && (quota==null || sample.At>quota.At)){quota=sample;cached=null;}
    }
    public void Add(Evidence e,Tokens? count=null)
    {
        if(e.Kind==Signal.Usage){
            if(e.Response=="" || e.Turn=="" || e.Owner.Thread==""){skipped++;cached=null;return;}
            if(conflicts.Contains(e.Response)){duplicates++;cached=null;return;}
            if(replies.TryGetValue(e.Response,out var existing)){
                duplicates++;cached=null;
                if(Conflict(existing,new(e,count))){
                    replies.Remove(e.Response);conflicts.Add(e.Response);skipped++;Reorder();
                    conflictOrder.Enqueue(e.Response);
                    if(conflictOrder.Count>Capacity){conflicts.Remove(conflictOrder.Dequeue());truncated=true;}
                }else if(existing.Cost==null && count!=null){
                    replies[e.Response]=existing with {Cost=count};Reorder();
                }
                return;
            }
            if(count==null)skipped++;
            var added=new UsageItem(e,count);
            replies[e.Response]=added;Append(added);
            if(replies.Count>Capacity) {
                truncated=true;Reorder();
                foreach(var old in replies.OrderBy(p=>p.Value.Original.At).Take(1000).Select(p=>p.Key).ToArray())
                    replies.Remove(old);
            }
        } else if(e.Kind==Signal.Wire && replies.TryGetValue(e.Response,out var entry) &&
            entry.Original.Lane==e.Lane && entry.Original.Turn==e.Turn) {
            replies[e.Response]=entry with{Report=e};Reorder();
        } else if(e.Kind is Signal.Route or Signal.Different or Signal.Match or Signal.Context) {
            var signal=new UsageItem(e,null);signals.Enqueue(signal);Append(signal);
            if(signals.Count>3000){signals.Dequeue();truncated=true;Reorder();}
        } else return;
        cached=null;
    }
    internal static bool Conflict(UsageItem x,UsageItem y)=>
        x.LaneKey!=y.LaneKey || x.Original.Turn!=y.Original.Turn ||
        (x.Cost!=null && y.Cost!=null && x.Cost!=y.Cost) ||
        (x.Original.Request!="" && y.Original.Request!="" && x.Original.Request!=y.Original.Request);
    public void Merge(UsageItem[] history){
        foreach(var row in history)
            if(!replies.TryGetValue(row.Original.Response,out var known) || Conflict(known,row) || known.Cost==null)
                Add(row.Original,row.Cost);
            else if(known.Original.Replay && !row.Original.Replay){
                replies[row.Original.Response]=known with{Original=known.Original with{Replay=false}};
                cached=null;Reorder();
            }
    }
    public Activity Snapshot()
    {
        if(cached!=null)return cached;
        if(ordered==null)ordered=replies.Values.Concat(signals).OrderByDescending(x=>x.Original.At).ToArray();
        else if(appended.Count!=0){
            // Merge a small batch in timestamp order. Prior published arrays stay immutable.
            var next=new UsageItem[ordered.Length+appended.Count];
            int cursor=0,write=0;
            foreach(var row in appended.OrderByDescending(x=>x.Original.At)){
                int lo=cursor,hi=ordered.Length;
                while(lo<hi){
                    int mid=lo+(hi-lo)/2;
                    if(ordered[mid].Original.At>=row.Original.At)lo=mid+1;else hi=mid;
                }
                Array.Copy(ordered,cursor,next,write,lo-cursor);
                write+=lo-cursor;cursor=lo;
                next[write++]=row;
            }
            Array.Copy(ordered,cursor,next,write,ordered.Length-cursor);
            ordered=next;appended.Clear();
        }
        return cached=new(ordered,quota,duplicates,skipped,truncated){Resets=ResetPoint.Latest(windows.Values),Samples=sampleSnapshot??=samples.ToArray()};
    }
}
