// SPDX-License-Identifier: MPL-2.0
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Security.Cryptography;
using Microsoft.Win32.SafeHandles;

namespace Watch;

public sealed record Profile(string Home, string? TextLog, bool Wsl, bool Manual) : ISessionSource
{
    public bool PosixPaths=>Wsl;
    public bool CanReadSessions(string directory)=>LocalPath.SourceFolder(this,directory);
    public string Prefix => (Wsl ? "WSL" : "Windows");
    public string Id => Prefix + "/" + Safe.Token(Wsl?Home:Home.ToUpperInvariant());
    public static Profile Open(string? directory=null,string? log=null,bool wsl=false)
    {
        bool manual = !string.IsNullOrWhiteSpace(directory);
        string root = Path.GetFullPath(manual ? directory! :
            Environment.GetEnvironmentVariable("CODEX_HOME") is {Length:>0} env ? env :
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),".codex"));
        root = Path.TrimEndingDirectorySeparator(root);
        bool unc = IsWsl(root);
        if (root.StartsWith(@"\\") && !unc) throw new ArgumentException("只支持本机目录或 WSL");
        if (log != null && (unc != IsWsl(log) || (!unc && log.StartsWith(@"\\")) ||
            !Regex.IsMatch(Path.GetFileName(log),@"(?i)\.(?:log(?:\.\d+)?|txt)\z")))
            throw new ArgumentException("请选择同一环境的日志");
        return new(root,log == null ? null : Path.GetFullPath(log),unc || wsl,manual);
    }
    static bool IsWsl(string path)=>LocalPath.IsWsl(path);
    private string? Resolve(string input)
    {
        try {
            if (input == "" || input.IndexOfAny(['\0','\r','\n']) >= 0) return null;
            if (input.StartsWith("~/") || input.StartsWith(@"~\"))
                input = Path.Combine(Path.GetDirectoryName(Home) ?? Home,input[2..]);
            if (Wsl && input.StartsWith('/')) {
                if (!IsWsl(Home)) return null;
                input = Path.Combine(Path.GetPathRoot(Home)!,input.TrimStart('/').Replace('/','\\'));
            }
            string p = Path.GetFullPath(input,Home);
            if (IsWsl(p) != IsWsl(Home) || p.StartsWith(@"\\") && !IsWsl(p)) return null;
            if (IsWsl(p) && !String.Equals(Path.GetPathRoot(p),Path.GetPathRoot(Home),StringComparison.OrdinalIgnoreCase)) return null;
            if (Wsl && !IsWsl(Home) && !p.StartsWith(Home,StringComparison.OrdinalIgnoreCase)) return null;
            return Path.TrimEndingDirectorySeparator(p);
        } catch (Exception ex) when (ex is ArgumentException or IOException or NotSupportedException) { return null; }
    }

    public Inputs Discover()
    {
        string? local=null,logDir=null,env=null;
        string config="未设置路径覆盖";
        try {
            if(!LocalPath.SourceFolder(this,Home))throw new DirectoryNotFoundException();
            if((File.GetAttributes(Path.Combine(Home,"config.toml"))&FileAttributes.ReparsePoint)!=0)
                throw new UnauthorizedAccessException();
            // Read only top-level path assignments. Never return or print other config fields.
            var pattern = new Regex("""^\s*(sqlite_home|log_dir)\s*=\s*('([^']*)'|"(?:\\.|[^"\\])*")\s*(?:#.*)?$""");
            foreach (var line in File.ReadLines(Path.Combine(Home,"config.toml"))) {
                if (line.TrimStart().StartsWith('[')) break;
                if (line.Length > 8192) continue;
                var m = pattern.Match(line);
                if (!m.Success) continue;
                string? val = Resolve(m.Groups[3].Success ? m.Groups[3].Value :
                    JsonSerializer.Deserialize<string>(m.Groups[2].Value) ?? "");
                if (m.Groups[1].Value=="sqlite_home") local=val; else logDir=val;
                if (val==null) config="路径格式不支持";
            }
        } catch (UnauthorizedAccessException) { config="没有权限"; }
        catch (FileNotFoundException) { config="无配置文件"; }
        catch (DirectoryNotFoundException) { config="无目录"; }
        catch (IOException) { config="暂不可读"; }
        catch (JsonException) { config="路径格式不支持"; }
        if (!Manual && !Wsl) env = Resolve(Environment.GetEnvironmentVariable("CODEX_SQLITE_HOME") ?? "");
        var roots = new List<string>();
        foreach (var item in new[]{logDir,local,env,Home}.OfType<string>()) {
            roots.Add(item);
            roots.Add(Path.Combine(item,"sqlite"));
        }
        var logs = new List<string>();
        if (TextLog!=null) logs.Add(TextLog);
        if (logDir!=null) logs.Add(Path.Combine(logDir,"codex-tui.log"));
        logs.Add(Path.Combine(Home,"log","codex-tui.log"));
        var flags = new[] { logDir!=null ? "log_dir" : "", local!=null ? "sqlite_home" : "",
            env!=null ? "CODEX_SQLITE_HOME" : "" }.Where(x=>x!="").ToArray();
        if (flags.Length!=0) config=string.Join("、",flags);
        return new(roots.Distinct(StringComparer.OrdinalIgnoreCase).ToArray(),
            logs.Distinct(StringComparer.OrdinalIgnoreCase).ToArray(),config);
    }
}

public sealed record Inputs(string[] SqliteRoots,string[] TextLogs,string Config);

public sealed class Meter(string name)
{
    public string Name = name;
    public string Problem="";
    public long Rows,Recognized,Unsupported;
    public DateTimeOffset Last,Write;
    public readonly Dictionary<string,int> Counts=new();
    public void Seen(string key,DateTimeOffset at)
    {
        Recognized++;
        Counts[key] = Counts.GetValueOrDefault(key)+1;
        if (at>Last) Last=at;
    }
    public string Describe()
    {
        string status = Problem != "" ? Problem :
            Rows==0 ? "可读，暂无记录" :
            Recognized==0 && (Unsupported>0 || Name=="本地会话") ? "可读，格式不支持" :
            Counts.Keys.Any(k=>k is "报告一致" or "标识不同" or "明确改道" or "Match" or "Mismatch" or "Rerouted")
            ? "可读，有模型证据" : "可读，有记录但缺服务端字段";
        DateTimeOffset time = Last > Write ? Last : Write;
        string stamp = time == default ? "未知" : time.ToLocalTime().ToString("MM-dd HH:mm:ss");
        var detail = string.Join("  ",Counts.GroupBy(kv=>Ui.Reword(kv.Key)).Select(g=>$"{g.Key} {g.Sum(x=>x.Value)}"));
        if(Ui.English)return $"{Ui.T(Name).Replace("诊断库 ","Database ")} · {Ui.T(status)} · {Ui.T(stamp)}\nRead {Rows}   {detail}"+(Unsupported>0?$"  Skipped {Unsupported}":"");
        return $"{Name}  ·  {status}  ·  {stamp}\n读取 {Rows} 条  {detail}" +
               (Unsupported>0 ? $"  跳过 {Unsupported}" : "");
    }
}

// Read-only access through Windows SQLite. All SQL is constant except integral cursor bounds.
internal sealed class SqlRead : IDisposable
{
    const string Dll="winsqlite3.dll";
    [DllImport(Dll,CallingConvention=CallingConvention.Cdecl)] static extern int sqlite3_open_v2(
        [MarshalAs(UnmanagedType.LPUTF8Str)]string filename,out IntPtr db,int flags,IntPtr vfs);
    [DllImport(Dll,CallingConvention=CallingConvention.Cdecl)] static extern int sqlite3_close_v2(IntPtr db);
    [DllImport(Dll,CallingConvention=CallingConvention.Cdecl)] static extern int sqlite3_prepare_v2(IntPtr db,
        [MarshalAs(UnmanagedType.LPUTF8Str)]string sql,int length,out IntPtr stmt, IntPtr tail);
    [DllImport(Dll,CallingConvention=CallingConvention.Cdecl)] static extern int sqlite3_finalize(IntPtr stmt);
    [DllImport(Dll,CallingConvention=CallingConvention.Cdecl)] static extern int sqlite3_step(IntPtr stmt);
    [DllImport(Dll,CallingConvention=CallingConvention.Cdecl)] static extern IntPtr sqlite3_column_text(IntPtr stmt,int i);
    [DllImport(Dll,CallingConvention=CallingConvention.Cdecl)] static extern long sqlite3_column_int64(IntPtr stmt,int i);
    [DllImport(Dll,CallingConvention=CallingConvention.Cdecl)] static extern int sqlite3_busy_timeout(IntPtr db,int ms);
    IntPtr handle,stmt;
    static void Check(int code)
    {
        if (code==0) return;
        throw new DbIssue((code&255) switch {
            5 or 6 => "数据库忙，重试中", 3 or 8 or 23 => "没有权限", 14 => "无法打开，检查权限与 WAL",
            10 => "读取暂时失败", _ => "格式不支持"
        });
    }
    public SqlRead(string path)
    {
        try {
            Check(sqlite3_open_v2(path,out handle,1,IntPtr.Zero)); // SQLITE_OPEN_READONLY
            Check(sqlite3_busy_timeout(handle,65));
            Query("PRAGMA query_only=ON",()=>{});
            Query("PRAGMA trusted_schema=OFF",()=>{});
            Query("PRAGMA temp_store=MEMORY",()=>{});
        } catch { Dispose(); throw; }
    }
    public string Text(int index) => Marshal.PtrToStringUTF8(sqlite3_column_text(stmt,index)) ?? "";
    public long Number(int index) => sqlite3_column_int64(stmt,index);
    public void Query(string sql, Action read)
    {
        Check(sqlite3_prepare_v2(handle,sql,-1,out stmt,IntPtr.Zero));
        try {
            while (true) {
                int rc=sqlite3_step(stmt);
                if (rc==101) break;
                if (rc!=100) Check(rc);
                read();
            }
        } finally { sqlite3_finalize(stmt); stmt=IntPtr.Zero; }
    }
    public long Scalar(string sql) { long result=0; Query(sql,()=>result=Number(0)); return result; }
    public void Dispose() { if(handle!=IntPtr.Zero) sqlite3_close_v2(handle); handle=IntPtr.Zero; }
}
internal sealed class DbIssue(string status) : Exception(status);

internal sealed class TailFile
{
    [StructLayout(LayoutKind.Sequential)]
    private struct FileInfoWin
    {
        internal uint Attributes, C1,C2,A1,A2,W1,W2,Volume,HighSize,LowSize,Links,HighIndex,LowIndex;
    }
    [DllImport("kernel32.dll")] static extern bool GetFileInformationByHandle(SafeFileHandle handle,out FileInfoWin info);
    private readonly LineBuffer buffer=new();
    private long offset=-1;
    private ulong identity;
    private byte[] anchor=[];
    public Identity? Owner;
    public bool Pending;
    public long LastWriteTicks;
    public bool Unchanged(FileInfo info)=>!Pending && offset>=0 && info.Length==offset &&
        LastWriteTicks==info.LastWriteTimeUtc.Ticks;
    public int Drain(string path,int initialBytes,Action<ReadOnlyMemory<byte>,bool> emit,bool rollout,byte[] block,CancellationToken token)
    {
        using var stream = new FileStream(path,FileMode.Open,FileAccess.Read,
            FileShare.ReadWrite|FileShare.Delete,1,FileOptions.None);
        long size=stream.Length;
        ulong inode = GetFileInformationByHandle(stream.SafeFileHandle,out var info) ?
            ((ulong)info.HighIndex<<32)|info.LowIndex : (ulong)File.GetCreationTimeUtc(path).Ticks;
        bool reset = offset < 0 || identity!=inode || size<offset;
        if (!reset && anchor.Length!=0) {
            Span<byte> check=stackalloc byte[32];
            int n=(int)Math.Min(32,offset);
            stream.Position=offset-n;
            Span<byte> computed=stackalloc byte[32];
            stream.ReadExactly(check[..n]);
            SHA256.HashData(check[..n],computed);
            reset=!computed.SequenceEqual(anchor);
        }
        if (reset) {
            offset=0; identity=inode; buffer.Reset(); Owner=null; anchor=[];
            if (size>initialBytes) {
                if (rollout) {
                    stream.Position=0;
                    int n=stream.ReadAtLeast(block,(int)Math.Min(block.Length,size),false);
                    int nl=Array.IndexOf(block,(byte)'\n',0,n);
                    if (nl>0) emit(block.AsMemory(0,nl),true);
                }
                offset=size-initialBytes;
                stream.Position=offset-1;
                buffer.Reset(stream.ReadByte()!='\n');
            }
        }
        if (size<=offset) { Pending=false; return 0; }
        int before=buffer.Dropped;
        stream.Position=offset;
        long end=reset ? size : Math.Min(size,offset+8L*1024*1024);
        void Consume(ReadOnlyMemory<byte> line)=>emit(line,reset);
        while (offset<end) {
            token.ThrowIfCancellationRequested();
            int n=stream.Read(block,0,(int)Math.Min(block.Length,end-offset));
            if(n==0) break;
            buffer.FeedBlock(block.AsMemory(0,n),Consume);
            offset+=n;
        }
        buffer.ReleaseScratch();
        Pending=offset<size;
        int count=(int)Math.Min(offset,32);
        Span<byte> bytes=stackalloc byte[count];
        stream.Position=offset-count;
        stream.ReadExactly(bytes);
        anchor=SHA256.HashData(bytes);
        return buffer.Dropped-before;
    }
}
