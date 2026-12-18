// SPDX-License-Identifier: MPL-2.0
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Collections.Concurrent;

namespace Watch;

public sealed class Engine : IDisposable
{
    private sealed class Database(string path,string name)
    {
        public string Path = path;
        public Meter Meter = new(name);
        public long After=-1, Birth;
        public bool Validated;
    }

    private readonly StringComparer pathComparer;
    private readonly Profile profile;
    private readonly Inputs inputs;
    private readonly DateTimeOffset started = DateTimeOffset.UtcNow;
    private readonly Meter roll = new("本地会话");
    private readonly Dictionary<string,TailFile> rollouts;
    private readonly Dictionary<string,Database> dbs = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string,(Meter meter,TailFile file)> texts = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string,byte> dirty;
    private readonly List<FileSystemWatcher> watchers = new();
    private readonly AutoResetEvent wake = new(false);
    private readonly string sessionRoot;
    private readonly Ledger ledger = new();
    private readonly UsageBook usage = new();
    private readonly ConcurrentQueue<Limits> limits=new();
    private readonly ConcurrentQueue<UsageItem[]> fills=new();
    public void UpdateLimits(Limits value){limits.Enqueue(value);Wake();}
    public void Backfill(UsageItem[] items){fills.Enqueue(items);Wake();}
    private readonly TraceJoin trace=new();
    private readonly ConcurrentQueue<Sample> samples=new();
    public void PostSample(Sample sample) {
        if(usageOnly || closed || samples.Count>4096)return;
        samples.Enqueue(sample);
        Wake();
    }
    private long lastCatalog;
    private bool first=true;
    private volatile bool closed, rescan, restartWatch;
    // Scans run on one worker per source. Clear shared bytes before waiting.
    private readonly byte[] scratch=new byte[256*1024];
    private bool scratchUsed;
    private int sessionCount;
    private string dbProblem="";
    private readonly bool monitor;
    public bool Watching => watchers.Count>0;
    public event Action<Evidence>? Alert;
    private readonly bool usageOnly;
    private readonly CancellationToken cancel;
    public static Engine ForUsage(Profile source,bool observe=true,CancellationToken token=default)=>new(source,observe,true,token);
    public Engine(Profile source,bool observe=false,CancellationToken token=default):this(source,observe,false,token){}
    private Engine(Profile source,bool observe,bool onlyUsage,CancellationToken token)
    {
        pathComparer=source.PosixPaths?StringComparer.Ordinal:StringComparer.OrdinalIgnoreCase;
        rollouts=new(pathComparer);
        dirty=new(pathComparer);
        cancel=token;
        usageOnly=onlyUsage;
        profile=source;
        inputs=usageOnly?new Inputs([],[],""):source.Discover();
        monitor=observe;
        sessionRoot=Path.Combine(source.Home,"sessions");
        foreach (var path in inputs.TextLogs)
            texts[path]=(new Meter(path==source.TextLog ? "手选文本日志" : "codex-tui.log"),new TailFile());
        ledger.Alert+=e=>Alert?.Invoke(e);
        if (observe && !usageOnly) Watch();
    }
    private void Watch()
    {
        if (watchers.Count!=0 || !LocalPath.SourceFolder(profile,sessionRoot)) return;
        try {
            var watch=new FileSystemWatcher(sessionRoot,"rollout-*.jsonl") {
                IncludeSubdirectories=true,
                NotifyFilter=NotifyFilters.Size|NotifyFilters.LastWrite|NotifyFilters.FileName,
                InternalBufferSize=32768
            };
            void Mark(object o,FileSystemEventArgs e) {
                if(dirty.Count>=2048)rescan=true;
                else dirty[e.FullPath]=1;
                Wake();
            }
            watch.Changed+=Mark; watch.Created+=Mark; watch.Renamed+=(o,e)=>Mark(o,e);
            watch.Error+=(o,e)=>{restartWatch=true;rescan=true; Wake();};
            try{watch.EnableRaisingEvents=true;watchers.Add(watch);}
            catch{watch.Dispose();throw;}
        } catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) {}
    }
    public void Wake() { if (!closed) try {wake.Set();} catch (ObjectDisposedException){} }
    public void Wait(int ms) { if (wake.WaitOne(ms)) Thread.Sleep(65); }
    public void Dispose()
    {
        closed=true;
        foreach (var w in watchers) w.Dispose();
        wake.Dispose();
    }
    private static string Status(Exception e) => e switch {
        UnauthorizedAccessException => "没有权限",
        FileNotFoundException or DirectoryNotFoundException => "不存在",
        DbIssue db => db.Message, IOException => "暂被占用或读取失败，重试中",
        DllNotFoundException or EntryPointNotFoundException => "系统 SQLite 不可用",
        _ => "格式不支持"
    };
    private static bool Expected(Exception e) => e is UnauthorizedAccessException or IOException or DbIssue
        or DllNotFoundException or EntryPointNotFoundException or ArgumentException or NotSupportedException;
    private void Catalog()
    {
        lastCatalog=Environment.TickCount64;rescan=false;
        if(restartWatch){
            restartWatch=false;
            foreach(var watch in watchers)watch.Dispose();
            watchers.Clear();
        }
        if(monitor)Watch();
        try {
            if(!LocalPath.SourceFolder(profile,sessionRoot))throw new DirectoryNotFoundException();
            var files = new DirectoryInfo(sessionRoot)
                .EnumerateFiles("rollout-*.jsonl",new EnumerationOptions{
                    RecurseSubdirectories=true, IgnoreInaccessible=false,AttributesToSkip=FileAttributes.ReparsePoint})
                .OrderByDescending(f=>{cancel.ThrowIfCancellationRequested();return f.LastWriteTimeUtc;}).Take(160).ToList();
            var keep=files.Select(f=>f.FullName).ToHashSet(pathComparer);
            // Drop old file cursors, not the already counted responses.
            foreach(var old in rollouts.Keys.Where(k=>!keep.Contains(k) && !rollouts[k].Pending).ToArray())
                rollouts.Remove(old);
            foreach(var f in files)if(!rollouts.ContainsKey(f.FullName))rollouts.Add(f.FullName,new TailFile());
            sessionCount=rollouts.Count;
            roll.Problem=files.Count==0 ? "没有记录" : "";
        } catch (Exception e) when (Expected(e)) { roll.Problem=Status(e); }
        if(usageOnly)return;
        dbProblem="";
        foreach(var root in inputs.SqliteRoots) {
            try {
                if(!LocalPath.SourceFolder(profile,root))continue;
                foreach(var file in Directory.EnumerateFiles(root,"logs_*.sqlite",SearchOption.TopDirectoryOnly)
                    .Where(f=>Regex.IsMatch(Path.GetFileName(f),@"^logs_\d+\.sqlite$"))
                    .OrderByDescending(File.GetLastWriteTimeUtc).Take(6)) {
                    dbs.TryAdd(file,new Database(file,$"诊断库 {dbs.Count+1} · {Path.GetFileName(file)}"));
                }
            } catch(DirectoryNotFoundException) {}
            catch(Exception e) when (Expected(e)) { dbProblem=Status(e); }
        }
    }

    private void Take(Evidence ev,Meter m,Tokens? tokens=null)
    {
        ledger.Add(ev);
        usage.Add(ev,tokens);
        trace.Add(ev);
        m.Seen(ev.Label,ev.At);
        if (ev.Response!="") m.Counts["带响应 ID"]=m.Counts.GetValueOrDefault("带响应 ID")+1;
    }
    private bool Candidate(ReadOnlySpan<byte> line)
    {
        var reader=new Utf8JsonReader(line);
        if(!reader.Read() || reader.TokenType!=JsonTokenType.StartObject) return false;
        while(reader.Read() && reader.TokenType==JsonTokenType.PropertyName) {
            bool type=reader.ValueTextEquals("type");
            if (!reader.Read()) return false;
            if (type) {
                if (reader.TokenType!=JsonTokenType.String) return false;
                if (reader.ValueTextEquals("event_msg")) {
                    // token_count supplies only quota data. Never add its cumulative counters.
                    var prefix = line[..Math.Min(220,line.Length)];
                    if(usageOnly)return line.IndexOf("\"token_count\""u8)>=0;
                    if (prefix.IndexOf("\"payload\":{\"type\":\"item_completed\""u8)>=0) return false;
                    return true;
                }
                return reader.ValueTextEquals("session_meta") || (!usageOnly && reader.ValueTextEquals("turn_context")) ||
                    reader.ValueTextEquals("token_usage_record");
            }
            reader.Skip();
        }
        return false;
    }
    private void ReadRollout(string path,TailFile file,ReadOnlyMemory<byte> line,bool initial)
    {
        roll.Rows++;
        try {
            if (line.Span.StartsWith(Encoding.UTF8.Preamble)) line=line[Encoding.UTF8.Preamble.Length..];
            if(!Candidate(line.Span)) return;
            using var doc=JsonDocument.Parse(line);
            var root=doc.RootElement;
            if (root.Str("type")=="session_meta") {
                if (file.Owner==null) {
                    file.Owner=Parsing.Header(root,profile.Id+"/file/"+Safe.Token(path),profile.PosixPaths);
                    if (file.Owner!=null)
                        roll.Seen("会话元数据",DateTimeOffset.TryParse(root.Str("timestamp"),out var t)?t:default);
                }
                return;
            }
            var owner=file.Owner??new Identity(profile.Id+"/file/"+Safe.Token(path),"","","未归属","本地");
            if(root.Str("type")=="event_msg" && root.TryGetProperty("payload",out var msg) &&
                msg.Str("type")=="token_count" && msg.TryGetProperty("rate_limits",out var limits) &&
                Parsing.Object(root) && Parsing.Object(msg) &&
                DateTimeOffset.TryParse(root.Str("timestamp"),out var at)){
                if(at<=DateTimeOffset.UtcNow.AddMinutes(2))usage.Quota(Limits.Parse(limits,at,false));
                return;
            }
            if(usageOnly && root.Str("type")!="token_usage_record")return;
            var result=Parsing.Rollout(root,owner,false);
            if(usageOnly){
                if(result!=null)usage.Add(result with {Replay=first || (initial && result.At<started)},
                    Tokens.Parse(root.GetProperty("payload")));
                return;
            }
            if(result!=null) Take(result with {Replay=first || (initial && result.At<started)},roll,
                result.Kind==Signal.Usage?Tokens.Parse(root.GetProperty("payload")):null);
        } catch(JsonException) { roll.Unsupported++; }
    }
    private void ReadFiles(bool supplement,bool full)
    {
        var paths=new HashSet<string>(pathComparer);
        var changed=new HashSet<string>(pathComparer);
        foreach (var file in dirty.Keys) {
            if (!dirty.TryRemove(file,out _)) continue;
            if (!file.StartsWith(sessionRoot+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase) ||
                !Path.GetFileName(file).StartsWith("rollout-",StringComparison.OrdinalIgnoreCase) ||
                !file.EndsWith(".jsonl",StringComparison.OrdinalIgnoreCase)) continue;
            changed.Add(file);
            if(!rollouts.ContainsKey(file)){rollouts.Add(file,new TailFile());sessionCount++;}
            paths.Add(file);
        }
        if (supplement) paths.UnionWith(rollouts.Keys);
        else paths.UnionWith(rollouts.Where(x=>x.Value.Pending).Select(x=>x.Key));
        if(paths.Count>0) roll.Problem="";
        int recent=0,bad=0;
        var folders=new Dictionary<string,bool>(pathComparer);
        foreach(string path in paths) {
            cancel.ThrowIfCancellationRequested();
            if(closed) break;
            var file=rollouts[path];
            try {
                string dir=Path.GetDirectoryName(path)!;
                if(!folders.TryGetValue(dir,out bool allowed))
                    folders[dir]=allowed=LocalPath.SourceFolder(profile,dir);
                if(!allowed){bad++;roll.Problem="没有权限";continue;}
                var info=new FileInfo(path);
                if((info.Attributes & FileAttributes.ReparsePoint)!=0){
                    if(!info.Exists){rollouts.Remove(path);sessionCount=rollouts.Count;}
                    continue;
                }
                // A notification or a scheduled full scan always revalidates file identity and tail.
                if(!full && !changed.Contains(path) && file.Unchanged(info))continue;
                if(info.LastWriteTimeUtc>roll.Write) roll.Write=info.LastWriteTimeUtc;
                int initial=recent++<6 ? 4*1024*1024 : 512*1024;
                scratchUsed=true;
                roll.Unsupported+=file.Drain(path,initial,(b,h)=>ReadRollout(path,file,b,h),true,scratch,cancel);
                file.LastWriteTicks=info.LastWriteTimeUtc.Ticks;
                if(file.Pending) Wake();
            } catch(FileNotFoundException) { rollouts.Remove(path); sessionCount=rollouts.Count; }
              catch(Exception ex) when (Expected(ex)) { bad++; roll.Problem=Status(ex); }
        }
        if(bad!=0) roll.Problem=Ui.English?$"{Ui.T(roll.Problem)} ({bad} files)":roll.Problem+$"（{bad} 个文件）";
    }

    private void BindAndTake(Evidence item,Meter meter)
    {
        // Never join by timestamps. More than one matching file, DB or supplied text source
        // makes attribution ambiguous. Keep that evidence on its original source lane.
        if (item.Owner.Thread!="" && item.Turn!="" &&
            ((item.Source=="SQLite" && dbs.Count==1) || (item.Source=="TUI" && texts.Count==1 && profile.TextLog==null))) {
            var owners=rollouts.Values.Where(x=>x.Owner?.Thread==item.Owner.Thread).Take(2).ToArray();
            if(owners.Length==1) item=item with {Owner=owners[0].Owner!};
        }
        Take(item,meter);
    }

    private void ReadDb(Database source)
    {
        var m=source.Meter;
        try {
            if(!LocalPath.SourceFolder(profile,Path.GetDirectoryName(source.Path)!)){m.Problem="没有权限";return;}
            var info=new FileInfo(source.Path);
            if(File.GetAttributes(source.Path).HasFlag(FileAttributes.ReparsePoint)) {m.Problem="跳过链接";return;}
            long birth=info.CreationTimeUtc.Ticks;
            using var db=new SqlRead(source.Path);
            if(!source.Validated || source.Birth!=birth) {
                var names=new HashSet<string>();
                db.Query("PRAGMA table_info(logs)",()=>names.Add(db.Text(1)));
                if(!new[]{"id","ts","level","target","thread_id","feedback_log_body"}.All(names.Contains) ||
                    db.Scalar("SELECT count(*) FROM sqlite_master WHERE name='logs' AND type='table'")!=1)
                    throw new DbIssue("格式不支持");
                source.Birth=birth; source.After=-1; source.Validated=true;
            }
            long ceiling=db.Scalar("SELECT coalesce(max(id),0) FROM logs");
            m.Write=info.LastWriteTimeUtc;
            long ts=db.Scalar("SELECT ts FROM logs ORDER BY id DESC LIMIT 1");
            if(ts is >0 and < 253402300800) m.Write=DateTimeOffset.FromUnixTimeSeconds(ts);
            m.Problem="";
            bool initial=source.After<0 || source.After>ceiling;
            if(initial) source.After=db.Scalar("SELECT coalesce((SELECT id FROM logs ORDER BY id DESC LIMIT 1 OFFSET 30000),0)");
            if(source.After==ceiling) return;
            var records=new List<Evidence>();
            long scanned=0;
            long after=source.After;
            string instance=profile.Id+"/db/"+Safe.Token(source.Path);
            // Separate short statements to release each read snapshot promptly.
            do {
                cancel.ThrowIfCancellationRequested();
                long last=after;
                db.Query($"""
                  SELECT id, ts, target, level, thread_id,
                   CASE WHEN target='codex_core::session' AND level IN ('INFO','WARN')
                     AND instr(feedback_log_body,'server reported model ')>0
                     AND length(feedback_log_body)<=16384 THEN feedback_log_body END
                  FROM logs WHERE id>{after} AND id<={ceiling} ORDER BY id LIMIT 1000
                  """,()=>{
                    last=db.Number(0); scanned++;
                    var body=db.Text(5);
                    if(body.Length==0) return;
                    long sec=db.Number(1);
                    if(sec is <1 or >253402300799) return;
                    var at=DateTimeOffset.FromUnixTimeSeconds(sec);
                    var e=Parsing.Diagnostic(instance,db.Text(2),db.Text(3),body,db.Text(4),at,first || initial);
                    if(e!=null) records.Add(e);
                });
                if(last==after) {after=ceiling; break;}
                after=last;
            } while(after<ceiling && scanned<30000 && !closed);
            source.After=after;
            m.Rows+=scanned;
            foreach(var e in records) BindAndTake(e,m);
            if(after<ceiling) Wake();
        } catch(Exception ex) when (Expected(ex)) { m.Problem=Status(ex); }
    }
    private void ReadText(string path,Meter m,TailFile tail)
    {
        try {
            if(!LocalPath.SourceFolder(profile,Path.GetDirectoryName(path)!)){m.Problem="不存在";return;}
            var info=new FileInfo(path);
            if(!info.Exists){m.Problem="不存在";return;}
            if((info.Attributes & FileAttributes.ReparsePoint)!=0){m.Problem="跳过链接";return;}
            m.Write=info.LastWriteTimeUtc;
            scratchUsed=true;
            m.Unsupported+=tail.Drain(path,1024*1024,(line,h)=>{
                m.Rows++;
                if(line.Span.IndexOf("server reported model "u8)<0) return;
                var ev=Parsing.Tui(profile.Id+"/tui/"+Safe.Token(path),Encoding.UTF8.GetString(line.Span),first||h);
                if(ev!=null) BindAndTake(ev,m);
            },false,scratch,cancel);
            m.Problem="";
        } catch(Exception ex) when(Expected(ex)) {m.Problem=Status(ex);}
    }
    private void ClearScratch(){
        if(!scratchUsed)return;
        Array.Clear(scratch);scratchUsed=false;
    }
    private long lastSweep;
    // Local analytics needs no model diagnostics, account probes or stock pipe.
    public Activity ScanUsage(bool force=false)
    {
        if(!usageOnly)throw new InvalidOperationException();
        ReadSessions(force);
        return FinishUsage();
    }
    private Activity FinishUsage()
    {
        while(limits.TryDequeue(out var snapshot))usage.Quota(snapshot);
        while(fills.TryDequeue(out var items)){cancel.ThrowIfCancellationRequested();usage.Merge(items);}
        first=false;
        return usage.Snapshot();
    }
    private void ReadSessions(bool force)
    {
        cancel.ThrowIfCancellationRequested();
        long now=Environment.TickCount64;
        bool full=first || force || rescan || now-lastCatalog>=12000;
        bool supplement=full || !Watching || now-lastSweep>=1350;
        if (full) Catalog();
        try{ReadFiles(supplement,full);}
        finally{ClearScratch();}
        if (supplement) lastSweep=now;
    }
    public View Scan(bool force=true)
    {
        if(usageOnly)throw new InvalidOperationException();
        ReadSessions(force);
        foreach(var db in dbs.Values){cancel.ThrowIfCancellationRequested();ReadDb(db);}
        try{foreach(var t in texts) ReadText(t.Key,t.Value.meter,t.Value.file);}
        finally{ClearScratch();}
        while(samples.TryDequeue(out var sample))trace.Add(sample);
        trace.Flush(e=>{ledger.Add(e);usage.Add(e);});
        var activity=FinishUsage();
        var status=new List<string> {
            profile.Prefix+" · "+Ui.T(profile.Manual?"手选目录":"当前目录配置")+" · "+Ui.T(inputs.Config),
            roll.Describe()+$"  {Ui.T("文件")} {sessionCount}  "+Ui.T(Watching?"通知 + 补扫":"只读扫描")
        };
        if(dbs.Count==0 || dbProblem!="") status.Add(Ui.T("诊断库")+" · "+Ui.T(dbProblem!=""?dbProblem:"不存在"));
        status.AddRange(dbs.Values.Select(db=>db.Meter.Describe()));
        status.AddRange(texts.Values.Select(t=>t.meter.Describe()));
        status.Add(Ui.T("App Server · 未接入桌面事件流"));
        status.Insert(1,trace.Status);
        return ledger.Snapshot(status.ToArray(),profile.Prefix) with {
            Diagnostic=trace.Summary, Connected=trace.Active, Linked=trace.Linked, Headers=trace.Readings(), Usage=activity
        };
    }
}
