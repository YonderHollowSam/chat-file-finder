// SPDX-License-Identifier: MPL-2.0
using System.Text.Json;

namespace Watch;

public sealed record History(UsageItem[] Rows,int Files,int Unreadable,int Skipped,bool Capped)
{
    public static History Read(ISessionSource profile,DateTimeOffset since,CancellationToken token,IProgress<int>? progress=null)
    {
        token.ThrowIfCancellationRequested();
        var root=Path.Combine(profile.Home,"sessions");
        if(!profile.CanReadSessions(root) || !SessionFiles.UnlinkedDirectory(profile.Home,root))return new([],0,1,0,false);
        var options=new EnumerationOptions {RecurseSubdirectories=true,IgnoreInaccessible=true,AttributesToSkip=FileAttributes.ReparsePoint};
        var paths=Directory.EnumerateFiles(root,"rollout-*.jsonl",options)
            .Select(p=>{token.ThrowIfCancellationRequested();return p;})
            .Where(p=>File.GetLastWriteTimeUtc(p)>=since.UtcDateTime)
            .OrderByDescending(File.GetLastWriteTimeUtc).Take(301).ToArray();
        int files=0,unreadable=0,skipped=0;
        bool capped=paths.Length>300;
        var ambiguous=new HashSet<string>();
        var rows=new Dictionary<string,UsageItem>();
        byte[] block=new byte[128*1024];
        foreach(var path in paths.Take(300)){
            token.ThrowIfCancellationRequested();
            if(rows.Count>=50000){capped=true;break;}
            try{
                if(!SessionFiles.UnlinkedDirectory(root,Path.GetDirectoryName(path)!) ||
                    (File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0){unreadable++;continue;}
                using var file=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete,4096,FileOptions.SequentialScan);
                using var header=SessionFiles.Header(file);
                var owner=Parsing.Header(header.RootElement,profile.Id+"/file/"+Safe.Token(path),profile.PosixPaths);
                if(owner==null || owner.Thread=="" || !path.EndsWith("-"+owner.Thread+".jsonl",profile.PosixPaths?StringComparison.Ordinal:StringComparison.OrdinalIgnoreCase)){
                    unreadable++;continue;
                }
                var reader=new LineBuffer();
                void Accept(ReadOnlyMemory<byte> line){
                    if(line.Span.IndexOf("\"token_usage_record\""u8)<0)return;
                    try{
                        using var doc=JsonDocument.Parse(line);
                        if(Parsing.Rollout(doc.RootElement,owner,true) is not { Kind:Signal.Usage } e || e.At<since)return;
                        if(e.Response=="" || e.Turn=="" || Tokens.Parse(doc.RootElement.GetProperty("payload")) is not {} tokens){
                            skipped++;return;
                        }
                        var item=new UsageItem(e,tokens);
                        if(ambiguous.Contains(e.Response))return;
                        if(rows.TryGetValue(e.Response,out var prior) && UsageBook.Conflict(prior,item)){
                            rows.Remove(e.Response);ambiguous.Add(e.Response);skipped++;return;
                        }
                        if(rows.Count>=50000){capped=true;return;}
                        rows.TryAdd(e.Response,item);
                    }catch(JsonException){skipped++;}
                }
                file.Position=0;
                long end=file.Length;
                while(file.Position<end){
                    token.ThrowIfCancellationRequested();
                    if(rows.Count>=50000){capped=true;break;}
                    int n=file.Read(block,0,(int)Math.Min(block.Length,end-file.Position));
                    if(n==0)break;
                    reader.FeedBlock(block.AsMemory(0,n),Accept);
                }
                skipped+=reader.Dropped;files++;
            }catch(Exception ex)when(ex is IOException or UnauthorizedAccessException or JsonException or KeyNotFoundException or InvalidOperationException){
                unreadable++;
            }
            progress?.Report(100*(files+unreadable)/Math.Min(paths.Length,300));
        }
        return new(rows.Values.ToArray(),files,unreadable,skipped,capped);
    }
}
