// SPDX-License-Identifier: MPL-2.0
namespace Watch;

public sealed class LineBuffer(int limit=256*1024)
{
    private readonly MemoryStream bytes=new();
    private bool discarding;
    public int Dropped;
    public void Reset(bool skip=false) {
        bytes.GetBuffer().AsSpan(0,(int)bytes.Length).Clear();
        bytes.SetLength(0); discarding=skip;
    }
    public void Feed(ReadOnlySpan<byte> data,Action<ReadOnlyMemory<byte>> onLine)
    {
        while (!data.IsEmpty) {
            int at=data.IndexOf((byte)'\n');
            var piece = at<0 ? data : data[..at];
            if (!discarding && bytes.Length + piece.Length > limit) { Reset(true); Dropped++; }
            if (!discarding) bytes.Write(piece);
            if (at<0) return;
            if (!discarding && bytes.Length>0) {
                int len=(int)bytes.Length;
                byte[] buffer=bytes.GetBuffer();
                if (buffer[len-1]=='\r') len--;
                if (len>0) onLine(buffer.AsMemory(0,len));
            }
            Reset();
            data=data[(at+1)..];
        }
    }
    // Complete records can be consumed synchronously from the caller's buffer.
    // Only the unfinished suffix crosses a read boundary.
    internal void FeedBlock(ReadOnlyMemory<byte> data,Action<ReadOnlyMemory<byte>> onLine)
    {
        while(!data.IsEmpty){
            int at=data.Span.IndexOf((byte)'\n');
            if(at<0){Feed(data.Span,onLine);return;}
            if(discarding || bytes.Length!=0){
                Feed(data.Span[..(at+1)],onLine);
            }else if(at>limit)Dropped++;
            else{
                int len=at>0 && data.Span[at-1]=='\r'?at-1:at;
                if(len!=0)onLine(data[..len]);
            }
            data=data[(at+1)..];
        }
    }
    internal void ReleaseScratch(){
        if(bytes.Length==0 && bytes.Capacity>8192)bytes.Capacity=0;
    }
    public void Finish(Action<ReadOnlyMemory<byte>> onLine)
    {
        if (bytes.Length!=0) Feed("\n"u8,onLine);
    }
}
