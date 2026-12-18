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
    public static List<Conversation> Recent(Profile profile,CancellationToken token)
    {
        var result=new Dictionary<string,Conversation>();
        if(profile.Wsl || !Local(profile.Home))return [];
        var sessions=Path.Combine(profile.Home,"sessions");
        if(!LocalPath.DirectoryAllowed(sessions))return [];
        void Register(string id,string path,string cwd,string name,long date) {
            if(id.Length==0 || id.Length>100 || !id.All(c=>char.IsAsciiLetterOrDigit(c)||c=='-'))return;
            path=Clean(path);cwd=Clean(cwd);
            if(!Local(path) || !Local(cwd) || !path.EndsWith("-"+id+".jsonl",StringComparison.OrdinalIgnoreCase)
                || !Path.GetFileName(path).StartsWith("rollout-",StringComparison.OrdinalIgnoreCase))return;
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
                }catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or JsonException or ArgumentException or KeyNotFoundException){}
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
            if(p.Str("id")!=Id)throw new IOException();
            stream.Position=0;
            return stream;
        }catch{stream.Dispose();throw;}
    }
}
