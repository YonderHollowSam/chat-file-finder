// SPDX-License-Identifier: MPL-2.0
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using Watch;

namespace CodexLaunch;

internal static class ConversationFiles
{
    // Only destinations from assistant messages / completed file changes are candidates.
    // No execution, no evaluation of commands and no automatic launch.
    // Desktop deliverables may use a directive instead of a Markdown link.
    internal static readonly Regex Citation=new(
        """:codex-file-citation\{[^{}\r\n]{0,1024}?(?<=\{|\s)path\s*=\s*"(?<citation>[^"\r\n]{1,4096})"[^{}\r\n]{0,1024}\}""",
        RegexOptions.CultureInvariant,TimeSpan.FromMilliseconds(120));
    static readonly Regex Parts=new(
        @"\[[^\]\r\n]{0,300}\]\((?<link>(?:[^()\r\n]|\([^()\r\n]{0,512}\))+)\)" +
        @"|\x60(?<code>[^\x60\r\n]{1,2048})\x60" +
        @"|(?<absolute>(?:file:///|/)?[a-zA-Z]:[\\/][^\r\n<>""|*?，。；！\x60]{1,2048}?\.[a-zA-Z0-9_]{1,12})(?=$|[\s,;。，“”）)\]#：。！])",
        RegexOptions.CultureInvariant,TimeSpan.FromMilliseconds(120));
    static readonly Regex Suffix=new(@"(?:#L\d+(?:C\d+)?(?:-L?\d+)?|:\d+(?::\d+)?)$",RegexOptions.IgnoreCase);
    static string Trim(string s)=>s.Trim().Trim('"','\'','<','>','\x60');
    static bool Under(string dir,string path) =>path.StartsWith(
        Path.EndsInDirectorySeparator(dir)?dir:dir+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase);
    static string? Dest(string name,string project,bool explicitLink)
    {
        name=Trim(name);
        if(name.Length is 0 or >4096 || name.IndexOfAny(['\n','\r','\0','*','?','|'])>=0)return null;
        name=Suffix.Replace(name,"");
        if(name.StartsWith("file://",StringComparison.OrdinalIgnoreCase)) {
            if(!Uri.TryCreate(name,UriKind.Absolute,out var uri)||uri.IsUnc||uri.Host!=""||!uri.IsFile)return null;
            name=uri.LocalPath;
        }
        if(name.StartsWith('/') && Conversation.Local(name[1..]))name=name[1..];
        if(Conversation.Local(name))return name;
        if(name.Contains(':') || Path.IsPathRooted(name) || !Conversation.Local(project))return null;
        if(name.Contains('%'))name=Uri.UnescapeDataString(name);
        if(name.Contains(':') || Path.IsPathRooted(name) || name.IndexOfAny(Path.GetInvalidPathChars())>=0)return null;
        if(!explicitLink && !Path.HasExtension(name) && name.IndexOfAny(['\\','/'])<0)return null;
        if(name.Contains('%') && Uri.UnescapeDataString(name)!=name)return null;
        var path=Path.GetFullPath(name,project);
        return Under(project,path)?path:null;
    }
    internal static DateTimeOffset ModifiedAt(string file){
        try{return File.GetLastWriteTimeUtc(file);}
        catch(Exception e)when(e is IOException or UnauthorizedAccessException){return default;}
    }
    public static ScanResult Read(Conversation chat,bool all,CancellationToken token,
        bool recentOnly=false,IProgress<int>? progress=null,string? focus=null,Action<string,DateTimeOffset>? observed=null,string? onlyTurn=null)
    {
        token.ThrowIfCancellationRequested();
        int recent=(recentOnly?4:16)*1024*1024;
        var hits=new Dictionary<string,FileHit>(StringComparer.OrdinalIgnoreCase);
        var absent=new Dictionary<string,FileHit>(StringComparer.OrdinalIgnoreCase);
        var missing=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var names=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var seen=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        int skipped=0;
        bool partial=false;
        void Candidate(string value,string type,DateTimeOffset when)
        {
            token.ThrowIfCancellationRequested();
            try {
                string? path=Dest(value,chat.Project,type=="回复链接");
                if(path==null)return;
                var filename=Trim(value);
                if(type is not ("文件变动" or "回复链接") && !filename.Contains(':') && filename.IndexOfAny(['\\','/'])<0 &&
                   Path.HasExtension(filename) && filename.IndexOfAny(Path.GetInvalidFileNameChars())<0) {
                    // Plain text and code spans are ambiguous. An explicit relative link targets the project.
                    if(names.Count<1000)names.Add(Path.GetFileName(path));else partial=true;
                    return;
                }
                if(focus!=null){
                    string test=Path.GetFullPath(path);
                    if(!test.Equals(focus,StringComparison.OrdinalIgnoreCase) &&
                       (!path.Contains('%') || !Path.GetFullPath(Uri.UnescapeDataString(path)).Equals(focus,StringComparison.OrdinalIgnoreCase)))return;
                    if(string.Equals(DirectOpen.Resolve(path).File,focus,StringComparison.OrdinalIgnoreCase))observed?.Invoke(type,when);
                    return;
                }
                if(seen.TryGetValue(path,out var resolved)) {
                    if(absent.TryGetValue(path,out var lost)&&lost.Time<when)
                        absent[path]=lost with{Time=when,Source=type};
                    if(hits.TryGetValue(resolved,out var old) && old.Time<=when)
                        hits[resolved]=old with{Time=when,Source=type};
                    return;
                }
                var r=DirectOpen.Resolve(path);
                seen[path]=r.File??path;
                if(r.File==null) {
                    missing.Add(path);
                    // Only explicit local file references can be offered for recovery.
                    if(Conversation.Local(path) && !path[2..].Contains(':') &&
                        new DriveInfo(path[..1]).DriveType!=DriveType.Network) {
                        var clean=Path.GetFullPath(Uri.UnescapeDataString(path));
                        if(Conversation.Local(clean) && !clean[2..].Contains(':') &&
                           Path.HasExtension(clean) && !LocalPath.ExistingDirectory(clean) &&
                           clean.IndexOfAny(Path.GetInvalidPathChars())<0)
                            absent[path]=new(clean,type,when,false){Missing=true};
                    }
                    return;
                }
                if(!hits.TryGetValue(r.File,out var previous) || previous.Time<=when)
                    hits[r.File]=new FileHit(r.File,type,when,r.Ready){IsDirectory=r.IsDirectory,Modified=ModifiedAt(r.File)};
            }catch(Exception e)when(e is ArgumentException or IOException or NotSupportedException or UnauthorizedAccessException){skipped++;}
        }
        void Extract(string message,DateTimeOffset when)
        {
            if(message.Length==0)return;
            try {
                foreach(Match m in Citation.Matches(message))
                    Candidate(m.Groups["citation"].Value,"回复链接",when);
                foreach(Match m in Parts.Matches(message)) {
                    token.ThrowIfCancellationRequested();
                    if(m.Groups["link"].Success)Candidate(m.Groups["link"].Value,"回复链接",when);
                    else if(m.Groups["code"].Success)Candidate(m.Groups["code"].Value,"回复路径",when);
                    else Candidate(m.Groups["absolute"].Value,"回复路径",when);
                }
                foreach(var line in message.Split('\n')) {
                    string x=line.Trim().TrimStart('-','*','•',' ').TrimEnd('。','，');
                    if(x.Length<=4096 && Conversation.Local(Trim(x)) && !Path.HasExtension(x)){
                        Candidate(x,"回复路径",when);
                        continue;
                    }
                    if(x.Length is <3 or >200 || !Path.HasExtension(x) || x.IndexOfAny(Path.GetInvalidFileNameChars())>=0)continue;
                    if(DirectOpen.Supported(x))Candidate(x,"回复文件名",when);
                }
            }catch(RegexMatchTimeoutException){skipped++;}
        }
        void Change(JsonElement change,string name,DateTimeOffset when){
            if(change.ValueKind!=JsonValueKind.Object || change.Str("type")=="delete" ||
               change.Str("kind")=="delete")return;
            var moved=change.Str("move_path");
            Candidate(moved.Length>0?moved:name,"文件变动",when);
        }
        void Changes(JsonElement data,DateTimeOffset when){
            if(!data.TryGetProperty("changes",out var changes))return;
            if(changes.ValueKind==JsonValueKind.Object)
                foreach(var pair in changes.EnumerateObject())Change(pair.Value,pair.Name,when);
            else if(changes.ValueKind==JsonValueKind.Array)
                foreach(var change in changes.EnumerateArray()){
                    if(change.TryGetProperty("kind",out var kind) && kind.ValueKind==JsonValueKind.Object)
                        Change(kind,change.Str("path"),when);
                    else Change(change,change.Str("path"),when);
                }
        }
        string? currentTurn=null;
        void Row(ReadOnlyMemory<byte> line)
        {
            var head=line.Span;
            if(head.IndexOf("\"response_item\""u8)<0 && head.IndexOf("\"event_msg\""u8)<0)return;
            if(onlyTurn==null && head.IndexOf("\"message\""u8)<0 && head.IndexOf("\"task_complete\""u8)<0 &&
               head.IndexOf("\"item_completed\""u8)<0 && head.IndexOf("\"agent_message\""u8)<0 &&
               head.IndexOf("\"patch_apply_end\""u8)<0)return;
            try {
                using var json=JsonDocument.Parse(line);
                var d=json.RootElement;
                if(!d.TryGetProperty("payload",out var p)||p.ValueKind!=JsonValueKind.Object)return;
                DateTimeOffset.TryParse(d.Str("timestamp"),out var when);
                if(p.Str("thread_id") is {Length:>0} thread && thread!=chat.Id)return;
                var type=d.Str("type");
                if(onlyTurn!=null){
                    var turn=p.Str("turn_id");
                    if(type=="event_msg" && p.Str("type")=="task_started"){currentTurn=turn;return;}
                    bool match=turn.Length>0?turn==onlyTurn:currentTurn==onlyTurn;
                    if(type=="event_msg" && p.Str("type") is "task_complete" or "turn_aborted" or "turn_failed")currentTurn=null;
                    if(!match)return;
                }
                if(type=="event_msg" && p.Str("type")=="patch_apply_end" &&
                    p.TryGetProperty("success",out var success) && success.ValueKind==JsonValueKind.True)
                    Changes(p,when);
                if(type=="event_msg" && p.Str("type")=="task_complete")Extract(p.Str("last_agent_message"),when);
                if(type=="event_msg" && p.Str("type")=="agent_message")Extract(p.Str("message"),when);
                if(type=="event_msg" && p.Str("type")=="item_completed") {
                    if(!p.TryGetProperty("item",out var item)||item.ValueKind!=JsonValueKind.Object)return;
                    if(item.Str("type")=="FileChange" && item.Str("status")=="completed")Changes(item,when);
                    if(item.Str("type")!="AgentMessage")return;
                    p=item;
                } else if(type!="response_item" || p.Str("type")!="message" || p.Str("role")!="assistant")return;
                if(p.TryGetProperty("content",out var contents)&&contents.ValueKind==JsonValueKind.Array)
                    foreach(var part in contents.EnumerateArray())Extract(part.Str("text"),when);
            }catch(Exception ex) when(ex is JsonException or InvalidOperationException or ArgumentException){skipped++;}
        }
        using var file=chat.OpenVerified();
        long size=file.Length;
        var buffer=new LineBuffer((all?8:2)*1024*1024);
        if(!all && size>recent) {
            partial=true;file.Position=size-recent-1;
            buffer.Reset(file.ReadByte()!='\n');
        }
        byte[] block=new byte[65536];
        int previous=-1;
        while(file.Position<size) {
            token.ThrowIfCancellationRequested();
            int n=file.Read(block,0,(int)Math.Min(block.Length,size-file.Position));
            if(n==0){partial=true;break;}
            buffer.FeedBlock(block.AsMemory(0,n),Row);
            int percent=(int)(file.Position*100/size);
            if(percent!=previous)progress?.Report(previous=percent);
        }
        buffer.Finish(Row);
        if(names.Count!=0 && !recentOnly) {
            var matches=Search(chat.Project,names,null,token,automatic:true);
            skipped+=matches.Skipped;
            partial|=matches.Partial;
            foreach(var x in matches.Hits)hits.TryAdd(x.FullPath,x);
            names.ExceptWith(matches.Hits.Select(x=>x.Filename));
            missing.UnionWith(names);
        }
        FileHit Bind(FileHit f)=>f with{ChatId=chat.Id,ChatName=chat.Name,Project=chat.Project};
        return new(hits.Values.Select(Bind).OrderByDescending(x=>x.Time).ThenBy(x=>x.IsDirectory).ThenByDescending(x=>x.Modified).ThenBy(x=>x.Filename).ToArray(),partial,missing.Count,skipped+buffer.Dropped){
            Missing=absent.Values.Select(Bind).DistinctBy(x=>x.FullPath,StringComparer.OrdinalIgnoreCase).OrderByDescending(x=>x.Time).ToArray()
        };
    }
    public static ScanResult RecentFiles(IEnumerable<Conversation> chats,string project,CancellationToken token,IProgress<int>? progress=null){
        var scope=chats.Where(c=>string.Equals(c.Project,project,StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(c=>c.Updated).Take(12).ToArray();
        return Collect(scope,false,0,token,progress);
    }

    public static ScanResult History(Profile profile,bool archives,CancellationToken token,IProgress<int>? progress=null){
        var records=Conversation.History(profile,archives,token,out int skipped);
        return Collect(records,true,skipped,token,progress);
    }

    // One sequential reader. Never expand bare names by recursively searching every project.
    internal static ScanResult Collect(IReadOnlyList<Conversation> scope,bool all,int skipped,CancellationToken token,IProgress<int>? progress,Func<Conversation,ScanResult>? reader=null){
        int done=0,previous=-1,readCount=0;
        bool partial=false;
        var hits=new Dictionary<string,FileHit>(StringComparer.OrdinalIgnoreCase);
        foreach(var chat in scope) {
            token.ThrowIfCancellationRequested();
            try{
                var read=reader==null?Read(chat,all,token,true):reader(chat);
                readCount++;
                skipped+=read.Skipped;
                partial|=read.Partial;
                foreach(var hit in read.Hits){
                    token.ThrowIfCancellationRequested();
                    string key=chat.Project+"\0"+hit.FullPath;
                    if(!hits.TryGetValue(key,out var found)||hit.Time>found.Time)hits[key]=hit;
                }
            }catch(Exception e)when(e is IOException or UnauthorizedAccessException or JsonException or
                KeyNotFoundException or InvalidOperationException or ArgumentException){skipped++;}
            int percent=++done*100/scope.Count;
            if(percent!=previous)progress?.Report(previous=percent);
        }
        token.ThrowIfCancellationRequested();
        return new(hits.Values.OrderByDescending(f=>f.Time).ThenBy(f=>f.IsDirectory)
            .ThenByDescending(f=>f.Modified).ToArray(),partial,0,skipped){
                Sessions=readCount,
                Projects=scope.Select(c=>c.Project).Distinct(StringComparer.OrdinalIgnoreCase)
                    .Order(StringComparer.OrdinalIgnoreCase).ToArray()
            };
    }
    public static ScanResult Recover(string project,FileHit old,CancellationToken token){
        token.ThrowIfCancellationRequested();
        var result=Search(project,new(StringComparer.OrdinalIgnoreCase){old.Filename},null,token);
        return result with{Hits=result.Hits.Select(x=>x with{Source="找回候选"}).ToArray()};
    }
    public static ScanResult Search(string project,HashSet<string>? names,string? term,CancellationToken token,bool automatic=false)
    {
        token.ThrowIfCancellationRequested();
        var result=new List<FileHit>();
        if(!LocalPath.DrivePath(project))return new([],true,0,0);
        project=Path.TrimEndingDirectorySeparator(Path.GetFullPath(project));
        if(!LocalPath.DirectoryAllowed(project) ||
           Path.GetPathRoot(project)==project || new DriveInfo(project[..1]).DriveType==DriveType.Network ||
           File.GetAttributes(project).HasFlag(FileAttributes.ReparsePoint))return new([],true,0,0);
        var options=new EnumerationOptions {IgnoreInaccessible=false,AttributesToSkip=FileAttributes.ReparsePoint|FileAttributes.Hidden|FileAttributes.System};
        var terms=FileQuery.Terms(term??"");
        var todo=new Stack<string>();todo.Push(project);
        int skipped=0,scanned=0;
        while(todo.TryPop(out var dir)){
            token.ThrowIfCancellationRequested();
            if(!LocalPath.DirectoryAllowed(dir)){skipped++;continue;}
            try {
                foreach(var entry in new DirectoryInfo(dir).EnumerateFileSystemInfos("*",options)){
                    token.ThrowIfCancellationRequested();
                    if(automatic && ++scanned>50000)return new(result.ToArray(),true,0,skipped);
                    var path=entry.FullName;
                    bool folder=entry is DirectoryInfo;
                    if(folder){
                        if(entry.Name.ToLowerInvariant() is ".git" or "node_modules" or ".venv" or "__pycache__")continue;
                        todo.Push(path);
                    }
                    if(names!=null ? folder || !names.Contains(entry.Name) :
                       terms.Length==0 || !FileQuery.Matches(Path.GetRelativePath(project,path),terms))continue;
                    var item=DirectOpen.Resolve(path);
                    if(item.File==null || item.IsDirectory!=folder){skipped++;continue;}
                    result.Add(new(item.File,names==null?"项目搜索":"同名候选",default,item.Ready){
                        IsDirectory=folder,Modified=ModifiedAt(item.File),Project=project});
                }
            }catch(Exception e)when(e is IOException or UnauthorizedAccessException){skipped++;}
        }
        return new(result.OrderByDescending(x=>x.Modified).ToArray(),skipped!=0,0,skipped);
    }
}
