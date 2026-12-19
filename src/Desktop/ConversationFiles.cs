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
    static string? Dest(string name,string project)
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
        if(name.Contains(':') || Path.IsPathRooted(name) || !Path.HasExtension(name))return null;
        var path=Path.GetFullPath(name,project);
        return Under(project,path)?path:null;
    }
    public static ScanResult Read(Conversation chat,bool all,CancellationToken token,
        bool recentOnly=false,IProgress<int>? progress=null)
    {
        token.ThrowIfCancellationRequested();
        int recent=(recentOnly?4:16)*1024*1024;
        var hits=new Dictionary<string,FileHit>(StringComparer.OrdinalIgnoreCase);
        var absent=new Dictionary<string,FileHit>(StringComparer.OrdinalIgnoreCase);
        var missing=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var names=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int skipped=0;
        bool partial=false;
        void Candidate(string value,string type,DateTimeOffset when)
        {
            token.ThrowIfCancellationRequested();
            try {
                string? path=Dest(value,chat.Project);
                if(path==null)return;
                var filename=Trim(value);
                if(type!="文件变动" && !filename.Contains(':') && filename.IndexOfAny(['\\','/'])<0 &&
                   Path.HasExtension(filename) && filename.IndexOfAny(Path.GetInvalidFileNameChars())<0) {
                    // A bare name isn't an exact reference, even if it exists at the root.
                    if(names.Count<1000)names.Add(Path.GetFileName(path));else partial=true;
                    return;
                }
                if(seen.Count>=10000 && !seen.Contains(path)){partial=true;return;}
                if(!seen.Add(path)) {
                    if(absent.TryGetValue(path,out var lost)&&lost.Time<when)
                        absent[path]=lost with{Time=when,Source=type};
                    if(hits.TryGetValue(path,out var old) && old.Time<=when)
                        hits[path]=old with{Time=when,Source=type};
                    return;
                }
                var r=DirectOpen.Resolve(path);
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
                DateTimeOffset modified=default;
                if(!r.IsDirectory){
                    try{modified=File.GetLastWriteTimeUtc(r.File);}
                    catch(Exception e)when(e is IOException or UnauthorizedAccessException){ /* Keep the reference. */ }
                }
                hits[r.File]=new FileHit(r.File,type,when,r.Ready){IsDirectory=r.IsDirectory,Modified=modified};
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
        void Row(ReadOnlyMemory<byte> line)
        {
            var head=line.Span;
            if(head.IndexOf("\"response_item\""u8)<0 && head.IndexOf("\"event_msg\""u8)<0)return;
            if(head.IndexOf("\"message\""u8)<0 && head.IndexOf("\"task_complete\""u8)<0 &&
               head.IndexOf("\"item_completed\""u8)<0 && head.IndexOf("\"agent_message\""u8)<0)return;
            try {
                using var json=JsonDocument.Parse(line);
                var d=json.RootElement;
                if(!d.TryGetProperty("payload",out var p)||p.ValueKind!=JsonValueKind.Object)return;
                DateTimeOffset.TryParse(d.Str("timestamp"),out var when);
                if(p.Str("thread_id") is {Length:>0} thread && thread!=chat.Id)return;
                var type=d.Str("type");
                if(type=="event_msg" && p.Str("type")=="task_complete")Extract(p.Str("last_agent_message"),when);
                if(type=="event_msg" && p.Str("type")=="agent_message")Extract(p.Str("message"),when);
                if(type=="event_msg" && p.Str("type")=="item_completed") {
                    if(!p.TryGetProperty("item",out var item)||item.ValueKind!=JsonValueKind.Object)return;
                    if(item.Str("type")=="FileChange" && item.Str("status")=="completed" &&
                       item.TryGetProperty("changes",out var changes) && changes.ValueKind==JsonValueKind.Object) {
                        foreach(var change in changes.EnumerateObject()){
                            if(change.Value.Str("type")=="delete")continue;
                            string moved=change.Value.Str("move_path");
                            Candidate(moved.Length>0?moved:change.Name,"文件变动",when);
                        }
                    }
                    if(item.Str("type")!="AgentMessage")return;
                    p=item;
                } else if(type!="response_item" || p.Str("type")!="message" || p.Str("role")!="assistant")return;
                if(p.TryGetProperty("content",out var contents)&&contents.ValueKind==JsonValueKind.Array)
                    foreach(var part in contents.EnumerateArray())Extract(part.Str("text"),when);
            }catch(Exception ex) when(ex is JsonException or InvalidOperationException or ArgumentException){skipped++;}
        }
        using var file=chat.OpenVerified();
        long size=file.Length;
        var buffer=new LineBuffer(2*1024*1024);
        if(!all && size>recent) {
            partial=true;file.Position=size-recent-1;
            buffer.Reset(file.ReadByte()!='\n');
        }
        byte[] block=new byte[65536];
        int previous=-1;
        while(file.Position<size) {
            token.ThrowIfCancellationRequested();
            int n=file.Read(block,0,(int)Math.Min(block.Length,size-file.Position));
            if(n==0)break;
            buffer.FeedBlock(block.AsMemory(0,n),Row);
            int percent=(int)(file.Position*100/size);
            if(percent!=previous)progress?.Report(previous=percent);
        }
        buffer.Finish(Row);
        if(names.Count!=0 && !recentOnly) {
            var matches=Search(chat.Project,names,null,token);
            partial|=matches.Partial;
            foreach(var x in matches.Hits)hits.TryAdd(x.FullPath,x);
            names.ExceptWith(matches.Hits.Select(x=>x.Filename));
            missing.UnionWith(names);
        }
        FileHit Bind(FileHit f)=>f with{ChatId=chat.Id,ChatName=chat.Name};
        return new(hits.Values.Select(Bind).OrderByDescending(x=>x.Time).ThenBy(x=>x.IsDirectory).ThenByDescending(x=>x.Modified).ThenBy(x=>x.Filename).ToArray(),partial,missing.Count,skipped+buffer.Dropped){
            Missing=absent.Values.Select(Bind).DistinctBy(x=>x.FullPath,StringComparer.OrdinalIgnoreCase).OrderByDescending(x=>x.Time).ToArray()
        };
    }
    public static ScanResult RecentFiles(IEnumerable<Conversation> chats,string project,CancellationToken token,IProgress<int>? progress=null){
        var scope=chats.Where(c=>string.Equals(c.Project,project,StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(c=>c.Updated).Take(12).ToArray();
        int skipped=0,done=0;
        bool partial=false;
        List<FileHit> files=[];
        foreach(var c in scope) {
            token.ThrowIfCancellationRequested();
            try{
                var read=Read(c,false,token,true);
                skipped+=read.Skipped;
                partial|=read.Partial;
                files.AddRange(read.Hits.Where(f=>f.Time!=default && f.Source is "文件变动" or "回复链接" or "回复路径"));
            }catch(Exception e)when(e is IOException or UnauthorizedAccessException or JsonException or KeyNotFoundException){skipped++;}
            progress?.Report(++done*100/scope.Length);
        }
        var sorted=files.OrderByDescending(f=>f.Time).ThenBy(f=>f.IsDirectory).ThenByDescending(f=>f.Modified).DistinctBy(f=>f.FullPath,StringComparer.OrdinalIgnoreCase).Take(301).ToArray();
        return new(sorted.Take(300).ToArray(),partial||sorted.Length>300,0,skipped);
    }
    public static ScanResult Recover(string project,FileHit old,CancellationToken token){
        token.ThrowIfCancellationRequested();
        var result=Search(project,new(StringComparer.OrdinalIgnoreCase){old.Filename},null,token);
        return result with{Hits=result.Hits.Select(x=>x with{Source="找回候选"}).ToArray()};
    }
    public static ScanResult Search(string project,HashSet<string>? names,string? term,CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var result=new List<FileHit>();
        if(!LocalPath.DirectoryAllowed(project) ||
           Path.GetPathRoot(project)==project || new DriveInfo(project[..1]).DriveType==DriveType.Network ||
           File.GetAttributes(project).HasFlag(FileAttributes.ReparsePoint))return new([],true,0,0);
        var options=new EnumerationOptions {IgnoreInaccessible=true,AttributesToSkip=FileAttributes.ReparsePoint|FileAttributes.Hidden|FileAttributes.System};
        var terms=FileQuery.Terms(term??"");
        var todo=new Queue<string>();todo.Enqueue(project);
        int scanned=0;
        while(todo.TryDequeue(out var dir)){
            token.ThrowIfCancellationRequested();
            try {
                foreach(var path in Directory.EnumerateFileSystemEntries(dir,"*",options)){
                    token.ThrowIfCancellationRequested();
                    if(++scanned>50000 || result.Count>=300)return new(result.ToArray(),true,0,0);
                    var name=Path.GetFileName(path);
                    if(Directory.Exists(path)){
                        if(name is not (".git" or "node_modules" or ".venv" or "__pycache__"))todo.Enqueue(path);
                    } else if(names?.Contains(name)??(terms.Length>0 && FileQuery.Matches(Path.GetRelativePath(project,path),terms))){
                        var item=DirectOpen.Resolve(path);
                        if(item.File!=null)result.Add(new(item.File,names==null?"项目搜索":"同名候选",File.GetLastWriteTimeUtc(path),item.Ready));
                    }
                }
            }catch(Exception e)when(e is IOException or UnauthorizedAccessException){}
        }
        return new(result.ToArray(),false,0,0);
    }
}
