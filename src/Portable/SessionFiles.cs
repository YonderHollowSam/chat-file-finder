// SPDX-License-Identifier: MPL-2.0
using System.Text.Json;

namespace Watch;

// Hosts decide which profile the user selected. Never inspect the process environment here.
public interface ISessionSource
{
    string Home {get;}
    string Id {get;}
    bool PosixPaths {get;}
    bool CanReadSessions(string directory);
}

public static class SessionFiles
{
    // Check each directory from the selected root down. Do not dereference a
    // junction before validating its parent. The root itself is also checked.
    public static bool UnlinkedDirectory(string root,string directory)
    {
        if(!Path.IsPathFullyQualified(root) || !Path.IsPathFullyQualified(directory))return false;
        try {
            string current=Path.GetFullPath(root);
            var relative=Path.GetRelativePath(current,Path.GetFullPath(directory));
            var segments=relative.Split(Path.DirectorySeparatorChar,StringSplitOptions.RemoveEmptyEntries);
            if(Path.IsPathRooted(relative) || segments.Any(x=>x==".."))return false;
            static bool SafeFolder(string path)=>
                (File.GetAttributes(path)&(FileAttributes.Directory|FileAttributes.ReparsePoint))==FileAttributes.Directory;
            if(!SafeFolder(current))return false;
            foreach(var part in segments){
                if(part==".")continue;
                current=Path.Combine(current,part);
                if(!SafeFolder(current))return false;
            }
            return true;
        }catch(Exception ex)when(ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException){return false;}
    }

    public static string ProjectKey(string cwd,string fallback,bool posix)
    {
        if(cwd.Length==0)return Safe.Token(fallback);
        string path=posix?cwd.TrimEnd('/'):cwd.Replace('/','\\').TrimEnd('\\').ToUpperInvariant();
        return Safe.Token(path.Length==0?cwd:path);
    }
    public static JsonDocument Header(FileStream file) {
        const int limit=512*1024;
        int max=(int)Math.Min(file.Length,limit);
        byte[] head=new byte[Math.Min(max,8192)];
        int used=0,pos=-1;
        while(used<max){
            if(used==head.Length)Array.Resize(ref head,Math.Min(max,head.Length*2));
            int read=file.Read(head,used,head.Length-used);
            if(read==0)break;
            pos=Array.IndexOf(head,(byte)'\n',used,read);
            used+=read;
            if(pos>=0)break;
        }
        if(pos<0)throw new IOException();
        int start=head.AsSpan(0,pos).StartsWith(System.Text.Encoding.UTF8.Preamble)?3:0;
        var json=JsonDocument.Parse(head.AsMemory(start,pos-start));
        if(json.RootElement.Str("type")=="session_meta")return json;
        json.Dispose();throw new IOException();
    }
}
