// SPDX-License-Identifier: MPL-2.0
using System.Text.Json;
namespace Watch;

public sealed record Conversation(string Id,string Project,string Name,string Rollout,DateTimeOffset Updated)
{
    public string DisplayName=>Name=="未命名会话"?Ui.T(Name):Name;
    public string Caption=>$"{Updated.ToLocalTime():MM-dd HH:mm}  ·  {DisplayName}  ·  {Identity.Short(Id)}";
    public string ProjectCaption=>$"{Safe.Project(Project)}  ·  {Project}";

    public static bool Local(string? path)=>LocalPath.DrivePath(path);
    private static string Clean(string path)=>path.StartsWith(@"\\?\") ? path[4..] : path;
    // Forked sessions can append a second UUID. Still require the exact header ID.
    static bool MatchesId(string path,string id)
    {
        var stem=Path.GetFileNameWithoutExtension(path);
        if(!stem.StartsWith("rollout-",StringComparison.OrdinalIgnoreCase) ||
           !path.EndsWith(".jsonl",StringComparison.OrdinalIgnoreCase))return false;
        if(stem.EndsWith("-"+id,StringComparison.OrdinalIgnoreCase))return true;
        int split=stem.LastIndexOf('_');
        return split>0 && stem[..split].EndsWith("-"+id,StringComparison.OrdinalIgnoreCase) &&
            Guid.TryParseExact(stem[(split+1)..],"D",out _);
    }

    // Disk is authoritative for historical coverage. The optional index supplies
    // display names and exclusions only, never a path to open.
    public static List<Conversation> History(Profile profile,bool archives,CancellationToken token,out int skipped)
    {
        token.ThrowIfCancellationRequested();
        skipped=0;
        List<Conversation> records=[];
        if(profile.Wsl || !LocalPath.DirectoryAllowed(profile.Home)){skipped++;return records;}
        Dictionary<string,string> names=new(StringComparer.OrdinalIgnoreCase);
        HashSet<string> excluded=new(StringComparer.OrdinalIgnoreCase);
        foreach(var dir in profile.Discover().SqliteRoots) {
            if(!LocalPath.DirectoryAllowed(dir))continue;
            try {
                var dbPath=new DirectoryInfo(dir).EnumerateFiles("state_*.sqlite")
                    .Where(x=>!x.Attributes.HasFlag(FileAttributes.ReparsePoint))
                    .OrderByDescending(x=>x.LastWriteTimeUtc).FirstOrDefault();
                if(dbPath==null)continue;
                using var db=new SqlRead(dbPath.FullName);
                db.Query("SELECT id,archived,thread_source FROM threads",()=>{
                    token.ThrowIfCancellationRequested();
                    if(db.Text(2)=="guardian_review" || (!archives && db.Number(1)!=0))excluded.Add(db.Text(0));
                });
                db.Query("SELECT id,substr(coalesce(name,agent_nickname,''),1,64) FROM threads",()=>{
                    token.ThrowIfCancellationRequested();
                    var id=db.Text(0);
                    if(!excluded.Contains(id))names[id]=string.Join(' ',db.Text(1).Split((char[]?)null,StringSplitOptions.RemoveEmptyEntries));
                });
                break;
            }catch(Exception e)when(e is IOException or UnauthorizedAccessException or DbIssue or ArgumentException){}
        }
        var pending=new Stack<string>();
        foreach(var folder in archives?new[]{"sessions","archived_sessions"}:new[]{"sessions"}){
            var path=Path.Combine(profile.Home,folder);
            if(LocalPath.DirectoryAllowed(path))pending.Push(path);
            else if(Directory.Exists(path))skipped++;
        }
        while(pending.TryPop(out var dir)){
            token.ThrowIfCancellationRequested();
            if(!LocalPath.DirectoryAllowed(dir)){skipped++;continue;}
            try {
                foreach(var item in new DirectoryInfo(dir).EnumerateFileSystemInfos()){
                    token.ThrowIfCancellationRequested();
                    if(item.Attributes.HasFlag(FileAttributes.ReparsePoint))continue;
                    if(item is DirectoryInfo){pending.Push(item.FullName);continue;}
                    if(!item.Name.StartsWith("rollout-",StringComparison.OrdinalIgnoreCase) ||
                       !item.Name.EndsWith(".jsonl",StringComparison.OrdinalIgnoreCase))continue;
                    try {
                        using var file=ReadFile(item.FullName);
                        using var header=Header(file);
                        var meta=header.RootElement.GetProperty("payload");
                        var id=meta.Str("id");
                        if(excluded.Contains(id)||meta.Str("thread_source")=="guardian_review")continue;
                        var cwd=Clean(meta.Str("cwd"));
                        if(id.Length is 0 or >100 || !id.All(c=>char.IsAsciiLetterOrDigit(c)||c=='-') ||
                            !MatchesId(item.Name,id) || !Local(cwd)){skipped++;continue;}
                        string name=names.GetValueOrDefault(id,"");
                        records.Add(new(id,Path.TrimEndingDirectorySeparator(Path.GetFullPath(cwd)),
                            name.Length==0?"未命名会话":name,item.FullName,item.LastWriteTimeUtc));
                    }catch(Exception e)when(e is IOException or UnauthorizedAccessException or JsonException or
                        ArgumentException or InvalidOperationException or KeyNotFoundException or NotSupportedException){skipped++;}
                }
            }catch(Exception e)when(e is IOException or UnauthorizedAccessException){skipped++;}
        }
        return records.OrderByDescending(c=>c.Updated).ToList();
    }
    public static List<Conversation> Recent(Profile profile,CancellationToken token)
    {
        var result=new Dictionary<string,Conversation>();
        if(profile.Wsl || !Local(profile.Home))return [];
        var sessions=Path.Combine(profile.Home,"sessions");
        if(!LocalPath.DirectoryAllowed(sessions))return [];
        void Register(string id,string path,string cwd,string name,long date) {
            if(id.Length==0 || id.Length>100 || !id.All(c=>char.IsAsciiLetterOrDigit(c)||c=='-'))return;
            path=Clean(path);cwd=Clean(cwd);
            if(!Local(path) || !Local(cwd) || !MatchesId(path,id))return;
            path=Path.GetFullPath(path);
            if(!path.StartsWith(sessions+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))return;
            if(date<0 || date>=253402300800L)return;
            name=string.Join(' ',name.Split((char[]?)null,StringSplitOptions.RemoveEmptyEntries));
            if(name=="")name="未命名会话";
            result.TryAdd(id,new(id,Path.GetFullPath(cwd),name.Length>64?name[..64]+"…":name,
                                path,DateTimeOffset.FromUnixTimeSeconds(date)));
        }
        foreach(var dir in profile.Discover().SqliteRoots) {
            token.ThrowIfCancellationRequested();
            if(!LocalPath.DirectoryAllowed(dir))continue;
            try {
                foreach(var dbPath in Directory.EnumerateFiles(dir,"state_*.sqlite")
                    .OrderByDescending(File.GetLastWriteTimeUtc).Take(1)) {
                    if(File.GetAttributes(dbPath).HasFlag(FileAttributes.ReparsePoint))continue;
                    using var db=new SqlRead(dbPath);
                    db.Query("""
                        SELECT id,rollout_path,cwd,substr(coalesce(name,agent_nickname,''),1,90),updated_at
                        FROM threads WHERE archived=0 AND coalesce(thread_source,'')!='guardian_review'
                        ORDER BY updated_at DESC LIMIT 1200
                        """,()=>{
                        token.ThrowIfCancellationRequested();
                        Register(db.Text(0),db.Text(1),db.Text(2),db.Text(3),db.Number(4));
                    });
                }
            } catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or DbIssue or ArgumentException){}
            if(result.Count!=0)break;
        }
        if(result.Count==0) {
            var opts=new EnumerationOptions{RecurseSubdirectories=true,IgnoreInaccessible=true,AttributesToSkip=FileAttributes.ReparsePoint};
            foreach(var path in Directory.EnumerateFiles(sessions,"rollout-*.jsonl",opts)
                    .Select(p=>{token.ThrowIfCancellationRequested();return p;})
                    .OrderByDescending(File.GetLastWriteTimeUtc).Take(300)) {
                token.ThrowIfCancellationRequested();
                try {
                    using var stream=ReadFile(path);
                    using var d=Header(stream);
                    var meta=d.RootElement.GetProperty("payload");
                    if(meta.Str("thread_source")!="guardian_review")
                        Register(meta.Str("id"),path,meta.Str("cwd"),"",new DateTimeOffset(File.GetLastWriteTimeUtc(path)).ToUnixTimeSeconds());
                }catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or JsonException or ArgumentException or InvalidOperationException or KeyNotFoundException){}
            }
        }
        return result.Values.OrderByDescending(x=>x.Updated).ToList();
    }
    static FileStream ReadFile(string path) {
        if(!LocalPath.DirectoryAllowed(Path.GetDirectoryName(path)) || File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint))throw new IOException();
        return new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);
    }
    internal static JsonDocument Header(FileStream file)=>SessionFiles.Header(file);
    public FileStream OpenVerified()
    {
        var stream=ReadFile(Rollout);
        try {
            using var head=Header(stream);
            var p=head.RootElement.GetProperty("payload");
            if(p.Str("id")!=Id || p.Str("thread_source")=="guardian_review")throw new IOException();
            stream.Position=0;
            return stream;
        }catch{stream.Dispose();throw;}
    }
}
