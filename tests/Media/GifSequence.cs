// SPDX-License-Identifier: MPL-2.0
using System.IO;

// Lossless grayscale GIF89a. Encode only changed rectangles and keep the previous
// canvas, so cursor movement does not duplicate an entire WPF screen per frame.
internal sealed class GifSequence : IDisposable
{
    readonly BinaryWriter stream;
    readonly int w,h;
    byte[]? previous;
    public int Count {get;private set;}
    public int Duration {get;private set;}

    public GifSequence(string path,int width,int height)
    {
        w=width;h=height;
        stream=new BinaryWriter(File.Create(path));
        stream.Write("GIF89a"u8);
        Word(w);Word(h);Byte(0xF7);Word(0);
        for(int v=0;v<256;v++){Byte(v);Byte(v);Byte(v);}
        Byte(0x21);Byte(0xff);Byte(11);stream.Write("NETSCAPE2.0"u8);
        Byte(3);Byte(1);Word(0);Byte(0);
    }
    void Word(int i)=>stream.Write(checked((ushort)i));
    void Byte(int i)=>stream.Write(checked((byte)i));

    public void Append(byte[] pixels,int delay)
    {
        if(pixels.Length!=w*h || delay<4)throw new ArgumentException();
        int left=0,top=0,right=w-1,bottom=h-1;
        if(previous!=null){
            left=w;top=h;right=bottom=-1;
            for(int y=0;y<h;y++){
                var a=previous.AsSpan(y*w,w);
                var b=pixels.AsSpan(y*w,w);
                if(a.SequenceEqual(b))continue;
                top=Math.Min(top,y);bottom=y;
                int x=0;
                while(x<left && a[x]==b[x])x++;
                left=Math.Min(x,left);
                x=w-1;
                while(x>right && a[x]==b[x])x--;
                right=Math.Max(right,x);
            }
            if(right<left){left=top=right=bottom=0;}
        }
        Byte(0x21);Byte(0xf9);Byte(4);Byte(4);Word(delay);Word(0);
        Byte(0x2c);Word(left);Word(top);Word(right-left+1);Word(bottom-top+1);Byte(0);
        Byte(8);
        var codes=new Dictionary<int,int>(4096);
        int next=258,width=9,buffer=0,bits=0,used=0;
        var block=new byte[255];
        void Flush(){
            if(used==0)return;
            Byte(used);stream.Write(block,0,used);used=0;
        }
        void Push(int value){
            block[used++]=(byte)value;
            if(used==255)Flush();
        }
        void Emit(int code){
            buffer|=code<<bits;
            bits+=width;
            while(bits>=8){Push(buffer);buffer>>=8;bits-=8;}
            // Decoder learns the previous pair after reading this code.
            if(next==(1<<width) && width<12)width++;
        }
        Emit(256);
        int prefix=-1;
        for(int y=top;y<=bottom;y++)for(int x=left;x<=right;x++){
            int v=pixels[y*w+x];
            if(prefix<0){prefix=v;continue;}
            int key=prefix*256+v;
            if(codes.TryGetValue(key,out int found)){prefix=found;continue;}
            Emit(prefix);
            if(next<4096)codes.Add(key,next++);
            else {Emit(256);codes.Clear();next=258;width=9;}
            prefix=v;
        }
        Emit(prefix);Emit(257);
        if(bits!=0)Push(buffer);
        Flush();Byte(0);
        previous=pixels;Count++;Duration+=delay;
    }
    public void Dispose(){Byte(0x3b);stream.Dispose();}
}
