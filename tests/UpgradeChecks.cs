// SPDX-License-Identifier: MPL-2.0
using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using System.Diagnostics;
using System.Windows.Automation;
using Watch;
using WatchDesktop;
using CodexLaunch;

static class UpgradeChecks
{
    public static void Unit(Action<bool,string> check)
    {
        check(UpdateCatalog.SafeHome("")==null && UpdateCatalog.SafeHome(".")==null &&
            UpdateCatalog.SafeHome(@"\\server\folder")==null,"no fallback to relative or network cache");
        var folder=Directory.CreateTempSubdirectory("helper-signature-test-");
        try {
            using var signer=ECDsa.Create(ECCurve.NamedCurves.nistP256);
            var store=new UpdateCatalog(folder.FullName,Convert.ToBase64String(signer.ExportSubjectPublicKeyInfo()));
            var now=DateTimeOffset.UtcNow;
            string hash=new('A',64);
            var valid=new Catalog(UpdateCatalog.Product,10,now,now.AddDays(1),
                new(){{"40.1.2.3",hash}},new("4.1.0",128,hash));
            byte[] Sign(Catalog c){
                var body=JsonSerializer.SerializeToUtf8Bytes(c);
                return JsonSerializer.SerializeToUtf8Bytes(new Envelope(Convert.ToBase64String(body),
                    Convert.ToBase64String(signer.SignData(body,HashAlgorithmName.SHA256))));
            }
            void Reject(Action a,string label){
                bool rejected=false;
                try{a();}catch(Exception ex) when(ex is InvalidDataException or CryptographicException or JsonException or FormatException){rejected=true;}
                check(rejected,label);
            }
            var data=Sign(valid);
            Reject(()=>store.Accept("""{"Payload":null,"Signature":null}"""u8.ToArray(),now),"null catalog envelope");
            var extra=System.Text.Encoding.UTF8.GetBytes("""{"Payload":"ignore","""+System.Text.Encoding.UTF8.GetString(data)[1..]);
            Reject(()=>store.Accept(extra,now),"duplicate catalog field rejected");
            var c=store.Accept(data,now);
            check(store.Cached()?.Sequence==10,"signature and cache");
            check(store.Accept(data,now).Sequence==10,"same signed catalog idempotent");
            check(StockInstall.Classify("40.1.2.3",hash,c)=="签名兼容表","new core via signed list");
            check(StockInstall.Classify("40.1.2.4",hash,c)=="沿用已验证核心","same core new bundle");
            check(StockInstall.Classify("40.1.2.4",new string('F',64),c)=="","unknown hash blocked");
            check(StockInstall.Classify("40.1.2.3",new string('B',64),c)=="","version cannot override digest");
            Reject(()=>UpdateCatalog.Local().Validate(data,now),"untrusted signing key");
            var wrapped=JsonSerializer.Deserialize<Envelope>(data)!;
            var forged=wrapped with {Payload=Convert.ToBase64String(JsonSerializer.SerializeToUtf8Bytes(valid with{Sequence=99}))};
            Reject(()=>store.Accept(JsonSerializer.SerializeToUtf8Bytes(forged),now),"payload tampering");
            Reject(()=>store.Accept(Sign(valid with{Sequence=9}),now),"replay older sequence");
            Reject(()=>store.Accept(Sign(valid with{Release=null}),now),"same sequence changed contents");
            Reject(()=>store.Accept(Sign(valid with{Product="other"}),now),"wrong app or platform");
            Reject(()=>store.Accept(Sign(valid with{Product="legacy/win-x64/1"}),now),"new brand rejects a separate update channel");
            Reject(()=>store.Validate(data,now.AddDays(2)),"expired catalog");
            Reject(()=>store.Validate(data,now.AddDays(-1)),"future catalog");
            Reject(()=>store.Validate(Sign(valid with{Expires=now.AddDays(100)}),now),"excessive lifetime");
            Reject(()=>store.Validate(Sign(valid with{Release=new("3.0.0",long.MaxValue,hash)}),now),"oversize download");
            Reject(()=>store.Validate(Sign(valid with{Release=new("3.0.0",2,"bad")}),now),"malformed digest");
            Reject(()=>store.Validate(new byte[UpdateCatalog.Limit+1],now),"oversize metadata");
            check(store.Cached()?.Sequence==10,"rejection leaves good cache");
            check(store.Accept(Sign(valid with{Sequence=11,Release=null}),now).Release==null,"compatibility-only manifest");
            check(Versions.Newer("2.2.0","2.2.0-preview.22") && Versions.Newer("2.2.0-preview.10","2.2.0-preview.2"),"version comparison");
            check(!Versions.Newer("2.1.0","2.2.0-preview.1") && !Versions.Newer("2.2.0","2.2.0"),"no downgrade or reinstall");
            Reject(()=>Versions.Parse("../setup.exe"),"unsafe version");
            foreach(var bad in new[]{"http://example.org/","https://user@example.org/","https://127.0.0.1/","https://example.org/?id=a","file:///bad/","https://private.local/","https://a.example/a/../b/","https://a.example/%2f/","https://a.example//","https://a.example:8080/","https://a.example/path#fragment"})
                Reject(()=>ReleaseSource.ValidateRoot(bad),"invalid source");
            var good=new ReleaseFile("9.0.0",3,Convert.ToHexString(SHA256.HashData("abc"u8)));
            check(UpdateCatalog.Matches(new MemoryStream("abc"u8.ToArray()),good),"asset digest");
            check(!UpdateCatalog.Matches(new MemoryStream("abd"u8.ToArray()),good),"changed byte");
            check(!UpdateCatalog.Matches(new MemoryStream("ab"u8.ToArray()),good),"truncated file");
        } finally {folder.Delete(true);}
    }

