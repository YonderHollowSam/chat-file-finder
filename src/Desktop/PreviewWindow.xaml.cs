// SPDX-License-Identifier: MPL-2.0
using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using Watch;

namespace CodexLaunch;
internal sealed record PreviewData(string? Text,BitmapSource? Picture,bool Truncated)
{
    const int MaxText=65536, MaxImage=8*1024*1024;
    static readonly string[] Plain="txt md markdown csv tsv tex bib json jsonl xml yaml yml ini toml c cpp h hpp cs rs go java css sql py js ts xaml m srt".Split();
    static readonly string[] Raster=["jpg","jpeg","png","bmp","gif"];
    static string Ext(string path)=>Path.GetExtension(path).TrimStart('.').ToLowerInvariant();
    internal static bool Accepts(string path){
        if(!Conversation.Local(path))return false;
        string name=Path.GetFileName(path).ToLowerInvariant();
        if(name.StartsWith('.') || new[]{"auth","token","secret","password","credential","api_key","apikey","private_key","cookie","rollout-"}
            .Any(name.Contains))return false;
        return Plain.Contains(Ext(path)) || Raster.Contains(Ext(path));
    }
    internal static PreviewData? Read(string path)
    {
        try {
            if(!Accepts(path) || path.IndexOf(':',2)>=0)return null;
            path=Path.GetFullPath(path);
            if(!Accepts(path) || new DriveInfo(path[..1]).DriveType is not (DriveType.Fixed or DriveType.Removable))return null;
            var info=new FileInfo(path);
            var parents=new System.Collections.Generic.Stack<DirectoryInfo>();
            for(var p=info.Directory;p!=null;p=p.Parent)parents.Push(p);
            foreach(var p in parents)
                if(p.Name.StartsWith('.') || p.Attributes.HasFlag(FileAttributes.ReparsePoint))return null;
            if((info.Attributes & (FileAttributes.ReparsePoint|FileAttributes.Offline|FileAttributes.System|FileAttributes.Hidden))!=0)return null;
            using var input=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);
            if(Plain.Contains(Ext(path))){
                bool partial=input.Length>MaxText;
                var bytes=new byte[(int)Math.Min(input.Length,MaxText)];
                input.ReadExactly(bytes);
                Encoding encoding=new UTF8Encoding(false,true);
                if(bytes.AsSpan().StartsWith(Encoding.Unicode.Preamble))encoding=new UnicodeEncoding(false,true,true);
                if(bytes.AsSpan().StartsWith(Encoding.BigEndianUnicode.Preamble))encoding=new UnicodeEncoding(true,true,true);
                var decoder=encoding.GetDecoder();
                var chars=new char[MaxText];
                decoder.Convert(bytes,chars,!partial,out _,out int count,out _);
                var value=new string(chars,0,count).TrimStart('\uFEFF');
                if(value.Any(c=>char.IsControl(c)&&c is not ('\n' or '\r' or '\t')))return null;
                return new(value,null,partial);
            }
            if(input.Length>MaxImage || input.Length<12)return null;
            var raw=new byte[(int)input.Length];
            input.ReadExactly(raw);
            using var buffer=new MemoryStream(raw,false);
            const BitmapCreateOptions options=BitmapCreateOptions.DelayCreation|BitmapCreateOptions.IgnoreColorProfile;
            const BitmapCacheOption cache=BitmapCacheOption.OnDemand;
            BitmapDecoder image=Ext(path) switch {
                "png"=>new PngBitmapDecoder(buffer,options,cache),
                "gif"=>new GifBitmapDecoder(buffer,options,cache),
                "bmp"=>new BmpBitmapDecoder(buffer,options,cache),
                _=>new JpegBitmapDecoder(buffer,options,cache)
            };
            var frame=image.Frames[0];
            int w=frame.PixelWidth,h=frame.PixelHeight;
            if(w<1 || h<1 || w>8192 || h>8192 || (long)w*h>16000000 || frame.Format.BitsPerPixel>32)return null;
            int stride=(w*frame.Format.BitsPerPixel+7)/8;
            var pixels=new byte[stride*h];
            frame.CopyPixels(pixels,stride,0);
            var picture=BitmapSource.Create(w,h,96,96,frame.Format,frame.Palette,pixels,stride);
            picture.Freeze();
            return new(null,picture,false);
        } catch{return null;}
    }
}
public partial class PreviewWindow:Window
{
    internal PreviewWindow(string path)
    {
        InitializeComponent();Graphite.Apply(this);
        Filename.Text=Path.GetFileName(path);
        PreviewKeyDown+=(_,e)=>{if(e.Key==Key.Escape)Close();};
        Loaded+=async (_,_)=>{
            var data=await Task.Run(()=>PreviewData.Read(path));
            if(!IsVisible)return;
            if(data?.Text is {} text){
                Plain.Visibility=Visibility.Visible;Plain.Text=text;
                Summary.Text=Ui.T("文本预览")+ (data.Truncated?Ui.Pick(" · 仅前 64 KiB"," · First 64 KiB only"):"");
            }else if(data?.Picture is {} image){
                Picture.Source=image;
                Summary.Text=Ui.T("图片预览")+$" · {image.PixelWidth} × {image.PixelHeight}";
            }else Summary.Text=Ui.Pick("受保护、超出限制或不支持的文件。","Protected, oversized or unsupported file.");
        };
        Closed+=(_,_)=>{Plain.Clear();Picture.Source=null;};
    }
}
