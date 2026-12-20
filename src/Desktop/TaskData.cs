// SPDX-License-Identifier: MPL-2.0
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.Json;
using System.Threading;
using Watch;
namespace CodexLaunch;

internal sealed record JobRow(Conversation Chat,string Turn,DateTimeOffset? Start,DateTimeOffset At,string State,long? Total){
    public string Key=>Chat.Id+"/"+Turn;
    public string Project=>Safe.Project(Chat.Project);
    public string Name=>Chat.DisplayName+" · "+Identity.Short(Turn);
    public string Clock=>At.ToLocalTime().ToString("MM-dd HH:mm:ss");
    public string Amount=>Tokens.Number(Total);
    public string Status=>Ui.T(State is "进行中" or "有活动" && DateTimeOffset.Now-At>TimeSpan.FromMinutes(5)?"暂无新事件":State);
    public string Duration=>Start is {} s && At>=s?(At-s).ToString(@"d\.hh\:mm\:ss"):"—";
}
internal sealed class TaskReader {
    sealed record Cache(long Size,DateTime Modified,JobRow[] Items);
    readonly Dictionary<string,Cache> cache=new(StringComparer.OrdinalIgnoreCase);
    internal int Skipped {get;private set;}
    DateTimeOffset discoverAfter;
    Conversation[] catalog=[];
    int unavailable;
    internal JobRow[] Scan(Profile profile,LibraryState state,CancellationToken token,bool force=false){
        if(force || DateTimeOffset.UtcNow>=discoverAfter){
            catalog=Conversation.History(profile,false,token,out unavailable).ToArray();
            discoverAfter=DateTimeOffset.UtcNow.AddSeconds(24);
        }
        var chats=catalog.Where(x=>!state.Blocks(x.Project)).Take(80).ToArray();
        Skipped=unavailable;
        var active=chats.Select(c=>c.Rollout).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach(var path in cache.Keys.Where(k=>!active.Contains(k)).ToList())cache.Remove(path);
        var rows=new List<JobRow>();
        foreach(var chat in chats){
            token.ThrowIfCancellationRequested();
            try{
                var info=new FileInfo(chat.Rollout);
                long size=info.Length;var changed=info.LastWriteTimeUtc;
                if(!LocalPath.DirectoryAllowed(info.DirectoryName) || (info.Attributes & FileAttributes.ReparsePoint)!=0){Skipped++;continue;}
                if(force || !cache.TryGetValue(chat.Rollout,out var value)||value.Size!=size||value.Modified!=changed)
                    cache[chat.Rollout]=value=new(size,changed,Read(chat,token));
                rows.AddRange(value.Items);
            }catch(Exception ex)when(ex is IOException or JsonException or UnauthorizedAccessException or InvalidOperationException or KeyNotFoundException){Skipped++;}
        }
        return rows.OrderByDescending(x=>x.At).DistinctBy(x=>x.Key).ToArray();
    }
    internal static JobRow[] Read(Conversation chat,CancellationToken token){
        using var file=chat.OpenVerified();
        long end=file.Length;
        var lines=new LineBuffer(2*1024*1024);
        if(end>4194304){file.Position=end-4194305;lines.Reset(file.ReadByte()!='\n');}
        var jobs=new Dictionary<string,JobRow>();
        var counted=new HashSet<string>();
        void Row(ReadOnlyMemory<byte> line){
            var span=line.Span;
            if(span.IndexOf("\"event_msg\""u8)<0 && span.IndexOf("\"token_usage_record\""u8)<0)return;
            try{
                using var doc=JsonDocument.Parse(line);
                var d=doc.RootElement;
                if(!DateTimeOffset.TryParse(d.Str("timestamp"),out var at)||!d.TryGetProperty("payload",out var p))return;
                if(p.Str("thread_id") is {Length:>0} thread && thread!=chat.Id)return;
                string id=p.Str("turn_id");
                if(id.Length is 0 or >128 || id.Any(char.IsControl))return;
                string kind=d.Str("type")=="event_msg"?p.Str("type"):d.Str("type");
                jobs.TryGetValue(id,out var old);
                if(old!=null && old.State is "已完成" or "已中止" or "失败")return;
                string? status=kind switch{
                    "task_started"=>"进行中","task_complete"=>"已完成","turn_aborted"=>"已中止","turn_failed"=>"失败",
                    "item_completed" or "token_usage_record"=>old?.State??"有活动",_=>null};
                if(status==null)return;
                long? total=old?.Total;
                if(kind=="token_usage_record" && p.Str("response_id") is {Length:>0} response && Tokens.Parse(p) is {} cost && counted.Add(id+"/"+response))
                    total=(total??0)+cost.Total;
                jobs[id]=new(chat,id,kind=="task_started"?at:old?.Start,at,status,total);
            }catch(JsonException){}
        }
        var buffer=new byte[65536];
        while(file.Position<end){
            token.ThrowIfCancellationRequested();
            int n=file.Read(buffer,0,(int)Math.Min(buffer.Length,end-file.Position));
            if(n<=0)break;
            lines.FeedBlock(buffer.AsMemory(0,n),Row);
        }
        return jobs.Values.OrderByDescending(x=>x.At).Take(4).ToArray();
    }
}
internal sealed class ResetPlanner {
    readonly Dictionary<(int Minutes,int Hours),DateTimeOffset> sent=new();
    internal static TimeSpan? Delay(int mode,Limits? data,DateTimeOffset now){
        if(mode is 1 or 2 or 3)return TimeSpan.FromMinutes(mode==1?15:mode==2?30:60);
        if(mode!=4)return null;
        var remaining=new[]{data?.Five,data?.Week}.Where(x=>x?.Reset>now)
            .Select(x=>x!.Reset!.Value-now).DefaultIfEmpty(TimeSpan.MaxValue).Min();
        if(remaining>TimeSpan.FromHours(1))return null;
        return TimeSpan.FromMinutes(remaining<=TimeSpan.FromMinutes(10)?2:10);
    }
    internal IEnumerable<string> Due(Limits? data,DateTimeOffset now){
        if(data==null || data.At>now)return Array.Empty<string>();
        var messages=new List<string>();
        foreach(var w in new[]{data.Five,data.Week}){
            if(w?.Reset is not {} reset || reset<=now || reset-data.At>TimeSpan.FromMinutes(w.Minutes+2))continue;
            double hours=(reset-now).TotalHours;
            int threshold=hours<=1?1:hours<=6 && w.Minutes==10080?6:hours<=24 && w.Minutes==10080?24:0;
            if(threshold==0)continue;
            if(sent.TryGetValue((w.Minutes,threshold),out var prior) && Math.Abs((prior-reset).TotalMinutes)<=10)continue;
            foreach(int h in new[]{24,6,1}.Where(h=>h>=threshold))sent[(w.Minutes,h)]=reset;
            var window=w.Minutes==300?"5h":"7d";
            var balance=LimitWindow.Remaining(w,now);
            string time=data.At.ToLocalTime().ToString("MM-dd HH:mm");
            messages.Add(Ui.Pick($"{window} · {threshold} 小时内计划重置 · {time} 采样剩余 {balance}",
                $"{window} resets within {threshold}h · {balance} left at {time}"));
        }
        return messages;
    }
}

