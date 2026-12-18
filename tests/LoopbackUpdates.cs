// SPDX-License-Identifier: MPL-2.0
using System.Collections.Concurrent;
using System.IO;
using System.Net.Http;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using Watch;

// Real TLS over loopback, no DNS or certificate-store modifications.
// Only this test assembly has the private CA and the loopback socket factory.
internal sealed class LoopbackUpdates:IDisposable
{
    internal const string Host="updates.example.invalid";
    internal const string Origin="https://"+Host+"/feed/";
    internal sealed record Reply(byte[] Body,int Status=200,string Extra="",long? Size=null,
        bool Hold=false,string? FilePath=null);
    internal volatile Func<string,Reply> Respond=_=>new([],404);
    internal readonly ConcurrentQueue<string> Requests=new();
    internal int UnexpectedHeaders;
    readonly TcpListener listener=new(IPAddress.Loopback,0);
    readonly CancellationTokenSource done=new();
    readonly X509Certificate2 ca,certificate;
    readonly Task worker;
    readonly ConcurrentBag<Task> sessions=new();
    readonly IPEndPoint endpoint;

    public LoopbackUpdates(){
        var now=DateTimeOffset.UtcNow;
        using var issuer=RSA.Create(2048);
        var root=new CertificateRequest("CN=Helper Test Root",issuer,HashAlgorithmName.SHA256,RSASignaturePadding.Pkcs1);
        root.CertificateExtensions.Add(new X509BasicConstraintsExtension(true,false,0,true));
        root.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.KeyCertSign,true));
        ca=root.CreateSelfSigned(now.AddDays(-1),now.AddDays(1));
        using var server=RSA.Create(2048);
        var leaf=new CertificateRequest("CN="+Host,server,HashAlgorithmName.SHA256,RSASignaturePadding.Pkcs1);
        var san=new SubjectAlternativeNameBuilder();
        san.AddDnsName(Host);
        leaf.CertificateExtensions.Add(san.Build());
        leaf.CertificateExtensions.Add(new X509BasicConstraintsExtension(false,false,0,true));
        leaf.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(new OidCollection{new("1.3.6.1.5.5.7.3.1")},true));
        using var cert=leaf.Create(ca,now.AddHours(-2),now.AddHours(2),RandomNumberGenerator.GetBytes(16));
        // Windows Schannel needs a named temporary private key. This import is not
        // added to a trust store. Dispose releases the key; clear the PKCS#12 bytes.
        using var withKey=cert.CopyWithPrivateKey(server);
        byte[] pfx=withKey.Export(X509ContentType.Pfx);
        try{certificate=X509CertificateLoader.LoadPkcs12(pfx,null,X509KeyStorageFlags.UserKeySet);}
        finally{CryptographicOperations.ZeroMemory(pfx);}
        listener.Start();endpoint=(IPEndPoint)listener.LocalEndpoint;
        worker=Task.Run(Accept);
    }
    internal ReleaseSource Feed(UpdateCatalog store,bool trusted=true,string address=Origin)=>
        new(address,store,()=>{
            var chain=new X509ChainPolicy{
                TrustMode=X509ChainTrustMode.CustomRootTrust,RevocationMode=X509RevocationMode.NoCheck,
                DisableCertificateDownloads=true
            };
            if(trusted)chain.CustomTrustStore.Add(ca);
            return new SocketsHttpHandler{
                UseProxy=false,
                SslOptions=new SslClientAuthenticationOptions{CertificateChainPolicy=chain},
                ConnectCallback=async (context,token)=>{
                    if(context.DnsEndPoint.Port!=443 || !context.DnsEndPoint.Host.EndsWith(".example.invalid",StringComparison.Ordinal))
                        throw new InvalidOperationException("Unrecognized test host");
                    var socket=new Socket(AddressFamily.InterNetwork,SocketType.Stream,ProtocolType.Tcp);
                    try{
                        await socket.ConnectAsync(endpoint,token);
                        return new NetworkStream(socket,true);
                    }catch{socket.Dispose();throw;}
                }
            };
        });
    async Task Accept(){
        try{
            while(!done.IsCancellationRequested){
                var client=await listener.AcceptTcpClientAsync(done.Token);
                sessions.Add(Serve(client));
            }
        }catch(Exception)when(done.IsCancellationRequested){}
    }
    async Task Serve(TcpClient client){
        using(client)
        using(var tls=new SslStream(client.GetStream(),false))
        using(var timer=CancellationTokenSource.CreateLinkedTokenSource(done.Token)){
            timer.CancelAfter(TimeSpan.FromSeconds(30));
            var token=timer.Token;
            try{
                await tls.AuthenticateAsServerAsync(new SslServerAuthenticationOptions{ServerCertificate=certificate},token);
                using var reader=new StreamReader(tls,Encoding.ASCII,false,1024,true);
                var first=await reader.ReadLineAsync(token);
                if(first==null)return;
                var parts=first.Split(' ');
                if(parts is not ["GET",_, "HTTP/1.1"])throw new InvalidOperationException("Unexpected request");
                bool host=false;
                while(await reader.ReadLineAsync(token) is {Length:>0} line){
                    if(line.Equals("Host: "+Host,StringComparison.OrdinalIgnoreCase))host=true;
                    else if(!line.Equals("Cache-Control: no-cache",StringComparison.OrdinalIgnoreCase))
                        Interlocked.Increment(ref UnexpectedHeaders);
                }
                if(!host)Interlocked.Increment(ref UnexpectedHeaders);
                var path=parts[1];
                Requests.Enqueue(path);
                var reply=Respond(path);
                var length=reply.Size??(reply.FilePath==null?reply.Body.Length:new FileInfo(reply.FilePath).Length);
                var header=$"HTTP/1.1 {reply.Status} Response\r\nContent-Length: {length}\r\nConnection: close\r\n{reply.Extra}\r\n";
                await tls.WriteAsync(Encoding.ASCII.GetBytes(header),token);
                if(reply.FilePath!=null){
                    await using var file=File.OpenRead(reply.FilePath);
                    await file.CopyToAsync(tls,token);
                }else await tls.WriteAsync(reply.Body,token);
                if(reply.Hold)await Task.Delay(Timeout.Infinite,token);
            }catch(Exception ex)when(ex is IOException or AuthenticationException or OperationCanceledException or SocketException){}
        }
    }
    public void Dispose(){
        done.Cancel();listener.Stop();
        try{
            worker.GetAwaiter().GetResult();
            Task.WhenAll(sessions.ToArray()).GetAwaiter().GetResult();
        }finally{certificate.Dispose();ca.Dispose();done.Dispose();}
    }
}
