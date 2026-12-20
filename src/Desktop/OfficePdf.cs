// SPDX-License-Identifier: MPL-2.0
using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Xml;
using Watch;

namespace CodexLaunch;

internal sealed class OfficePdf:IDisposable {
    static readonly SemaphoreSlim Single=new(1);
    readonly string directory;
    internal string Output=>Path.Combine(directory,"preview.pdf");
    internal static bool Supports(string path)=>Path.GetExtension(path).ToLowerInvariant() is ".docx" or ".xlsx" or ".pptx";
    internal static string PreviewKey(FileHit? hit,bool enabled)=>
        enabled && hit is {IsDirectory:false,Missing:false} && Supports(hit.FullPath)?"PDF 预览":"预览";
    internal OfficePdf(string? home=null){
        var root=Path.Combine(home??UpdateCatalog.DataRoot??throw new IOException(),"ChatFileFinder","pdf-temp");
        LocalPreferences.EnsureDirectory(root);
        foreach(var folder in Directory.EnumerateDirectories(root,"render-*").Take(100)){
            if(Path.GetFileName(folder).Length==39 && LocalPath.DirectoryAllowed(folder) &&
               Directory.GetCreationTimeUtc(folder)<DateTime.UtcNow.AddDays(-1))Remove(folder);
        }
        directory=Path.Combine(root,"render-"+Guid.NewGuid().ToString("N"));
        LocalPreferences.EnsureDirectory(directory);
    }
    static bool Remove(string folder){
        try{
            if(!Directory.Exists(folder))return true;
            if(!LocalPath.DirectoryAllowed(folder))return false;
            File.Delete(Path.Combine(folder,"preview.pdf"));
            foreach(string ext in new[]{"docx","xlsx","pptx"})File.Delete(Path.Combine(folder,"source."+ext));
            Directory.Delete(folder,false);return true;
        }catch{return false;}
    }
    public void Dispose(){
        if(Remove(directory))return;
        _=Task.Run(async ()=>{
            for(int i=0;i<20;i++){await Task.Delay(500);if(Remove(directory))return;}
        });
    }
    // Reject internet-marked files, external relationships, linked fields and active content.
    internal static void Check(string path,FileStream file,HashSet<string>? ordinary=null){
        if(!Supports(path))throw new InvalidDataException();
        try{
            using var mark=new FileStream(path+":Zone.Identifier",FileMode.Open,FileAccess.Read,FileShare.Read);
            throw new Reason(Ui.Pick("文件带下载安全标记，已停止自动转换。","Download security marker detected."));
        }catch(FileNotFoundException){}
        using var zip=new ZipArchive(file,ZipArchiveMode.Read,true);
        long limit=64*1024*1024;
        var names=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach(var part in zip.Entries){
            if(!names.Add(part.FullName))throw new InvalidDataException();
            var name=part.FullName.ToLowerInvariant();
            if(name.Contains("macrosheet")||name.Contains("customui")||name.Contains("querytable")||(name.EndsWith(".bin") && !System.Text.RegularExpressions.Regex.IsMatch(name,@"^(word|ppt|xl)/printersettings/printersettings[0-9]+\.bin$")) ||
               name.Contains("/oleobject") || name.Contains("attachedtemplate"))throw new InvalidDataException();
            if(!name.EndsWith(".xml")&&!name.EndsWith(".rels"))continue;
            if((limit-=part.Length)<0)throw new InvalidDataException();
            using var input=part.Open();
            using var xml=XmlReader.Create(input,new XmlReaderSettings{DtdProcessing=DtdProcessing.Prohibit,XmlResolver=null,MaxCharactersInDocument=16777216});
            while(xml.Read()){
                if(xml.NodeType==XmlNodeType.Element){
                    if(string.Equals(xml.GetAttribute("TargetMode"),"External",StringComparison.OrdinalIgnoreCase)){
                        if(ordinary==null || !PreviewLinks.Web(xml,name))
                            throw new InvalidDataException("External relationship",new Reason(Ui.Pick("文档含非网页链接或外部资源，已停止转换。","Non-web link or external resource blocked.")));
                        ordinary.Add(part.FullName);
                    }
                    if(name.EndsWith(".rels") && xml.LocalName=="Relationship" &&
                        xml.GetAttribute("Target") is {} target && (target.StartsWith("//") || target.Contains('\\') ||
                        (xml.GetAttribute("TargetMode")==null && !target.StartsWith('/') && Uri.TryCreate(target,UriKind.Absolute,out _))))
                        throw new InvalidDataException();
                    if(xml.LocalName is "altChunk" or "oleObject" or "ddeLink" or "attachedTemplate" ||
                        xml.GetAttribute("ContentType")?.Contains("macroEnabled",StringComparison.OrdinalIgnoreCase)==true)
                        throw new InvalidDataException();
                }else if(xml.NodeType is XmlNodeType.Text or XmlNodeType.CDATA){
                    var value=xml.Value;
                    if(value.Contains("DDEAUTO",StringComparison.OrdinalIgnoreCase) || value.Contains("INCLUDETEXT",StringComparison.OrdinalIgnoreCase) ||
                       value.Contains("INCLUDEPICTURE",StringComparison.OrdinalIgnoreCase)||value.Contains("WEBSERVICE(",StringComparison.OrdinalIgnoreCase) ||
                       value.Contains("DDE ",StringComparison.OrdinalIgnoreCase))throw new InvalidDataException();
                }
            }
        }
    }
    static int[] Processes(string name){
        var instances=Process.GetProcessesByName(name);
        try{return instances.Select(p=>p.Id).ToArray();}
        finally{foreach(var p in instances)p.Dispose();}
    }
    sealed class Reason(string message):IOException(message);
    internal static string Failure(Exception ex){
        if(ex.InnerException is Reason detail)ex=detail;
        string message=ex switch{
            Reason=>ex.Message,
            OperationCanceledException=>Ui.Pick("后台转换超时，请稍后重试。","Conversion timed out."),
            UnauthorizedAccessException=>Ui.Pick("无法读取文档或写入临时目录。","Access to the file or temporary folder was denied."),
            InvalidDataException or XmlException=>Ui.Pick("文档已加密、格式异常、超出限制或包含不支持的嵌入内容。","Encrypted, invalid, oversized or embedded content."),
            COMException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException=>Ui.Pick("Office 无法加载或导出文档，请检查安装和授权。","Office failed to load or export. Check installation and licensing."),
            IOException=>Ui.Pick("文件被占用或无法访问，请保存后再试。","File unavailable or locked. Save and retry."),
            _=>Ui.Pick("无法完成本机转换。","Local conversion unavailable.")};
        return Ui.Pick("PDF 转换失败 · ","PDF export failed · ")+message+(ex is Reason?"":$" (0x{ex.HResult:X8})");
    }
    static void Free(object? value){
        if(value!=null && Marshal.IsComObject(value))Marshal.FinalReleaseComObject(value);
    }
    internal bool Sanitized {get;private set;}
    internal string Prepare(string path,FileStream held){
        var parts=new HashSet<string>();
        Check(path,held,parts);
        if(parts.Count==0)return path;
        var safe=Path.Combine(directory,"source"+Path.GetExtension(path).ToLowerInvariant());
        PreviewLinks.Copy(held,safe,parts);
        Sanitized=true;
        return safe;
    }
    internal void Export(string path){
        using var held=DocumentView.Validate(path);
        path=Prepare(path,held);
        using var verified=Sanitized?DocumentView.Validate(path):null;
        if(verified!=null)Check(path,verified);
        var (program,proc)=Path.GetExtension(path).ToLowerInvariant() switch{
            ".docx"=>("Word.Application","WINWORD"),".xlsx"=>("Excel.Application","EXCEL"),
            _=>("PowerPoint.Application","POWERPNT")};
        if(!Single.Wait(0))throw new Reason(Ui.Pick("另一份文档正在转换，请稍后再试。","Another conversion is running."));
        dynamic? app=null,collection=null,document=null;
        bool isolated=false;
        try{
            // Word and Excel can create isolated automation servers; PowerPoint can reuse an existing one.
            var existing=Processes(proc);
            if(proc=="POWERPNT" && existing.Length>0)throw new Reason(Ui.Pick("PowerPoint 正在运行，无法安全隔离。请稍后重试。","PowerPoint is already running. Retry later."));
            var clsid=proc switch{
                "WINWORD"=>"000209FF-0000-0000-C000-000000000046",
                "EXCEL"=>"00024500-0000-0000-C000-000000000046",
                _=>"91493441-5A91-11CF-8700-00AA0060263B"};
            var registered=Type.GetTypeFromProgID(program,true)!;
            if(registered.GUID!=new Guid(clsid))throw new Reason(Ui.Pick("需要 Microsoft Office，当前注册的组件不匹配。","Microsoft Office registration mismatch."));
            app=Activator.CreateInstance(registered)!;
            collection=proc=="WINWORD"?app.Documents:proc=="EXCEL"?app.Workbooks:app.Presentations;
            if(Processes(proc).Except(existing).Count()!=1 || collection.Count!=0 || Convert.ToBoolean(app.Visible))
                throw new Reason(Ui.Pick("未能确认独立的 Office 实例，未接管已有窗口。","Cannot verify a separate Office instance."));
            isolated=true;
            app.AutomationSecurity=3;
            if(proc=="WINWORD"){
                app.DisplayAlerts=0;
                document=collection.Open(path,ConfirmConversions:false,ReadOnly:true,AddToRecentFiles:false,Visible:false,
                    OpenAndRepair:false,NoEncodingDialog:true);
                document.ExportAsFixedFormat(Output,17,false,IncludeDocProps:false);
            }else if(proc=="EXCEL"){
                app.DisplayAlerts=false;app.EnableEvents=false;app.AskToUpdateLinks=false;
                document=collection.Open(path,UpdateLinks:0,ReadOnly:true,IgnoreReadOnlyRecommended:true,AddToMru:false);
                document.ExportAsFixedFormat(0,Output,0,false,false,OpenAfterPublish:false);
            }else{
                app.DisplayAlerts=1;
                document=collection.Open(path,-1,0,0);
                document.SaveCopyAs(Output,32);
            }
            using var check=DocumentView.Validate(Output);
        }finally{
            try{if(document!=null){if(proc=="POWERPNT")document.Close();else document.Close(false);}}catch{}
            try{if(isolated && collection!=null && collection!.Count==0)app!.Quit();}catch{}
            try{Free(document);Free(collection);Free(app);}finally{Single.Release();}
        }
    }
    internal static async Task<OfficePdf> Create(string path,CancellationToken token){
        var source=new TaskCompletionSource<OfficePdf>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread=new Thread(()=>{
            OfficePdf? job=null;
            try{
                token.ThrowIfCancellationRequested();
                job=new OfficePdf();job.Export(path);
                if(!source.TrySetResult(job))job.Dispose();
            }catch(Exception e){job?.Dispose();source.TrySetException(e);}
        }){IsBackground=true};
        thread.SetApartmentState(ApartmentState.STA);thread.Start();
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(75));
        using var reg=timeout.Token.Register(()=>source.TrySetCanceled());
        return await source.Task;
    }
}
