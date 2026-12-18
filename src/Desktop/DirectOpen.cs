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
    internal static string OneFile=>Ui.T("一次只能打开一个本地文件。");
    static string NeedPath=>Ui.T("请粘贴一个完整的本地文件路径，或点「浏览」。");

    // Validate both before and after decoding. Never interpret text as a shell command.
    private static bool Local(string path)=>LocalPath.DrivePath(path) &&
        path.IndexOfAny(['*','?','"','<','>','|'])<0 && path.IndexOfAny(Path.GetInvalidPathChars())<0;

    private static bool Exists(string path)=>Local(path) &&
        LocalPath.DirectoryAllowed(Path.GetDirectoryName(Path.GetFullPath(path))) &&
        (File.GetAttributes(path)&(FileAttributes.Directory|FileAttributes.ReparsePoint))==0;
    private static bool ExistingLiteral(string path){
        try{return Exists(path);}catch(IOException){return false;}
    }
    private static string Normalize(string? value)
    {
        string path=(value??"").Trim();
        if(path.Length==0||path.Length>32767||path.IndexOfAny(['\n','\r','\0'])>=0)
            throw new ArgumentException(NeedPath);
        var md=Regex.Match(path,@"^\[[^\]]*\]\((.+)\)$");
        if(md.Success)path=md.Groups[1].Value.Trim();
        path=path.Trim('"','\'','\x60','<','>');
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
        path=Path.GetFullPath(path);
        if(!Local(path)||path.EndsWith('.')||path.EndsWith(' ')||!Exists(path))
            throw new FileNotFoundException();
        return path;
    }

    internal static bool Supported(string path)=>Documents.Contains(Path.GetExtension(path).TrimStart('.'));
    public static OpenResult Resolve(string? input)
    {
        try {
            string path=Normalize(input);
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
            else {
                using var app=Process.Start(new ProcessStartInfo(file.File!){
                    UseShellExecute=true,ErrorDialog=false
                });
            }
            return file;
        } catch(Win32Exception ex) {
            return file with{Error=ex.NativeErrorCode==1155?Ui.T("未设置默认应用，请选择打开方式。"):
                Ui.Pick($"Windows 无法打开文件（错误 {ex.NativeErrorCode}）。",$"Windows error {ex.NativeErrorCode}.")};
        } catch {return file with{Error=Ui.T("无法打开，请检查默认应用和文件权限。")};}
    }
    public static void Locate(string path)
    {
        string file=Normalize(path);
        using var explorer=Process.Start(new ProcessStartInfo {
            FileName=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"explorer.exe"),
            UseShellExecute=false, Arguments="/select,\""+file+"\""
        });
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
