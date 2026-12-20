// SPDX-License-Identifier: MPL-2.0
#nullable enable
using System;
using System.IO;
using System.Text;
using System.Runtime.InteropServices;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Text.Json;
using Watch;

namespace CodexLaunch {
internal class Install {
    public const string Family="OpenAI.Codex_2p2nqsd0c76g0";
    public string Cli="",Version="",Root="";
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
    static extern int GetPackagesByPackageFamily(string family,ref uint count,[Out]IntPtr[]? names,ref uint length,IntPtr buffer);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
    static extern int GetPackagePathByFullName(string full,ref uint length,StringBuilder? buf);
    public static Install? Find(){
        uint n=0,len=0;
        if(GetPackagesByPackageFamily(Family,ref n,null,ref len,IntPtr.Zero)!=122 || n==0 || len==0)return null;
        var names=new IntPtr[n];
        IntPtr block=Marshal.AllocHGlobal(checked((int)len*2));
        try {
            if(GetPackagesByPackageFamily(Family,ref n,names,ref len,block)!=0)return null;
            Install? best=null;
            for(int i=0;i<n;i++){
                string full=Marshal.PtrToStringUni(names[i])!;
                uint size=0;
                if(GetPackagePathByFullName(full,ref size,null)!=122)continue;
                var sb=new StringBuilder((int)size);
                if(GetPackagePathByFullName(full,ref size,sb)!=0)continue;
                string root=sb.ToString();
                string exe=Path.Combine(root,"app","resources","codex.exe");
                if(!File.Exists(exe)||!File.Exists(Path.Combine(root,"app","ChatGPT.exe")))continue;
                string v=full.Split('_')[1];
                if(best==null||new System.Version(v)>new System.Version(best.Version))
                    best=new Install{Root=root,Cli=exe,Version=v};
            }
            return best;
        }finally{Marshal.FreeHGlobal(block);}
    }
    public static bool Running(){
        var processes=Process.GetProcessesByName("ChatGPT");
        try{
            foreach(var p in processes){
                try{if(p.MainModule?.FileName.IndexOf(@"\OpenAI.Codex_",StringComparison.OrdinalIgnoreCase)>=0)return true;}
                catch(InvalidOperationException){}catch(System.ComponentModel.Win32Exception){}
            }
            return false;
        }finally{foreach(var p in processes)p.Dispose();}
    }
    public static void Open(){
        using(var p=Process.Start(new ProcessStartInfo{
            FileName=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"explorer.exe"),
            Arguments=@"shell:AppsFolder\"+Family+"!App",UseShellExecute=false
        })){if(p==null)throw new InvalidOperationException();}
    }

}
internal enum Result { Ready, Timeout, SignedOut, InitFailed, Failed, Canceled }
internal static class Probe {
    internal static Result ParseAccount(JsonElement response){
        if(!Parsing.Object(response))return Result.Failed;
        if(response.TryGetProperty("error",out var err) && err.ValueKind!=JsonValueKind.Null) {
            if(err.ValueKind==JsonValueKind.Object && err.TryGetProperty("message",out var msg)){
                string m=msg.ToString().ToLowerInvariant();
                if(m.Contains("timed out")||m.Contains("timeout"))return Result.Timeout;
            }
            return Result.Failed;
        }
        if(!response.TryGetProperty("result",out var body)||!Parsing.Object(body)||
           !body.TryGetProperty("account",out var account))return Result.Failed;
        return account.ValueKind switch {
            JsonValueKind.Null => Result.SignedOut,JsonValueKind.Object when Parsing.Object(account) && !string.IsNullOrWhiteSpace(account.Str("type")) => Result.Ready,_ => Result.Failed
        };
    }
    // Bound input before parsing. An unrelated notification never extends a deadline.
    internal static Result Read(Stream input,TextWriter output,CancellationToken token,Action<Limits>? quota=null,bool light=false){
        bool ready=false;
        var clock=Stopwatch.StartNew();
        var buffer=new LineBuffer(2*1024*1024);
        var block=new byte[16384];
        Result? result=null;
        void OnLine(ReadOnlyMemory<byte> line){
            if(result!=null || token.IsCancellationRequested)return;
            if(line.Span.StartsWith(Encoding.UTF8.Preamble))line=line[Encoding.UTF8.Preamble.Length..];
            using var doc=JsonDocument.Parse(line);
            var msg=doc.RootElement;
            if(!Parsing.Object(msg)){result=Result.Failed;return;}
            if(msg.TryGetProperty("method",out _) || !msg.TryGetProperty("id",out var id))return;
            if(id.ValueKind!=JsonValueKind.Number || !id.TryGetInt32(out int number))return;
            if(number!=(ready?2:1))return;
            if(msg.TryGetProperty("error",out var err) && err.ValueKind!=JsonValueKind.Null){
                result=ready?ParseAccount(msg):Result.InitFailed;return;
            }
            if(!msg.TryGetProperty("result",out var body)||!Parsing.Object(body)){
                result=ready?Result.Failed:Result.InitFailed;return;
            }
            if(!ready){
                ready=true;clock.Restart();
                output.WriteLine("{\"method\":\"initialized\"}");
                output.WriteLine(quota==null ? "{\"method\":\"account/read\",\"id\":2,\"params\":{\"refreshToken\":false}}" :
                    light?"{\"method\":\"account/rateLimits/read\",\"id\":2,\"params\":{\"excludeResetCreditDetails\":true}}":
                    "{\"method\":\"account/rateLimits/read\",\"id\":2,\"params\":{}}");
            }else if(quota==null)result=ParseAccount(msg);
            else if(Limits.Parse(body,DateTimeOffset.Now,true) is {} snapshot){
                quota(snapshot);result=Result.Ready;
            }else result=Result.Failed;
        }
        try {
            token.ThrowIfCancellationRequested();
            output.WriteLine("{\"method\":\"initialize\",\"id\":1,\"params\":{\"clientInfo\":{\"name\":\"local_connection_check\",\"version\":\"1.0.0\"}}}");
            while(result==null){
                token.ThrowIfCancellationRequested();
                long remaining=(ready?38000L:15000L)-clock.ElapsedMilliseconds;
                if(remaining<=0)return ready?Result.Timeout:Result.InitFailed;
                int n=input.ReadAsync(block.AsMemory(),token).AsTask()
                    .WaitAsync(TimeSpan.FromMilliseconds(remaining),token).GetAwaiter().GetResult();
                if(n==0)return Result.Failed;
                buffer.FeedBlock(block.AsMemory(0,n),OnLine);
                Array.Clear(block,0,n);
                if(buffer.Dropped!=0)return Result.Failed;
            }
            return token.IsCancellationRequested?Result.Canceled:result.Value;
        }catch(OperationCanceledException){return Result.Canceled;}
        catch(TimeoutException){return ready?Result.Timeout:Result.InitFailed;}
        catch(JsonException){return Result.Failed;}
        finally{buffer.Reset();Array.Clear(block);}
    }
    static async Task DiscardErrors(Stream stream){
        var scratch=new byte[8192];
        try{
            while(await stream.ReadAsync(scratch).ConfigureAwait(false)>0)Array.Clear(scratch);
        }catch(Exception ex)when(ex is IOException or ObjectDisposedException){}
        finally{Array.Clear(scratch);}
    }
    internal static Result Check(Install pkg,CancellationToken token,Action<Watch.Limits>? quota=null,bool scheduled=false){
        if(token.IsCancellationRequested)return Result.Canceled;
        var installed=new StockInstall(pkg.Root);
        if(!string.Equals(installed.Core,pkg.Cli,StringComparison.OrdinalIgnoreCase) ||
            !installed.TrustedPackage())return Result.InitFailed;
        if(token.IsCancellationRequested)return Result.Canceled;
        // Keep the installed CLI's normal location for account discovery. No credentials
        // are opened by this helper. Only the process created below is ever stopped.
        using(var p=new Process()){
            p.StartInfo=new ProcessStartInfo{
                FileName=pkg.Cli,Arguments="app-server --stdio",WorkingDirectory=Path.GetTempPath(),
                UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,
                RedirectStandardOutput=true,RedirectStandardError=true,
                StandardInputEncoding=new UTF8Encoding(false),StandardOutputEncoding=new UTF8Encoding(false),StandardErrorEncoding=new UTF8Encoding(false)
            };
            p.StartInfo.Environment.Remove("RUST_LOG");
            p.StartInfo.Environment.Remove("CODEX_CLI_PATH");
            p.StartInfo.Environment.Remove("MODELWATCH_INTEGRATED");
            p.StartInfo.Environment.Remove("MODELWATCH_STOCK_ROOT");
            p.StartInfo.Environment.Remove("LOG_FORMAT");
            try{
                if(!p.Start())return Result.InitFailed;
                _=DiscardErrors(p.StandardError.BaseStream);
                p.StandardInput.AutoFlush=true;
                return Read(p.StandardOutput.BaseStream,p.StandardInput,token,quota,scheduled && pkg.Version=="26.1215.5372.0");
            }catch{return token.IsCancellationRequested?Result.Canceled:Result.Failed;}
            finally{
                try{p.StandardInput.Close();}catch{}
                try{
                    if(!p.WaitForExit(1800)){p.Kill();p.WaitForExit(1400);}
                }catch{}
            }
        }
    }
    public static Result Retry(Func<int,Result> check,Action<int> wait,CancellationToken token){
        for(int i=1;i<=3;i++){
            if(token.IsCancellationRequested)return Result.Canceled;
            Result r=check(i);
            if(token.IsCancellationRequested)return Result.Canceled;
            if(r==Result.Ready||r==Result.SignedOut||r==Result.Canceled||i==3)return r;
            wait(i==1?5:10);
        }
        return Result.Failed;
    }
}
internal enum DesktopStatus { Waiting, Ready, TimedOut }
internal class StartupLog {
    readonly DateTime since;
    readonly Dictionary<string,long> positions=new Dictionary<string,long>(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string,string> tails=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
    public StartupLog(DateTime utc){since=utc;}
    internal static DesktopStatus Classify(string row){
        if(row.Contains("workspace routing discovery timed out")&&row.Contains("account/read"))return DesktopStatus.TimedOut;
        if(row.Contains("method=account/read ")&&row.Contains("errorCode=null"))return DesktopStatus.Ready;
        return DesktopStatus.Waiting;
    }
    public DesktopStatus Poll(){
        if(Watch.UpdateCatalog.DataRoot is not {} data)return DesktopStatus.Waiting;
        var root=Path.Combine(data,
                "Packages",Install.Family,"LocalCache","Local","Codex","Logs");
        var status=DesktopStatus.Waiting;
        // Only new startup logs, including when launch straddles UTC midnight.
        foreach(string day in new[]{since.ToString("yyyy/MM/dd",System.Globalization.CultureInfo.InvariantCulture),
            DateTime.UtcNow.ToString("yyyy/MM/dd",System.Globalization.CultureInfo.InvariantCulture)}.Distinct()){
            var folder=Path.Combine(root,day);
            if(!LocalPath.DirectoryAllowed(folder))continue;
            foreach(var f in Directory.EnumerateFiles(folder,"codex-desktop-*-t0-*.log")){
                try{
                    if((File.GetAttributes(f)&FileAttributes.ReparsePoint)!=0 || File.GetCreationTimeUtc(f)<since.AddSeconds(-1))continue;
                    long pos;positions.TryGetValue(f,out pos);
                    using(var stream=new FileStream(f,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete)){
                        if(stream.Length==pos)continue;
                        if(pos>stream.Length)pos=0;
                        stream.Position=pos;
                        byte[] buf=new byte[Math.Min(262144L,stream.Length-pos)];
                        int n=stream.Read(buf,0,buf.Length);
                        positions[f]=pos+n;
                        string? tail;tails.TryGetValue(f,out tail);
                        var lines=((tail??"")+Encoding.UTF8.GetString(buf,0,n)).Split('\n');
                        tails[f]=lines.Last().Length<=16384?lines.Last():"";
                        foreach(var row in lines){
                            var result=Classify(row);
                            if(result==DesktopStatus.Ready)return result;
                            if(result==DesktopStatus.TimedOut)status=result;
                        }
                    }
                }catch(IOException){}catch(UnauthorizedAccessException){}
            }
        }
        return status;
    }
}
}