internal sealed class CompletionGate {
    readonly HashSet<string> sent=new();
    readonly DateTimeOffset since;
    internal CompletionGate(DateTimeOffset since)=>this.since=since;
    internal int Observe(IEnumerable<JobRow> jobs)=>jobs.Count(x=>x.State=="已完成" && x.At>=since &&
        x.At<=DateTimeOffset.Now.AddSeconds(5) && sent.Add(x.Key));
}
internal sealed record Deliverable(string Path,string Source,long Length,DateTime Modified){
    public string Name=>System.IO.Path.GetFileName(Path);
    public string Evidence=>Ui.T(Source);
    public string Size=>Length.ToString("N0");
    public string Where=>Path;
    public bool Checked {get;set;}
    internal static Deliverable? Inspect(string path,string source,LibraryState state){
        try{
            var name=System.IO.Path.GetFileName(path).ToLowerInvariant();
            if(state.Blocks(path)||!PreviewData.SafeFile(path)||name.StartsWith("~$")||
                new[]{"auth","secret","password","credential","private_key","apikey","api_key","token","cookie","rollout-","id_rsa","id_ed25519",".env","session.json","config.toml","appsettings","credentials","secrets","settings.bin","index.bin"}
                .Any(name.Contains))return null;
            var ext=System.IO.Path.GetExtension(name);
            if(ext is ".pem" or ".key" or ".pfx" or ".p12" or ".kdbx" or ".sqlite" or ".db" or ".lnk" or ".exe" or ".bat" or ".cmd" or ".ps1" or ".url" or ".jsonl" or ".log" or ".dll" or ".com" or ".msi" or ".docm" or ".xlsm" or ".pptm")return null;
            if(DirectOpen.Resolve(path) is not {IsDirectory:false,File:{} full} || !string.Equals(path,full,StringComparison.OrdinalIgnoreCase))return null;
            var info=new FileInfo(full);
            return new(full,source,info.Length,info.LastWriteTimeUtc);
        }catch{return null;}
    }
    internal static void Pack(Deliverable[] selected,string output,LibraryState state,CancellationToken token){
        if(selected.Length is 0 or >500 || selected.Sum(x=>x.Length)>2147483648L ||
            !LocalPath.DrivePath(output) || !LocalPath.DirectoryAllowed(System.IO.Path.GetDirectoryName(output)) ||
            !output.EndsWith(".zip",StringComparison.OrdinalIgnoreCase) || File.Exists(output))throw new IOException();
        var temp=output+"."+Guid.NewGuid().ToString("N")+".tmp";
        bool created=false;
        try{
            using(var stream=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
                created=true;
                using var zip=new ZipArchive(stream,ZipArchiveMode.Create);
                var names=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach(var item in selected){
                    token.ThrowIfCancellationRequested();
                    var fresh=Inspect(item.Path,item.Source,state);
                    if(fresh==null || fresh.Modified!=item.Modified || fresh.Length!=item.Length)throw new IOException();
                    using var input=new FileStream(item.Path,FileMode.Open,FileAccess.Read,FileShare.Read);
                    if(input.Length!=item.Length || File.GetLastWriteTimeUtc(item.Path)!=item.Modified)throw new IOException();
                    string name=item.Name;
                    for(int i=2;!names.Add(name);i++)name=System.IO.Path.GetFileNameWithoutExtension(item.Name)+$" ({i})"+System.IO.Path.GetExtension(item.Name);
                    var entry=zip.CreateEntry(name,CompressionLevel.Fastest);
                    entry.LastWriteTime=new DateTimeOffset(2000,1,1,0,0,0,TimeSpan.Zero);
                    using var dest=entry.Open();var bytes=new byte[81920];
                    int n;
                    while((n=input.Read(bytes))>0){token.ThrowIfCancellationRequested();dest.Write(bytes,0,n);}
                }
            }
            token.ThrowIfCancellationRequested();
            File.Move(temp,output,false);created=false;
        }finally{if(created)File.Delete(temp);}
    }
}