    // A private sandbox. No process on the host is terminated or replaced.
    public static int Run(string? previous)
    {
        var pkg=Install.Find()??throw new InvalidOperationException("No package");
        var check=new StockInstall(pkg.Root).Inspect();
        Console.WriteLine($"Package {pkg.Version} · {check.Reason} · allowed={check.Allowed}");
        if(!check.Allowed)return 1;
        Console.WriteLine("live task guard="+UpdateInstall.Busy());
        var folder=Directory.CreateTempSubdirectory("helper-swap-qa-");
        try {
            using var host=new LoopbackUpdates();
            var store=new UpdateCatalog(folder.FullName,UpdateCatalog.PublicKey);
            var network=host.Feed(store);
            var manifest=File.ReadAllBytes(Path.Combine(ReleaseSource.Folder,"catalog.json"));
            var signed=store.Validate(manifest,DateTimeOffset.UtcNow);
            var release=signed.Release??throw new InvalidDataException();
            string asset=ReleaseSource.AssetName(release);
            host.Respond=path=>path switch{
                "/feed/catalog.json"=>new(manifest),
                _ when path=="/feed/"+asset=>new([],FilePath:Path.Combine(ReleaseSource.Folder,asset)),
                _=>new([],404)
            };
            if(network.Check(default).GetAwaiter().GetResult().Release!=release || host.Requests.Count!=1)
                throw new InvalidDataException();
            Console.WriteLine("PASS signed HTTPS manifest, no unconfirmed EXE download");
            var offline=new ReleaseSource(null,store,()=>throw new InvalidOperationException());
            string file=Path.Combine(folder.FullName,"ChatFileFinder.exe"), backup=file+".old", staged=file+".pending";
            if(previous==null)File.WriteAllBytes(file,"test placeholder"u8.ToArray());
            else File.Copy(previous,file);
            File.Copy(file,backup);
            var initial=Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(file)));
            offline.Stage(release,staged,default).GetAwaiter().GetResult();
            if(!UpdateCatalog.VerifyFile(staged,release))throw new InvalidDataException();
            File.Delete(staged);
            Console.WriteLine("PASS local-only staging still available");
            foreach(bool success in new[]{false,true}) {
                var meter=new Measured();
                network.Stage(release,staged,default,meter).GetAwaiter().GetResult();
                if(meter.Bytes!=release.Size || !UpdateCatalog.VerifyFile(staged,release))throw new InvalidDataException();
                Console.WriteLine($"PASS streamed HTTPS update and digest, bytes={meter.Bytes}");
                var outcome=UpdateInstall.Swap(file,staged,backup,release,()=>{
                    if(!success)return false;
                    try {return BootAndExit(file);}
                    catch(Exception e){ Console.WriteLine("QA start error "+e.GetType().Name+" "+e.HResult+" "+e.TargetSite?.Name);throw; }
                });
                Console.WriteLine("Test outcome "+outcome);
                if(success ? !UpdateCatalog.VerifyFile(file,release) :
                   Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(file)))!=initial)
                    throw new InvalidOperationException();
                Console.WriteLine("PASS signed package "+outcome);
            }
            if(host.UnexpectedHeaders!=0 || host.Requests.Count!=5 || host.Requests.Count(x=>x=="/feed/"+asset)!=2)
                throw new InvalidDataException("Unexpected request trace");
            Console.WriteLine("PASS real-package request privacy and confirmation sequence");
            return 0;
        } finally {folder.Delete(true);}
    }
    sealed class Measured:IProgress<long>{
        public long Bytes;
        public void Report(long value){
            if(value<=Bytes)throw new InvalidDataException();
            Bytes=value;
        }
    }
    static bool BootAndExit(string path){
        int pid=0;
        var result=UpdateInstall.Boot(path,p=>pid=p);
        Console.WriteLine($"Boot acknowledged={result}, PID received={pid!=0}");
        if(pid==0)return false;
        using var child=Process.GetProcessById(pid);
        _=child.SafeHandle; // Keep the handle across an immediate exit from the QA window.
        if(!string.Equals(child.MainModule!.FileName,path,StringComparison.OrdinalIgnoreCase))return false;
        try {
            for(int i=0;i<50 && child.MainWindowHandle==IntPtr.Zero;i++){Thread.Sleep(100);child.Refresh();}
            var ui=AutomationElement.FromHandle(child.MainWindowHandle);
            var exit=ui.FindFirst(TreeScope.Descendants,new PropertyCondition(AutomationElement.AutomationIdProperty,"ExitButton"));
            ((InvokePattern)exit.GetCurrentPattern(InvokePattern.Pattern)).Invoke();
            if(result!=true || !child.WaitForExit(10000) || child.ExitCode!=0)return false;
            Console.WriteLine("PASS candidate UI acknowledged startup and exited");
            return true;
        }finally{if(!child.HasExited)child.Kill();}
    }
}
