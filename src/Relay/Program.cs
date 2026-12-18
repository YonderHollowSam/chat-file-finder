// SPDX-License-Identifier: MPL-2.0
using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Diagnostics;
using System.Threading.Channels;
using Watch;

namespace Relay;

public static class Program
{
    public static bool Server(string[] args)
    {
        for(int i=0;i<args.Length;i++) {
            string a=args[i];
            if(a is "-c" or "--config" or "--enable" or "--disable"){i++;continue;}
            if(a.StartsWith("--config=") || a.StartsWith("-c="))continue;
            return a=="app-server" && (i+1==args.Length || args[i+1].StartsWith('-'));
        }
        return false;
    }
    public static async Task<int> Main(string[] args)
    {
        try {
            string? root=Environment.GetEnvironmentVariable("MODELWATCH_STOCK_ROOT");
            if(string.IsNullOrEmpty(root)) return 126;
            var stock=new StockInstall(root);
            if(!stock.Verify()) return 126;
            bool server=Server(args);
            var info=new ProcessStartInfo(stock.Core) {
                UseShellExecute=false,RedirectStandardError=server,CreateNoWindow=server
            };
            foreach(var arg in args)info.ArgumentList.Add(arg);
            info.Environment.Remove("CODEX_CLI_PATH");
            info.Environment.Remove("MODELWATCH_INTEGRATED");
            info.Environment.Remove("MODELWATCH_STOCK_ROOT");
            if(server) {
                info.Environment["LOG_FORMAT"]="json";
                info.Environment["RUST_LOG"]="error,codex_core::session=info,tungstenite::protocol=trace,tungstenite::protocol::frame=off,codex_api::sse::responses=trace";
            }
            using var child=Process.Start(info);
            if(child==null)return 127;
            if(!server){await child.WaitForExitAsync();return child.ExitCode;}
            // No standard input or standard output reader. Both handles belong to the original protocol.
            var run=Guid.NewGuid().ToString("N");
            int loss=0;
            var queue=Channel.CreateBounded<Sample>(new BoundedChannelOptions(256){SingleReader=true});
            void Put(Sample s) {if(!queue.Writer.TryWrite(s))Interlocked.Increment(ref loss);}
            using var done=new CancellationTokenSource();
            var pump=Task.Run(async ()=>{
                try {
                    var pipe=StockPipe.Name(Profile.Open());
                    await foreach(var ev in queue.Reader.ReadAllAsync()) {
                        if(!await StockPipe.Send(pipe,ev with{Dropped=Volatile.Read(ref loss)}))
                            Interlocked.Increment(ref loss);
                    }
                }catch { /* A missing viewer must never stop stderr consumption. */ }
            });
            Put(new("connected",run));
            _=Task.Run(async ()=>{
                using var clock=new PeriodicTimer(TimeSpan.FromSeconds(5));
                try {while(await clock.WaitForNextTickAsync(done.Token))Put(new("beat",run));}
                catch(OperationCanceledException){}
            });
            var drain=Drain(child.StandardError.BaseStream,run,Put);
            await child.WaitForExitAsync();
            await Task.WhenAny(drain,Task.Delay(600));
            done.Cancel();
            Put(new("closed",run));
            queue.Writer.TryComplete();
            await Task.WhenAny(pump,Task.Delay(900));
            return child.ExitCode;
        } catch {return 125;}
    }

    public static async Task Drain(Stream stderr,string run,Action<Sample> accept)
    {
        // Filter before JSON decoding. Oversize fragments are discarded up to the next LF.
        var lines=new LineBuffer(4*1024*1024);
        byte[] buf=new byte[65536];
        void Parse(ReadOnlyMemory<byte> line) {
            try {if(Sample.Decode(line,run) is {} s)accept(s);}
            catch {accept(new("incomplete",run));}
        }
        try {
            int n;
            while((n=await stderr.ReadAsync(buf))>0) {
                int drops=lines.Dropped;
                try{lines.FeedBlock(buf.AsMemory(0,n),Parse);}
                finally{Array.Clear(buf,0,n);}
                if(lines.Dropped>drops)accept(new("incomplete",run));
            }
            lines.Finish(Parse);
        }catch(IOException) {accept(new("incomplete",run));}
        finally {Array.Clear(buf);lines.Reset();}
    }
}
