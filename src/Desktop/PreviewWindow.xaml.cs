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
    internal static bool RasterAllowed(string path)=>Raster.Contains(Ext(path)) && Accepts(path);
    internal static bool Accepts(string path){
        if(!Conversation.Local(path))return false;
        string name=Path.GetFileName(path).ToLowerInvariant();
        if(name.StartsWith('.') || new[]{"auth","token","secret","password","credential","api_key","apikey","private_key","cookie","rollout-"}
            .Any(name.Contains))return false;
        return Plain.Contains(Ext(path)) || Raster.Contains(Ext(path)) || DocumentView.Handler(path)!=null;
    }
    internal static bool SafeFile(string path){
            if(!Accepts(path) || path.IndexOf(':',2)>=0)return false;
            path=Path.GetFullPath(path);
            if(!Accepts(path) || new DriveInfo(path[..1]).DriveType is not (DriveType.Fixed or DriveType.Removable))return false;
            var info=new FileInfo(path);
            var parents=new System.Collections.Generic.Stack<DirectoryInfo>();
            for(var p=info.Directory;p!=null;p=p.Parent)parents.Push(p);
            foreach(var p in parents)
                if(p.Name.StartsWith('.') || p.Attributes.HasFlag(FileAttributes.ReparsePoint))return false;
            if((info.Attributes & (FileAttributes.ReparsePoint|FileAttributes.Offline|FileAttributes.System|FileAttributes.Hidden))!=0)return false;
            return true;
    }
    internal static PreviewData? Read(string path)
    {
        try {
            if(!SafeFile(path) || DocumentView.Handler(path)!=null)return null;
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
    DocumentView? view;
    readonly string document;
    string? nativeNote;
    async void SwitchSlide(object sender,RoutedEventArgs e){
        if(Plain.IsVisible){
            Plain.Visibility=Visibility.Collapsed;
            Native.Visibility=Visibility.Visible;
            Summary.Text=nativeNote??"";
            SlideMode.Content=Ui.T("幻灯片文本");return;
        }
        if(!SlideMode.IsEnabled)return;
        SlideMode.IsEnabled=false;
        try{
            var pages=await Task.Run(()=>VersionText.Slides(document));
            if(!IsVisible)return;
            nativeNote=Summary.Text;Native.Visibility=Visibility.Collapsed;
            Plain.Text=string.Join("\n\n",pages);Plain.Visibility=Visibility.Visible;
            Summary.Text=Ui.Pick($"{pages.Length} 页 · 仅显示幻灯片文字，不含排版和图形。",$"{pages.Length} slides · Text only, without slide layout or graphics.");
            SlideMode.Content=Ui.T("原生预览");
            if(view==null)SlideMode.Visibility=Visibility.Collapsed;
        }catch{Summary.Text=Ui.Pick("无法安全提取幻灯片文字。","Slide text unavailable.");}
        finally{SlideMode.IsEnabled=true;}
    }
    readonly System.Threading.CancellationTokenSource stop=new();
    OfficePdf? converted;
    internal PreviewWindow(string path,bool officeMode=false)
    {
        InitializeComponent();Graphite.Apply(this);
        document=path;
        Filename.Text=Path.GetFileName(path);
        bool slides=Path.GetExtension(path).Equals(".pptx",StringComparison.OrdinalIgnoreCase);
        PreviewKeyDown+=(_,e)=>{if(e.Key==Key.Escape)Close();};
        Loaded+=async (_,_)=>{
            if(DocumentView.Handler(path)!=null){
                if(officeMode && OfficePdf.Supports(path)){
                    Summary.Text=Ui.Pick("正在用本机 Office 导出只读预览…","Exporting a local PDF with Office…");
                    try{
                        var result=await OfficePdf.Create(path,stop.Token);
                        if(!IsVisible){result.Dispose();return;}
                        converted=result;path=result.Output;slides=false;
                    }catch(Exception error){
                        if(!IsVisible)return;
                        Summary.Text=OfficePdf.Failure(error);
                        if(slides)SlideMode.Visibility=Visibility.Visible;
                        return;
                    }
                }
                Summary.Text=Ui.Pick("正在加载本机预览组件…","Loading local preview handler…");
                try{
                    var held=await Task.Run(()=>DocumentView.Validate(path));
                    if(!IsVisible){held.Dispose();return;}
                    view=new DocumentView();
                    Native.Visibility=Visibility.Visible;Native.Child=view.Surface;
                    Native.UpdateLayout();
                    if(slides)SlideMode.Visibility=Visibility.Visible;
                    await view.Start(path,held).WaitAsync(TimeSpan.FromSeconds(50));
                    for(int i=0;i<80 && view!=null && view.Child==IntPtr.Zero;i++)await Task.Delay(100);
                    if(view==null)return;
                    if(view.Child==IntPtr.Zero)throw new InvalidDataException();
                    if(Plain.IsVisible){nativeNote=Ui.Pick("本机只读预览","Local preview");return;}
                    Summary.Text=Path.GetExtension(path).ToLowerInvariant() switch{
                        ".xls" or ".xlsx"=>Ui.Pick("只读预览 · 公式依赖上次保存的结果，未缓存时可能为空。","Read only · Formulas without saved results may appear blank."),
                        ".doc" or ".docx"=>Ui.Pick("只读预览 · 连续视图的分页和字体可能与打印版不同。","Read only · Pagination and fonts may differ from print layout."),
                        _=>Ui.Pick("本机只读预览 · 排版取决于已安装的组件与字体","Local preview · Layout depends on installed fonts and components")};
                    if(converted!=null)Summary.Text=converted.Sanitized?
                        Ui.Pick("本机 PDF 预览 · 网页链接已在临时副本中停用","Local PDF · Web links disabled in the temporary copy"):
                        Ui.Pick("本机 Office 导出的 PDF · 关闭后清理临时文件","Local Office PDF · Removed on close");
                    if(slides)SlideMode.Visibility=Visibility.Visible;
                }catch{
                    Native.Visibility=Visibility.Collapsed;
                    view?.Dispose();view=null;
                    Summary.Text=Ui.Pick("无法预览。请检查本机预览组件、文件保护、外部链接或文件大小。","Preview unavailable. Check local handlers, file protection, linked content or size.");
                    if(slides && IsVisible){
                        if(Plain.IsVisible){SlideMode.Visibility=Visibility.Collapsed;Summary.Text=Ui.Pick("幻灯片文本 · 原生预览不可用","Slide text · Native preview unavailable");}
                        else{SlideMode.Visibility=Visibility.Visible;SwitchSlide(this,new RoutedEventArgs());}
                    }
                }
                return;
            }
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
        Closed+=(_,_)=>{stop.Cancel();view?.Dispose();converted?.Dispose();view=null;Plain.Clear();Picture.Source=null;};
    }
}
