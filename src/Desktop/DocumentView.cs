// SPDX-License-Identifier: MPL-2.0
using System;
using System.IO;
using System.IO.Compression;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Xml;
using System.Windows.Forms;
namespace CodexLaunch;

// Only activate known out-of-process previewers. Do not automate running Office applications.
internal sealed class DocumentView:IDisposable {
    [ComImport, Guid("8895B1C6-B41F-4C1C-A562-0D564250836F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IPreviewHandler {
        void SetWindow(IntPtr parent,ref Bounds bounds);
        void SetRect(ref Bounds bounds);
        void DoPreview();
        void Unload();
        void SetFocus();
        void QueryFocus(out IntPtr focus);
        [PreserveSig]int TranslateAccelerator(IntPtr msg);
    }
    [StructLayout(LayoutKind.Sequential)]struct Bounds{public int Left,Top,Right,Bottom;}
    [ComImport,Guid("B7D14566-0509-4CCE-A71F-0A554233BD9B"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IFile {void Initialize([MarshalAs(UnmanagedType.LPWStr)]string file,uint mode);}
    [ComImport,Guid("B824B49D-22AC-4161-AC8A-9916E8FA3F7F"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IStreamInit {void Initialize(IStream stream,uint mode);}
    [DllImport("shlwapi.dll",CharSet=CharSet.Unicode,PreserveSig=false)]
    static extern void SHCreateStreamOnFileEx(string file,uint mode,uint attr,bool create,IntPtr template,out IStream stream);
    [DllImport("ole32.dll",PreserveSig=false)]
    static extern void CoCreateInstance(ref Guid cls,IntPtr outer,uint context,ref Guid iid,[MarshalAs(UnmanagedType.Interface)]out IPreviewHandler handler);
    [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr wnd,uint command);
    internal readonly Panel Surface=new(){BackColor=System.Drawing.Color.FromArgb(29,29,29)};
    IPreviewHandler? preview;
    IStream? stream;
    FileStream? lease;
    internal IntPtr Child=>GetWindow(Surface.Handle,5);
    Bounds Area=>new(){Right=Math.Max(1,Surface.ClientSize.Width),Bottom=Math.Max(1,Surface.ClientSize.Height)};
    internal static string? Handler(string file)=>Path.GetExtension(file).ToLowerInvariant() switch{
        ".docx" or ".doc"=>"84F66100-FF7C-4FB4-B0C0-02CD7FB668FE",
        ".xlsx" or ".xls"=>"00020827-0000-0000-C000-000000000046",
        ".pptx" or ".ppt"=>"65235197-874B-4A07-BDC5-E65EA825B718",
        ".pdf"=>"3A84F9C2-6164-485C-A7D9-4B27F8AC009E",
        _=>null};
    internal static FileStream Validate(string path){
        if(!PreviewData.SafeFile(path) || Handler(path)==null)throw new InvalidDataException();
        var file=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);
        try{
            if(file.Length is <8 or >134217728)throw new InvalidDataException();
            Span<byte> sig=stackalloc byte[8];file.ReadExactly(sig);file.Position=0;
            string ext=Path.GetExtension(path).ToLowerInvariant();
            if(ext==".pdf"){
                if(!sig.StartsWith("%PDF-"u8))throw new InvalidDataException();
            }else if(ext is ".doc" or ".ppt" or ".xls"){
                if(!sig.SequenceEqual(new byte[]{208,207,17,224,161,177,26,225}))throw new InvalidDataException();
            }else{
                using var zip=new ZipArchive(file,ZipArchiveMode.Read,true);
                string main=ext switch{".docx"=>"word/document.xml",".xlsx"=>"xl/workbook.xml",_=>"ppt/presentation.xml"};
                if(zip.Entries.Count>12000 || zip.GetEntry(main)==null || zip.GetEntry("[Content_Types].xml")==null)
                    throw new InvalidDataException();
                long limit=512L*1024*1024;
                foreach(var entry in zip.Entries){
                    var name=entry.FullName.ToLowerInvariant();
                    if(entry.Length>limit || name.Contains("vbaproject") || name.Contains("/activex/") ||
                       name.Contains("/externallinks/") || name.Contains("/embeddings/") || name.EndsWith("/connections.xml"))
                        throw new InvalidDataException();
                    limit-=entry.Length;
                    if(!name.EndsWith(".rels"))continue;
                    using var input=entry.Open();
                    using var xml=XmlReader.Create(input,new XmlReaderSettings{DtdProcessing=DtdProcessing.Prohibit,XmlResolver=null,MaxCharactersInDocument=4194304});
                    while(xml.Read()){
                        if(xml.NodeType!=XmlNodeType.Element || xml.LocalName!="Relationship")continue;
                        if(string.Equals(xml.GetAttribute("TargetMode"),"External",StringComparison.OrdinalIgnoreCase) &&
                            xml.GetAttribute("Type")?.EndsWith("/hyperlink",StringComparison.Ordinal)!=true)
                            throw new InvalidDataException();
                    }
                }
            }
            file.Position=0;return file;
        }catch{file.Dispose();throw;}
    }
    Dispatcher? worker;
    volatile bool closed;
    internal async Task Start(string path,FileStream held){
        lease=held;
        var ready=new TaskCompletionSource<Dispatcher>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread=new Thread(()=>{
            ready.TrySetResult(Dispatcher.CurrentDispatcher);
            Dispatcher.Run();
        }){IsBackground=true};
        thread.SetApartmentState(ApartmentState.STA);thread.Start();
        worker=await ready.Task;
        if(closed){worker.BeginInvokeShutdown(DispatcherPriority.Normal);return;}
        var handle=Surface.Handle;
        var rect=Area;
        await worker.InvokeAsync(()=>Bind(path,handle,rect));
        if(closed)return;
        Surface.Resize+=Resize;
        Resize(this,EventArgs.Empty);
    }
    void Bind(string path,IntPtr handle,Bounds rect){
        if(closed)return;
        var cls=new Guid(Handler(path)!);var iid=typeof(IPreviewHandler).GUID;
        CoCreateInstance(ref cls,IntPtr.Zero,4,ref iid,out preview);
        if(preview is IStreamInit init){
            SHCreateStreamOnFileEx(path,0x20,0,false,IntPtr.Zero,out stream);
            init.Initialize(stream,0);
        }else if(preview is IFile f)f.Initialize(path,0);
        else if(preview is IPersistFile p)p.Load(path,0);
        else throw new NotSupportedException();
        if(closed)return;
        preview.SetWindow(handle,ref rect);
        if(!closed)preview.DoPreview();
    }
    void Resize(object? sender,EventArgs args){
        var rect=Area;
        worker?.InvokeAsync(()=>{if(!closed)try{preview?.SetRect(ref rect);}catch(COMException){}});
    }
    public void Dispose(){
        if(closed)return;
        closed=true;Surface.Resize-=Resize;
        if(worker!=null)worker.InvokeAsync(Release);
        lease?.Dispose();lease=null;
        Surface.Dispose();
    }
    void Release(){
        try{preview?.Unload();}catch(COMException){}
        if(preview!=null)Marshal.ReleaseComObject(preview);
        if(stream!=null)Marshal.ReleaseComObject(stream);
        preview=null;stream=null;
        Dispatcher.CurrentDispatcher.BeginInvokeShutdown(DispatcherPriority.Normal);
    }
}
