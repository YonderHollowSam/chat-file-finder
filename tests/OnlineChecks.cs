// SPDX-License-Identifier: MPL-2.0
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using CodexLaunch;
using Watch;
using Reply=LoopbackUpdates.Reply;

internal static class OnlineChecks
{
    const string Manifest="/feed/catalog.json";
    internal static async Task Run(Launcher launcher,string tmp,Action<bool,string> ok,Action<System.Windows.FrameworkElement,string> capture)
    {
        using var tls=new LoopbackUpdates();
        using var signing=ECDsa.Create(ECCurve.NamedCurves.nistP256);
        string home=Directory.CreateDirectory(Path.Combine(tmp,"online-fixture")).FullName;
        var cache=new UpdateCatalog(home,Convert.ToBase64String(signing.ExportSubjectPublicKeyInfo()));
        string prefs=Path.Combine(home,"choice.txt"),target=Path.Combine(home,"helper.pending");
        var remote=tls.Feed(cache);
        var local=new ReleaseSource(null,cache,()=>throw new Exception("Local mode created HTTP handler"));
        byte[] payload="example data"u8.ToArray();
        var release=new ReleaseFile("9.0.0",payload.Length,Convert.ToHexString(SHA256.HashData(payload)));
        byte[] Signed(long seq,ReleaseFile? file,DateTimeOffset? expires=null){
            var now=DateTimeOffset.UtcNow;
            var message=new Catalog(UpdateCatalog.Product,seq,now.AddMinutes(-5),expires??now.AddDays(1),new(),file);
            var data=JsonSerializer.SerializeToUtf8Bytes(message);
            var env=new Envelope(Convert.ToBase64String(data),Convert.ToBase64String(signing.SignData(data,HashAlgorithmName.SHA256)));
            return JsonSerializer.SerializeToUtf8Bytes(env);
        }
        async Task Reject(Func<Task> request,string name){
            try{await request();throw new Exception("Unexpected success: "+name);}
            catch(Exception ex)when(ex is InvalidDataException or HttpRequestException or CryptographicException or JsonException or IOException or OperationCanceledException){
                ok(true,name);
            }
        }
        static async Task Until(Func<bool> ready){
            var started=Stopwatch.StartNew();
            while(!ready()){
                if(started.Elapsed.TotalSeconds>20)throw new TimeoutException();
                await Task.Delay(25);
            }
        }
        var good=Signed(10,release);
        tls.Respond=_=>new(good);
        await Reject(()=>tls.Feed(cache,false).Check(default),"reject untrusted local TLS chain");
        await Reject(()=>tls.Feed(cache,true,"https://wrong.example.invalid/feed/").Check(default),"reject wrong TLS hostname");
        ok(tls.Requests.IsEmpty,"TLS errors transmit no HTTP requests");
        using(var ui=new UpdateController(launcher,local,remote,prefs)){
            ok(!ui.Online && ui.Auto && ui.Address==LoopbackUpdates.Origin,"configured HTTPS remains opt-in");
            ui.Configure(false,true);
            ui.Tick(DateTimeOffset.UtcNow.AddDays(1));
            ok(tls.Requests.IsEmpty && ui.Next==null,"manual-only sends nothing until requested");
            using(var activity=new System.Diagnostics.Activity("private-test-context").Start()){
                activity.AddBaggage("sample","private");
                await ui.CheckAsync(true);
            }
            ok(ui.Verified && ui.CanUpdate && tls.Requests.SequenceEqual([Manifest]),"manual HTTPS checks metadata only");
            var window=new Updates(ui){Left=-2600,Top=-1500,WindowStartupLocation=System.Windows.WindowStartupLocation.Manual,ShowActivated=false};
            window.Render();window.Show();await Task.Delay(80);
            ok(window.Apply.IsEnabled && window.Online.IsChecked==true && window.Origin.Text==LoopbackUpdates.Origin,"verified offer and source in UI");
            capture((System.Windows.FrameworkElement)window.Content,"updates-online");
            LanguagePack.Apply(true,false);ui.LanguageChanged();
            await Until(()=>!ui.Working);
            window.Render();
            ok(window.NextCheck.Text.Contains("Manual") && window.Apply.IsEnabled &&
                !window.Compatible.Text.Any(c=>c>='一'&&c<='龥') && tls.Requests.Count==1,"English source and status without a second network check");
            capture((System.Windows.FrameworkElement)window.Content,"updates-online-en");
            LanguagePack.Apply(false,false);window.Close();
            ui.Configure(false,false);
            ok(!ui.CanUpdate && !ui.Online && ui.Current==null,"switching source invalidates the install offer");
            ui.Configure(true,true);
            await Until(()=>!ui.Working);
            int start=tls.Requests.Count;
            ok(start==2 && ui.Next!=null && ui.CanUpdate,"automatic opt-in checks once");
            var next=ui.Next!.Value;
            ui.Tick(next.AddSeconds(-1));
            ok(tls.Requests.Count==start,"no check before deadline");
            ui.Tick(next);ui.Tick(next);
            await Until(()=>!ui.Working);
            ok(tls.Requests.Count==start+1 && tls.Requests.All(x=>x==Manifest),"six-hour tick and overlapping tick issue one GET");
            tls.Respond=_=>new([],503);
            await ui.CheckAsync(true);
            ok(!ui.Verified && !ui.CanUpdate && cache.Cached()?.Sequence==10,"unavailable source keeps cache but disables stale offer");
            int count=tls.Requests.Count;
            tls.Respond=_=>new([1],Size:512,Hold:true);
            var pending=ui.CheckAsync(true);
            await Until(()=>tls.Requests.Count>count);
            var cancelView=new Updates(ui);
            cancelView.Render();
            ok(cancelView.CancelAction.Visibility==System.Windows.Visibility.Visible && !cancelView.Apply.IsEnabled,"cancel visible during an interrupted check");
            cancelView.CancelAction.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
            await pending;cancelView.Close();
            ok(!ui.Working && !ui.CanUpdate && cache.Cached()?.Sequence==10,"cancel interrupted catalog without replacing cache");
        }
        using(var changed=new UpdateController(launcher,local,tls.Feed(cache,true,"https://other.example.invalid/feed/"),prefs))
            ok(!changed.Online,"no inherited consent on a new origin");
        using(var same=new UpdateController(launcher,local,remote,prefs)){
            ok(same.Online && same.Auto,"same-origin consent remembered");
            tls.Respond=_=>new(good);
            same.Start();await Until(()=>!same.Working);
            ok(same.CanUpdate,"automatic startup verification");
            same.Configure(false,false);
        }
        using(var disabled=new UpdateController(launcher,local,remote,prefs)){
            int count=tls.Requests.Count;
            disabled.Start();await Until(()=>!disabled.Working);
            ok(!disabled.Online && !disabled.Auto && count==tls.Requests.Count,"revoked consent persists across startup");
        }
        int before=tls.Requests.Count;
        tls.Respond=_=>new([],302,"Location: /feed/elsewhere\r\n");
        await Reject(()=>remote.Check(default),"no redirect");
        ok(tls.Requests.Count==before+1,"redirect did not trigger second request");
        tls.Respond=_=>new(good,Extra:"Content-Encoding: gzip\r\n");
        await Reject(()=>remote.Check(default),"compressed catalog rejected");
        tls.Respond=_=>new(good,Size:UpdateCatalog.Limit+1);
        await Reject(()=>remote.Check(default),"oversized response rejected");
        tls.Respond=_=>new(Signed(9,release));
        await Reject(()=>remote.Check(default),"reject signed sequence rollback via TLS");
        tls.Respond=_=>new(Signed(11,release,DateTimeOffset.UtcNow.AddMinutes(-1)));
        await Reject(()=>remote.Check(default),"reject expired catalog via TLS");
        var envelope=JsonSerializer.Deserialize<Envelope>(good)!;
        var bad=JsonSerializer.SerializeToUtf8Bytes(envelope with{Signature=Convert.ToBase64String(new byte[64])});
        tls.Respond=_=>new(bad);
        await Reject(()=>remote.Check(default),"reject bad manifest signature via TLS");
        ok(cache.Cached()?.Sequence==10,"last valid manifest preserved after errors");
        await File.WriteAllTextAsync(target,"previous");
        tls.Respond=path=>path==Manifest?new(good):new(payload[..2],Size:payload.Length);
        await Reject(()=>remote.Stage(release,target,default),"reject interrupted binary");
        tls.Respond=path=>path==Manifest?new(good):new(new byte[payload.Length]);
        await Reject(()=>remote.Stage(release,target,default),"reject altered binary of same size");
        var large=new ReleaseFile("9.1.0",1024*1024,release.Sha256);
        var latest=Signed(11,large);
        before=tls.Requests.Count;
        tls.Respond=path=>path==Manifest?new(latest):new(new byte[600000],Size:large.Size,Hold:true);
        await Reject(()=>remote.Stage(release,target,default),"changed offer needs new confirmation");
        ok(tls.Requests.Count==before+1 && tls.Requests.Last()==Manifest,"changed offer stops before binary request");
        using var cancel=new CancellationTokenSource(TimeSpan.FromSeconds(8));
        long received=0;
        var meter=new Progress<long>(value=>{received=value;cancel.Cancel();});
        await Reject(()=>remote.Stage(large,target,cancel.Token,meter),"cancel mid-transfer");
        ok(received>0 && received<large.Size && File.ReadAllText(target)=="previous" && !Directory.EnumerateFiles(home,"*.tmp").Any(),"progress reported, staging retained, no partial files");
        var only=Signed(12,null);
        tls.Respond=_=>new(only);
        ok((await remote.Check(default)).Release==null && cache.Cached()?.Sequence==12,"compatibility-only update accepted");
        ok(tls.UnexpectedHeaders==0 && tls.Requests.All(p=>p==Manifest || p=="/feed/"+ReleaseSource.AssetName(release)),
            "request audit limited to approved paths, Host and cache control");
    }
}
