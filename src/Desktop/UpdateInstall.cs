// SPDX-License-Identifier: MPL-2.0
using System;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Threading;
using Watch;

namespace WatchDesktop;

// The running launcher only stages a signed candidate. Its byte-identical backup
// performs the swap after the user confirms and the launcher exits.
internal static class UpdateInstall
{
    internal const string AppName="ChatFileFinder.exe";
    internal static string Home=>AppContext.BaseDirectory;
    internal static string Target=>Path.Combine(Home,AppName);
    internal static string Backup=>Path.Combine(Home,"ChatFileFinder.previous."+Versions.Current+".exe");
    internal static string Staged=>Path.Combine(Home,".chat-file-finder.next");
    internal static string EventName(string nonce)=>@"Local\ChatFileFinder.Ready."+nonce;
    static bool Exact(string path,string other)=>string.Equals(path,other,StringComparison.OrdinalIgnoreCase);
    static bool Same(string a,string b)
    {
        if(((File.GetAttributes(a)|File.GetAttributes(b))&FileAttributes.ReparsePoint)!=0)return false;
        using var x=File.OpenRead(a);using var y=File.OpenRead(b);
        return x.Length==y.Length && CryptographicOperations.FixedTimeEquals(SHA256.HashData(x),SHA256.HashData(y));
    }
    internal static bool Busy()
    {
        if(StockInstall.Busy())return true;
        var peers=Process.GetProcessesByName(Path.GetFileNameWithoutExtension(Target));
        try{
            foreach(var process in peers){
                if(process.Id==Environment.ProcessId)continue;
                try {if(Exact(process.MainModule!.FileName,Target))return true;}
                catch{return true;}
            }
            return false;
        }finally{foreach(var peer in peers)peer.Dispose();}
    }
    internal static bool Start(ReleaseFile release)
    {
        if(!Exact(Environment.ProcessPath!,Target) || !LocalPath.DirectoryAllowed(Home) ||
            Busy() || UpdateCatalog.Local().Cached()?.Release!=release ||
            !UpdateCatalog.VerifyFile(Staged,release))return false;
        if(!File.Exists(Backup)) File.Copy(Target,Backup);
        using var readLock=File.OpenRead(Backup);
        if(!Same(Backup,Target))return false;
        using var runner=Process.Start(new ProcessStartInfo(Backup){
            UseShellExecute=false,WorkingDirectory=Home,
            ArgumentList={"--apply-signed-update",Environment.ProcessId.ToString()}
        });
        return runner!=null;
    }
    internal static int Finish(int pid)
    {
        if(!Exact(Environment.ProcessPath!,Backup))return 1;
        try {
            try {
                using var original=Process.GetProcessById(pid);
                if(!original.HasExited && (!Exact(original.MainModule!.FileName,Target) ||
                   !original.WaitForExit(20000)))return 2;
            } catch(ArgumentException){} // exited before the backup finished starting
            using var mutex=new Mutex(true,@"Local\ChatFileFinder.Swap."+Safe.Token(Home),out bool acquired);
            if(!acquired || !LocalPath.DirectoryAllowed(Home) || Busy() || !Same(Backup,Target))return 3;
            var release=UpdateCatalog.Local().Cached()?.Release;
            if(release==null || !UpdateCatalog.VerifyFile(Staged,release))return 4;
            var result=Swap(Target,Staged,Backup,release,()=>Boot(Target));
            if(result==Outcome.Restored) {
                using var previous=Process.Start(new ProcessStartInfo(Target){UseShellExecute=false,WorkingDirectory=Home});
            }
            return result==Outcome.Updated?0:5;
        } catch {return 6;}
    }

    internal enum Outcome {Updated,Restored,Unconfirmed}
    internal static Outcome Swap(string target,string staged,string backup,ReleaseFile file,Func<bool?> launch)
    {
        if(!Same(backup,target) || !UpdateCatalog.VerifyFile(staged,file))throw new InvalidDataException();
        File.Replace(staged,target,null);
        try {
            using var locked=File.OpenRead(target);
            if(!UpdateCatalog.VerifyFile(target,file))throw new InvalidDataException();
            var ready=launch();
            if(ready==true)return Outcome.Updated;
            // Never terminate a live process that was merely slow to start.
            if(ready==null)return Outcome.Unconfirmed;
        } catch (Exception) { /* The new binary failed validation or startup. */ }
        string restore=target+"."+Guid.NewGuid().ToString("N");
        File.Copy(backup,restore);
        if(!Same(backup,restore))throw new InvalidDataException();
        File.Replace(restore,target,null);
        return Outcome.Restored;
    }
    internal static bool? Boot(string path,Action<int>? started=null)
    {
        var nonce=Guid.NewGuid().ToString("N");
        using var ready=new EventWaitHandle(false,EventResetMode.ManualReset,EventName(nonce));
        using var child=Process.Start(new ProcessStartInfo(path){
            UseShellExecute=false,WorkingDirectory=Home,ArgumentList={"--after-update",nonce}
        });
        if(child==null)return false;
        started?.Invoke(child.Id);
        for(int i=0;i<100;i++){
            if(ready.WaitOne(200))return true;
            if(child.HasExited)return false;
        }
        return null;
    }
}
