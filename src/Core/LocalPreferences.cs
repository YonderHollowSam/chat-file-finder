// SPDX-License-Identifier: MPL-2.0
using System.Text;

namespace Watch;

// Settings are a few bytes of UI state. Invalid or oversized values have no authority.
internal static class LocalPreferences
{
    const int Limit=64;

    internal static string? Read(string? path)
    {
        if(path==null || !LocalPath.DrivePath(path) || !LocalPath.DirectoryAllowed(Path.GetDirectoryName(path)))return null;
        try{
            var info=new FileInfo(path);
            if(!info.Exists || (info.Attributes&FileAttributes.ReparsePoint)!=0)return null;
            using var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete);
            if(stream.Length is <=0 or >Limit)return null;
            Span<byte> content=stackalloc byte[Limit];
            int n=stream.ReadAtLeast(content,(int)stream.Length,false);
            return Encoding.UTF8.GetString(content[..n]).TrimStart('\uFEFF').Trim();
        }catch(Exception ex)when(ex is IOException or UnauthorizedAccessException or ArgumentException){return null;}
    }

    internal static void EnsureDirectory(string directory)
    {
        if(!LocalPath.DrivePath(directory))throw new IOException();
        var full=Path.GetFullPath(directory);
        var current=Path.GetPathRoot(full)!;
        if(!LocalPath.DirectoryAllowed(current))throw new IOException();
        foreach(var part in full[current.Length..].Split(Path.DirectorySeparatorChar,StringSplitOptions.RemoveEmptyEntries)){
            current=Path.Combine(current,part);
            Directory.CreateDirectory(current);
            if((File.GetAttributes(current)&FileAttributes.ReparsePoint)!=0)throw new IOException();
        }
    }

    internal static void Save(string path,string value)
    {
        if(!LocalPath.DrivePath(path) || Encoding.UTF8.GetByteCount(value)>Limit)throw new IOException();
        EnsureDirectory(Path.GetDirectoryName(path)!);
        if(File.Exists(path) && (File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0)throw new IOException();
        var tmp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        bool created=false;
        try {
            using(var file=new FileStream(tmp,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
                created=true;file.Write(Encoding.UTF8.GetBytes(value));file.Flush(true);
            }
            File.Move(tmp,path,true);
            created=false;
        }finally{if(created)File.Delete(tmp);}
    }
}
