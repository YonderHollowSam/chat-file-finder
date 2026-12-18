// SPDX-License-Identifier: MPL-2.0
using System.Diagnostics;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace Watch;

public sealed record ReleaseFile(string Version,long Size,string Sha256);
public sealed record Catalog(string Product,long Sequence,DateTimeOffset Issued,DateTimeOffset Expires,
    Dictionary<string,string> Compatibility,ReleaseFile? Release);
public sealed record Envelope(string Payload,string Signature);

public static class Versions
{
    // The only channels published by this project are preview.N and stable.
    public static (int major,int minor,int patch,int preview) Parse(string value)
    {
        if(value==null || !Regex.IsMatch(value,@"\A(0|[1-9]\d{0,5})\.(0|[1-9]\d{0,5})\.(0|[1-9]\d{0,5})(?:-preview\.[1-9]\d{0,5})?\z",RegexOptions.CultureInvariant))
            throw new InvalidDataException();
        var fields=value.Split('.','-');
        return (int.Parse(fields[0]),int.Parse(fields[1]),int.Parse(fields[2]),fields.Length==3?int.MaxValue:int.Parse(fields[4]));
    }
    public static bool Newer(string candidate,string installed)=>Parse(candidate).CompareTo(Parse(installed))>0;
    public static string Current=>typeof(Versions).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!
        .InformationalVersion.Split('+')[0];
}

