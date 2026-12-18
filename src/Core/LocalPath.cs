// SPDX-License-Identifier: MPL-2.0
namespace Watch;

// Windows-specific drive rules. Validate parents before looking up a file from a chat.
public static class LocalPath
{
    public static bool DrivePath(string? path)=>path is {Length:>=3} &&
        char.IsAsciiLetter(path[0]) && path[1]==':' && path[2] is '\\' or '/' &&
        path.IndexOf(':',2)<0 && !path.Any(c=>char.IsControl(c)||c is >= '\u202a' and <= '\u202e' or >= '\u2066' and <= '\u2069');

    public static bool DirectoryAllowed(string? directory)
    {
        if(!DrivePath(directory))return false;
        try{
            string full=Path.GetFullPath(directory!);
            return DrivePath(full) && new DriveInfo(full[..1]).DriveType is DriveType.Fixed or DriveType.Removable &&
                SessionFiles.UnlinkedDirectory(Path.GetPathRoot(full)!,full);
        }catch(Exception ex)when(ex is IOException or ArgumentException or NotSupportedException or UnauthorizedAccessException){return false;}
    }
    public static bool ExistingDirectory(string path)=>
        DirectoryAllowed(Path.GetDirectoryName(path)) && Directory.Exists(path);
    internal static bool IsWsl(string path)=>path.StartsWith(@"\\wsl$\",StringComparison.OrdinalIgnoreCase)
        || path.StartsWith(@"\\wsl.localhost\",StringComparison.OrdinalIgnoreCase);
    internal static bool SourceFolder(Profile source,string directory)=>
        source.Wsl && IsWsl(source.Home) ?
        IsWsl(directory) && string.Equals(Path.GetPathRoot(source.Home),Path.GetPathRoot(directory),StringComparison.OrdinalIgnoreCase)
        && SessionFiles.UnlinkedDirectory(Path.GetPathRoot(directory)!,directory)
        : DirectoryAllowed(directory);
}
