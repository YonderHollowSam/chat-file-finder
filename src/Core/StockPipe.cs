// SPDX-License-Identifier: MPL-2.0
using System.IO.Pipes;
using System.Text.Json;

namespace Watch;

public static class StockPipe
{
    public static string Name(Profile p)=>Bridge.Name(p)+"-stock";
    public static async Task Listen(Profile profile,Action<Sample> post,CancellationToken token)
    {
        if(profile.Manual || profile.Wsl)return;
        var name=Name(profile);
        while(!token.IsCancellationRequested) {
            try {
                await using var pipe=new NamedPipeServerStream(name,PipeDirection.In,1,
                    PipeTransmissionMode.Byte,PipeOptions.Asynchronous|PipeOptions.CurrentUserOnly);
                await pipe.WaitForConnectionAsync(token);
                if(!Bridge.StockClient(pipe))continue;
                using var timeout=CancellationTokenSource.CreateLinkedTokenSource(token);
                timeout.CancelAfter(1500);
                byte[] data=new byte[8192]; int used=0;
                try {
                    while(used<data.Length) {
                        int n=await pipe.ReadAsync(data.AsMemory(used),timeout.Token);
                        if(n==0) break;
                        used+=n;
                    }
                    if(used>0 && used<data.Length && JsonSerializer.Deserialize<Sample>(data.AsSpan(0,used)) is { } s && s.Valid())post(s);
                }finally{Array.Clear(data);}
            } catch(OperationCanceledException) when(token.IsCancellationRequested) {break;}
              catch(Exception){await Task.Delay(100);}
        }
    }
    public static async Task<bool> Send(string name,Sample sample)
    {
        try {
            using var timeout=new CancellationTokenSource(450);
            await using var pipe=new NamedPipeClientStream(".",name,PipeDirection.Out,PipeOptions.Asynchronous|PipeOptions.CurrentUserOnly);
            await pipe.ConnectAsync(300,timeout.Token);
            if(!Bridge.StockServer(pipe))return false;
            await pipe.WriteAsync(JsonSerializer.SerializeToUtf8Bytes(sample),timeout.Token);
            return true;
        } catch {return false;}
    }
}