public sealed class UpdateCatalog
{
    public const string PublicKey="MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAEY8hbDIaDEDl3IjrYLE3ze3M9xPOy9eR6H2tGmwnbINedEryCkqUbRHgxbAmSjsVpgSMHfukiIJiKJXgjMxrcxw==";
    public const int Limit=131072;
    public const string Product="chat-file-finder/win-x64/1";
    const long BinaryLimit=160L*1024*1024;
    readonly string key;
    readonly string cache;
    readonly string guard;
    static readonly JsonSerializerOptions Strict=new(){UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow};
    public static string? SafeHome(string? path) =>
        !string.IsNullOrWhiteSpace(path) && Path.IsPathFullyQualified(path) && !path.StartsWith(@"\\") &&
        path.Length>=3 && char.IsAsciiLetter(path[0]) && path[1]==':' && Directory.Exists(path)
        && new DriveInfo(path[..1]).DriveType==DriveType.Fixed ? path:null;
    public static string? DataRoot=>SafeHome(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));
    public static string Preferences=>Path.Combine(DataRoot??throw new IOException("Local data folder unavailable"),
        "ChatFileFinder","updates",Safe.Token(AppContext.BaseDirectory.ToUpperInvariant()+PublicKey));
    public static UpdateCatalog Local()=>new(Preferences,PublicKey);
    public static Catalog? Saved()=>DataRoot==null?null:Local().Cached();
    public UpdateCatalog(string directory,string publicKey){
        if(!Path.IsPathFullyQualified(directory))throw new ArgumentException("Absolute path required");
        key=publicKey;
        cache=Path.Combine(directory,"signed.json");
        guard=@"Local\ChatFileFinderCatalog-"+Safe.Token(cache.ToUpperInvariant());
    }
    static bool Digest(string s)=>s is not null && Regex.IsMatch(s,@"\A[A-Fa-f0-9]{64}\z");
    static T ParseRecord<T>(byte[] bytes) where T:class {
        using var json=JsonDocument.Parse(bytes,new JsonDocumentOptions{MaxDepth=5});
        void Unique(JsonElement value){
            if(!Parsing.Object(value))throw new InvalidDataException();
            foreach(var item in value.EnumerateObject()){
                if(item.Value.ValueKind==JsonValueKind.Object)Unique(item.Value);
                if(item.Value.ValueKind==JsonValueKind.Array)throw new InvalidDataException();
            }
        }
        Unique(json.RootElement);
        return json.RootElement.Deserialize<T>(Strict)??throw new InvalidDataException();
    }
    public Catalog Validate(byte[] bytes,DateTimeOffset now,bool requireCurrent=true) {
        if(bytes.Length is 0 or >Limit)throw new InvalidDataException();
        var signed=ParseRecord<Envelope>(bytes);
        if(string.IsNullOrEmpty(signed.Payload)||string.IsNullOrEmpty(signed.Signature))throw new InvalidDataException();
        var payload=Convert.FromBase64String(signed.Payload);
        var signature=Convert.FromBase64String(signed.Signature);
        using var ecdsa=ECDsa.Create();
        ecdsa.ImportSubjectPublicKeyInfo(Convert.FromBase64String(key),out _);
        if(signature.Length!=64 || !ecdsa.VerifyData(payload,signature,HashAlgorithmName.SHA256,
            DSASignatureFormat.IeeeP1363FixedFieldConcatenation))throw new CryptographicException();
        var c=ParseRecord<Catalog>(payload);
        if(c.Product!=Product || c.Sequence<=0 || c.Issued>now.AddMinutes(5) || c.Expires<=c.Issued ||
           c.Expires-c.Issued>TimeSpan.FromDays(90) || requireCurrent && c.Expires<=now ||
           c.Compatibility==null || c.Compatibility.Count>512) throw new InvalidDataException();
        foreach(var (version,hash) in c.Compatibility) {
            if(!Version.TryParse(version,out var v)||v.Revision<0||v.ToString()!=version||!Digest(hash))throw new InvalidDataException();
        }
        if(c.Release is {} release) {
            Versions.Parse(release.Version);
            if(!Digest(release.Sha256)||release.Size is <=0 or > BinaryLimit)throw new InvalidDataException();
        }
        return c;
    }
    static byte[] Read(string path) {
        if(!LocalPath.DirectoryAllowed(Path.GetDirectoryName(path)) || (File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0)
            throw new InvalidDataException();
        using var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete);
        if(stream.Length is 0 or >Limit)throw new InvalidDataException();
        var data=new byte[(int)stream.Length];
        stream.ReadExactly(data);
        return data;
    }
    public Catalog? Cached() {
        try{return Validate(Read(cache),DateTimeOffset.UtcNow);}catch{return null;}
    }
    public Catalog Accept(byte[] bytes,DateTimeOffset now,CancellationToken cancel=default)
    {
        cancel.ThrowIfCancellationRequested();
        var next=Validate(bytes,now);
        using var gate=new Mutex(false,guard);
        try { if(!gate.WaitOne(3000))throw new IOException(); } catch(AbandonedMutexException){}
        try {
            cancel.ThrowIfCancellationRequested();
            LocalPreferences.EnsureDirectory(Path.GetDirectoryName(cache)!);
            if(File.Exists(cache)){
                var prev=Validate(Read(cache),now,false);
                if(next.Sequence<prev.Sequence || (next.Sequence==prev.Sequence &&
                    JsonSerializer.Serialize(prev)!=JsonSerializer.Serialize(next)))throw new InvalidDataException();
                if(next.Sequence==prev.Sequence)return prev;
            }
            string temp=cache+"."+Guid.NewGuid().ToString("N");
            try {
                using(var output=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None))output.Write(bytes);
                cancel.ThrowIfCancellationRequested();
                File.Move(temp,cache,true);
            }finally{File.Delete(temp);}
            return next;
        }finally{gate.ReleaseMutex();}
    }
    public static bool Matches(Stream stream,ReleaseFile asset) =>
        stream.Length==asset.Size && Convert.ToHexString(SHA256.HashData(stream)).Equals(asset.Sha256,StringComparison.OrdinalIgnoreCase);

    public static bool VerifyFile(string path,ReleaseFile asset)
    {
        if(!Versions.Newer(asset.Version,Versions.Current) || File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint))return false;
        using var file=File.OpenRead(path);
        if(!Matches(file,asset))return false;
        return FileVersionInfo.GetVersionInfo(path).ProductVersion?.Split('+')[0]==asset.Version;
    }
}
