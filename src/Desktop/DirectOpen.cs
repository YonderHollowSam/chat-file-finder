// SPDX-License-Identifier: MPL-2.0
using Watch;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Windows;
namespace CodexLaunch;

internal sealed record OpenResult(string? File,string? Error)
{
    public bool IsDirectory {get;init;}
    public string SuccessMessage=>IsDirectory?Ui.T("已请求打开文件夹。"):Ui.T("已交给 Windows 默认应用打开。");
    public bool Ready=>File!=null && Error==null;
}

internal static class DirectOpen
{
    static readonly HashSet<string> Documents = new HashSet<string>(
        ("doc docx docm dotx xls xlsx xlsm xlsb ppt pptx pptm pps ppsx potx pdf xps ofd wps et dps " +
         "odt ods odp rtf epub mobi txt log md markdown csv tsv json jsonl xml yaml yml toml ini tex bib " +
         "htm html mhtml svg png jpg jpeg jfif gif webp bmp tif tiff avif heic ico raw psd ai eps " +
         "mp3 wav flac ogg m4a aac opus wma mp4 mkv avi mov mpg mpeg webm m4v wmv srt " +
         "zip 7z rar tar gz bz2 xz dwg dxf step stp stl obj glb gltf blend gds gdsii oas " +
         "kicad_pcb kicad_sch ipynb c cpp h hpp cs rs go java css sql matlab mat fig").Split(' '),
         StringComparer.OrdinalIgnoreCase);
    internal static string OneFile=>Ui.T("一次只能打开一个文件或文件夹。");
    static string NeedPath=>Ui.T("请粘贴本地文件或文件夹的完整路径。");

    // Validate both before and after decoding. Never interpret text as a shell command.
    private static bool Local(string path)=>LocalPath.DrivePath(path) &&
        path.IndexOfAny(['*','?','"','<','>','|'])<0 && path.IndexOfAny(Path.GetInvalidPathChars())<0;

    // Check parents first, including for folder targets. Do not follow junctions.
    private static bool Exists(string path,out bool folder){
        folder=false;
        var parent=Path.GetDirectoryName(path);
        if(!Local(path)||!LocalPath.DirectoryAllowed(parent??path))return false;
        var attr=File.GetAttributes(path);
        if((attr&FileAttributes.ReparsePoint)!=0)return false;
        folder=(attr&FileAttributes.Directory)!=0;
        return true;
    }
    private static bool ExistingLiteral(string path){
        try{return Exists(Path.GetFullPath(path),out _);}catch(IOException){return false;}
    }
    private static string Normalize(string? value,out bool folder)
    {
        string path=(value??"").Trim();
        if(path.Length==0||path.Length>32767||path.IndexOfAny(['\n','\r','\0'])>=0)
            throw new ArgumentException(NeedPath);
        var md=Regex.Match(path,@"^\[[^\]]*\]\((.+)\)$");
        if(md.Success)path=md.Groups[1].Value.Trim();
        path=path.Trim('"','\'','\x60','<','>');
        if(path.StartsWith(":codex-file-citation{",StringComparison.Ordinal)){
            var citation=ConversationFiles.Citation.Match(path);
            if(!citation.Success||citation.Length!=path.Length)throw new ArgumentException(NeedPath);
            path=citation.Groups["citation"].Value;
        }
        bool uriPath=path.StartsWith("file://",StringComparison.OrdinalIgnoreCase);
        if(uriPath) {
            if(!Uri.TryCreate(path,UriKind.Absolute,out var uri)||!uri.IsFile||uri.IsUnc||uri.Host.Length!=0)
                throw new ArgumentException(NeedPath);
            path=uri.LocalPath;
        }
        if(Regex.IsMatch(path,@"^/[a-zA-Z]:/"))path=path[1..];
        if(!Local(path))throw new ArgumentException(NeedPath);
        if(new DriveInfo(path[..1]).DriveType==DriveType.Network)
            throw new ArgumentException(Ui.T("不支持网络共享或映射网络驱动器。"));
        if(!uriPath && path.Contains('%') && !ExistingLiteral(path)) {
            path=Uri.UnescapeDataString(path);
            if(!Local(path))throw new ArgumentException(NeedPath);
        }
        path=Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        if(!Local(path)||path.EndsWith('.')||path.EndsWith(' ')||!Exists(path,out folder))
            throw new FileNotFoundException();
        return path;
    }

    internal static bool Supported(string path)=>Documents.Contains(Path.GetExtension(path).TrimStart('.'));
    public static OpenResult Resolve(string? input)
    {
        try {
            string path=Normalize(input,out bool folder);
            if(folder)return new(path,null){IsDirectory=true};
            if(!Supported(path)||new FileInfo(path).LinkTarget!=null)
                return new(path,Ui.T("此类型不自动打开，可在文件夹中查看。"));
            return new(path,null);
        } catch(FileNotFoundException){return new(null,Ui.T("找不到文件，请检查路径或重新选择。"));}
          catch(ArgumentException){return new(null,NeedPath);}
          catch{return new(null,Ui.T("无法访问该文件，请检查路径和权限。"));}
    }
    public static OpenResult Open(string? raw,Action<string>? launch=null)
    {
        var file=Resolve(raw);
        if(!file.Ready)return file;
        try {
            if(launch!=null)launch(file.File!);
            else if(file.IsDirectory) {
                using var explorer=Process.Start(Explorer(file.File!,true));
            }
            else {
                using var app=Process.Start(new ProcessStartInfo(file.File!){
                    UseShellExecute=true,ErrorDialog=false
                });
            }
            if(launch==null){
                try{SearchLibrary.Current.Opened(file.File!);}catch{/* Do not fail a successful open. */}
            }
            return file;
        } catch(Win32Exception ex) {
            return file with{Error=ex.NativeErrorCode==1155?Ui.T("未设置默认应用，请选择打开方式。"):
                Ui.Pick($"Windows 无法打开文件（错误 {ex.NativeErrorCode}）。",$"Windows error {ex.NativeErrorCode}.")};
        } catch {return file with{Error=Ui.T("无法打开，请检查默认应用和文件权限。")};}
    }
    internal static ProcessStartInfo Explorer(string path,bool folder)
    {
        var info=new ProcessStartInfo {
            FileName=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"explorer.exe"),
            UseShellExecute=false
        };
        if(folder)info.ArgumentList.Add(path);
        else info.Arguments="/select,\""+path+"\"";
        return info;
    }
    public static void Locate(string path)
    {
        string target=Normalize(path,out bool folder);
        using var explorer=Process.Start(Explorer(target,folder));
    }
    public static string? ReadDrop(IDataObject? data)
    {
        if(data==null)return "";
        if(data.GetDataPresent(DataFormats.FileDrop)) {
            var files=data.GetData(DataFormats.FileDrop) as string[];
            return files?.Length==1?files[0]:null;
        }
        return data.GetData(DataFormats.UnicodeText) as string??"";
    }
    public static string? ClipboardPath()
    {
        try {return ReadDrop(Clipboard.GetDataObject());}
        catch {return "";}
    }
}
