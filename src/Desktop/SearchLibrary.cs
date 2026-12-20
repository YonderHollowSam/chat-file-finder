// SPDX-License-Identifier: MPL-2.0
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using Watch;
namespace CodexLaunch;

internal sealed record LibraryState {
    public Dictionary<string,string> Finals {get;init;}=new();
    public string[] Stars {get;init;}=[];
    public string[] Recents {get;init;}=[];
    public string[] Excluded {get;init;}=[];
    public bool Remember {get;init;}
    public bool Persist {get;init;}
    public int Shortcut {get;init;}
    public long Generation {get;init;}
    public bool Blocks(string path)=>Excluded.Any(p=>path.Equals(p,StringComparison.OrdinalIgnoreCase) ||
        path.StartsWith(Path.TrimEndingDirectorySeparator(p)+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase));
}
internal sealed record Reference(string Path,string Source,DateTimeOffset Time);
internal sealed record Segment(long Length,long Created,long Written,int Skipped,Reference[] Items);
internal sealed record Snapshot(long Generation,Dictionary<string,Segment> Logs);

internal sealed class SearchLibrary {
    static readonly Lazy<SearchLibrary> User=new(()=>new(Profile.Open(),UpdateCatalog.DataRoot));
    internal static SearchLibrary Current=>User.Value;
    internal readonly Profile Profile;
    readonly string? root;
    readonly byte[] entropy;
    readonly SemaphoreSlim serial=new(1);
    readonly object gate=new();
    Snapshot? memory;
    FileHit[] previous=[];
    internal FileHit[] Last(long generation){
        lock(gate)return memory?.Generation==generation?previous:[];
    }
    internal int Reused {get;private set;}
    internal bool CacheError {get;private set;}
    internal SearchLibrary(Profile profile,string? data){
        Profile=profile;
        root=data==null?null:Path.Combine(data,"ChatFileFinder","search-v1",Safe.Token(profile.Id));
        entropy=System.Text.Encoding.UTF8.GetBytes("ChatFileFinder/v1/"+profile.Id);
    }
    string FileAt(string name)=>Path.Combine(root??throw new IOException(),name);
    T? Load<T>(string name) where T:class{
        if(root==null || !LocalPath.DirectoryAllowed(root))return null;
        var f=new FileInfo(FileAt(name));
        if(!f.Exists)return null;
        if(f.Length>48*1024*1024 || f.Attributes.HasFlag(FileAttributes.ReparsePoint))throw new IOException();
        var plain=ProtectedData.Unprotect(File.ReadAllBytes(f.FullName),entropy,DataProtectionScope.CurrentUser);
        try{return JsonSerializer.Deserialize<T>(plain)??throw new IOException();}
        finally{CryptographicOperations.ZeroMemory(plain);}
    }
    void Save<T>(string name,T value){
        LocalPreferences.EnsureDirectory(root??throw new IOException());
        var path=FileAt(name);
        var plain=JsonSerializer.SerializeToUtf8Bytes(value);
        var temp=path+"."+Guid.NewGuid().ToString("N");
        try{
            if(plain.Length>45*1024*1024)throw new IOException();
            var bytes=ProtectedData.Protect(plain,entropy,DataProtectionScope.CurrentUser);
            using(var file=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None))file.Write(bytes);
            File.Move(temp,path,true);
        }finally{CryptographicOperations.ZeroMemory(plain);if(File.Exists(temp))File.Delete(temp);}
    }
    // Only one writer across the launcher and optional standalone windows.
    IDisposable Writer(){
        LocalPreferences.EnsureDirectory(root??throw new IOException());
        return new FileStream(FileAt("writer"),FileMode.CreateNew,FileAccess.Write,FileShare.None,1,FileOptions.DeleteOnClose);
    }
    internal LibraryState State {get{lock(gate)return Load<LibraryState>("settings.bin")??new();}}
    internal bool Change(Func<LibraryState,LibraryState> edit,bool clear=false){
        try{
            lock(gate){
                using var lease=Writer();
                var before=State;
                var next=edit(before);
                if(clear || next.Persist!=before.Persist || !next.Excluded.SequenceEqual(before.Excluded)){
                    memory=null;previous=[];
                    File.Delete(FileAt("index.bin"));
                    next=next with{Generation=before.Generation+1,
                        Finals=next.Finals.Where(x=>!next.Blocks(x.Key)).ToDictionary(x=>x.Key,x=>x.Value),
                        Recents=next.Recents.Where(x=>!next.Blocks(x)).ToArray(),
                        Stars=next.Stars.Where(x=>!next.Blocks(x)).ToArray()};
                }
                Save("settings.bin",next);return true;
            }
        }catch{return false;}
    }
    static string[] Without(string[] list,string path)=>list.Where(x=>!StringComparer.OrdinalIgnoreCase.Equals(path,x)).ToArray();
    internal bool Star(string path)=>Change(s=>{
        var rest=Without(s.Stars,path);
        if(rest.Length<s.Stars.Length)return s with{Stars=rest};
        if(s.Blocks(path))throw new IOException();
        return s with{Stars=rest.Prepend(path).ToArray()};
    });
    internal void Opened(string path){
        try{
            if(!State.Remember)return;
            Change(s=>!s.Remember||s.Blocks(path)?s:s with{Recents=Without(s.Recents,path).Prepend(path).Take(50).ToArray()});
        }catch{/* Opening a file never depends on recording history. */}
    }
    internal static FileHit Resolve(string path,string source,DateTimeOffset time){
        var result=DirectOpen.Resolve(path);
        bool exists=StringComparer.OrdinalIgnoreCase.Equals(result.File,path);
        return new(path,source,time,exists && result.Ready){Missing=!exists,IsDirectory=exists && result.IsDirectory,
            Modified=exists?ConversationFiles.ModifiedAt(path):default};
    }
    internal ScanResult Scan(CancellationToken token,IProgress<int>? progress=null){
        serial.Wait(token);
        try{
            var state=State;
            CacheError=false;Reused=0;
            Snapshot? prior;
            lock(gate)prior=memory;
            if(prior==null && state.Persist){
                try{prior=Load<Snapshot>("index.bin");}catch{CacheError=true;}
            }
            var logs=new Dictionary<string,Segment>();
            var scope=Conversation.History(Profile,false,token,out int skipped).Where(c=>!state.Blocks(c.Project)).ToList();
            ScanResult Read(Conversation chat){
                using var file=chat.OpenVerified();
                var info=new FileInfo(chat.Rollout);
                var key=Safe.Token(chat.Rollout+"|"+chat.Id+"|"+chat.Project);
                long n=file.Length,created=info.CreationTimeUtc.Ticks,modified=info.LastWriteTimeUtc.Ticks;
                if(prior?.Generation==state.Generation && prior.Logs.TryGetValue(key,out var cached) &&
                    cached.Length==n && cached.Created==created && cached.Written==modified){
                    Reused++;
                    List<FileHit> found=[];
                    foreach(var item in cached.Items){
                        token.ThrowIfCancellationRequested();
                        var hit=Resolve(item.Path,item.Source,item.Time);
                        if(!hit.Missing)found.Add(hit with{ChatId=chat.Id,ChatName=chat.Name,Project=chat.Project});
                    }
                    logs[key]=cached;
                    return new(found.ToArray(),false,0,cached.Skipped);
                }
                var read=ConversationFiles.Read(chat,true,token,true);
                info.Refresh();
                if(!read.Partial && info.Exists && info.Length==n && info.LastWriteTimeUtc.Ticks==modified){
                    var items=read.Hits.Concat(read.Missing).Where(h=>!state.Blocks(h.FullPath))
                        .Select(h=>new Reference(h.FullPath,h.Source,h.Time)).ToArray();
                    logs[key]=new(n,created,modified,read.Skipped,items);
                }
                return read with{Hits=read.Hits.Where(h=>!state.Blocks(h.FullPath)).ToArray()};
            }
            var results=ConversationFiles.Collect(scope,true,skipped,token,progress,Read);
            token.ThrowIfCancellationRequested();
            lock(gate){
                if(State.Generation!=state.Generation)throw new IOException();
                memory=new(state.Generation,logs);
                previous=results.Hits.OrderByDescending(x=>x.Modified).DistinctBy(x=>x.FullPath,StringComparer.OrdinalIgnoreCase).ToArray();
                if(state.Persist && (Reused!=scope.Count || prior?.Logs.Count!=logs.Count || CacheError)){
                    try{
                        using var lease=Writer();
                        if(State.Generation==state.Generation)Save("index.bin",memory);
                    }catch{CacheError=true;}
                }
            }
            return results;
        }finally{serial.Release();}
    }
}
