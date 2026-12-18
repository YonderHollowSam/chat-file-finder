// SPDX-License-Identifier: MPL-2.0
using System.Net;
using System.Net.Http.Headers;
using System.Reflection;
using System.Text.RegularExpressions;

namespace Watch;

public sealed class ReleaseSource
{
    public static string OnlineRoot {get;}=typeof(ReleaseSource).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
        .FirstOrDefault(a=>a.Key=="UpdateBase")?.Value??"";
    public static readonly string Folder=Path.Combine(AppContext.BaseDirectory,"updates");
    readonly Uri? remote;
    readonly UpdateCatalog? customStore;
    readonly Func<SocketsHttpHandler> createHandler;
    internal string Address=>remote?.AbsoluteUri??"";
    internal UpdateCatalog Store=>customStore??UpdateCatalog.Local();

    public ReleaseSource(bool online):this(online?OnlineRoot:null,null,()=>new SocketsHttpHandler()){}
    // Construction from the desktop always uses the compiled-in origin and the system TLS trust store.
    internal ReleaseSource(string? origin,UpdateCatalog? catalog,Func<SocketsHttpHandler> factory)
    {
        if(origin!=null)remote=ValidateRoot(origin);
        customStore=catalog;
        createHandler=factory;
    }

    public static Uri ValidateRoot(string origin)
    {
        // Validate the original string before Uri can normalize path traversal or escapes.
        if(string.IsNullOrEmpty(origin) || origin.Length>512 ||
           !Regex.IsMatch(origin,@"\Ahttps://(?:[a-zA-Z0-9](?:[a-zA-Z0-9-]{0,61}[a-zA-Z0-9])?\.)+[a-zA-Z]{2,63}/(?:[A-Za-z0-9_-][A-Za-z0-9_.-]*/)*\z",
               RegexOptions.CultureInvariant,TimeSpan.FromMilliseconds(100)) ||
           !Uri.TryCreate(origin,UriKind.Absolute,out var url) || url.HostNameType!=UriHostNameType.Dns ||
           url.IsLoopback || !url.IsDefaultPort || url.Host.EndsWith(".localhost",StringComparison.OrdinalIgnoreCase) ||
           url.Host.EndsWith(".local",StringComparison.OrdinalIgnoreCase))throw new InvalidDataException();
        return url;
    }
    public static string AssetName(ReleaseFile release)=>release.Sha256.ToLowerInvariant()+".exe";

    HttpClient Client()
    {
        var handler=createHandler();
        handler.AllowAutoRedirect=false;
        handler.UseCookies=false;
        handler.Credentials=null;
        handler.DefaultProxyCredentials=null;
        handler.PreAuthenticate=false;
        handler.ActivityHeadersPropagator=null;
        handler.AutomaticDecompression=DecompressionMethods.None;
        handler.ConnectTimeout=TimeSpan.FromSeconds(10);
        handler.MaxResponseHeadersLength=32;
        handler.MaxResponseDrainSize=0;
        return new HttpClient(handler){Timeout=Timeout.InfiniteTimeSpan};
    }

    async Task Copy(string name,Stream destination,long max,CancellationToken cancel,IProgress<long>? progress=null)
    {
        bool manifest=name=="catalog.json";
        if(!manifest && !Regex.IsMatch(name,@"\A[a-f0-9]{64}\.exe\z"))throw new InvalidDataException();
        cancel.ThrowIfCancellationRequested();
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(cancel);
        timeout.CancelAfter(manifest?TimeSpan.FromSeconds(15):TimeSpan.FromMinutes(5));
        var token=timeout.Token;
        using var client=remote==null?null:Client();
        using var request=remote==null?null:new HttpRequestMessage(HttpMethod.Get,new Uri(remote,name));
        if(request!=null && manifest)request.Headers.CacheControl=new CacheControlHeaderValue{NoCache=true};
        using var response=client==null?null:await client.SendAsync(request!,HttpCompletionOption.ResponseHeadersRead,token).ConfigureAwait(false);
        if(response!=null){
            if(response.StatusCode!=HttpStatusCode.OK)throw new HttpRequestException("Update source unavailable",null,response.StatusCode);
            var headers=response.Content.Headers;
            if(headers.ContentEncoding.Count!=0 || headers.ContentRange!=null ||
                (headers.ContentLength is long length && (length<=0 || length>max || (!manifest && length!=max))))
                throw new InvalidDataException();
        }
        var path=Path.Combine(Folder,name);
        if(response==null){
            if(!Directory.Exists(Folder))throw new DirectoryNotFoundException();
            if(!LocalPath.DirectoryAllowed(Folder) || (File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0)throw new InvalidDataException();
        }
        using Stream source=response==null?File.OpenRead(path):await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
        var chunk=new byte[65536];
        long total=0,last=0;
        while(true){
            int read=await source.ReadAsync(chunk,token).ConfigureAwait(false);
            if(read==0)break;
            total+=read;
            if(total>max)throw new InvalidDataException();
            await destination.WriteAsync(chunk.AsMemory(0,read),token).ConfigureAwait(false);
            if(progress!=null && (total==max || total-last>=512*1024)){
                last=total;
                progress.Report(total);
            }
        }
        token.ThrowIfCancellationRequested();
        if(total==0 || (!manifest && total!=max))throw new InvalidDataException();
    }
    public async Task<Catalog> Check(CancellationToken cancel)
    {
        using var data=new MemoryStream();
        await Copy("catalog.json",data,UpdateCatalog.Limit,cancel).ConfigureAwait(false);
        return Store.Accept(data.ToArray(),DateTimeOffset.UtcNow,cancel);
    }

    // Re-read on confirmation. A changed offer, withdrawn release, or expired catalog must
    // never authorize downloading a different file than the user selected.
    public async Task Stage(ReleaseFile file,string target,CancellationToken cancel,IProgress<long>? progress=null)
    {
        if(!Versions.Newer(file.Version,Versions.Current) || !LocalPath.DrivePath(target) ||
            !LocalPath.DirectoryAllowed(Path.GetDirectoryName(target)))throw new InvalidDataException();
        if((await Check(cancel).ConfigureAwait(false)).Release!=file)throw new OfferChangedException();
        var tmp=target+"."+Guid.NewGuid().ToString("N");
        bool created=false;
        try{
            cancel.ThrowIfCancellationRequested();
            await using(var output=new FileStream(tmp,FileMode.CreateNew,FileAccess.Write,FileShare.None,65536,FileOptions.Asynchronous)){
                created=true;
                await Copy(AssetName(file),output,file.Size,cancel,progress).ConfigureAwait(false);
            }
            cancel.ThrowIfCancellationRequested();
            if(!UpdateCatalog.VerifyFile(tmp,file))throw new InvalidDataException();
            if(Store.Cached()?.Release!=file)throw new OfferChangedException();
            cancel.ThrowIfCancellationRequested();
            File.Move(tmp,target,true);
            created=false;
        }finally{if(created)File.Delete(tmp);}
    }
}

public sealed class OfferChangedException:IOException { }
