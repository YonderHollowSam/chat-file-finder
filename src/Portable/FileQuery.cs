// SPDX-License-Identifier: MPL-2.0
namespace Watch;

public sealed record FileHit(string FullPath,string Source,DateTimeOffset Time,bool Allowed)
{
    public string ChatId {get;init;}="";
    public string ChatName {get;init;}="";
    public string ChatDisplay=>ChatName=="未命名会话"?Ui.T(ChatName):ChatName;
    public string ShortId=>Identity.Short(ChatId);
    public string ChatLabel=>ChatId==""?"—":ChatDisplay+" · "+ShortId;
    public DateTimeOffset Modified {get;init;}
    public bool IsDirectory {get;init;}
    public bool Missing {get;init;}
    public string Project {get;init;}="";
    public string ProjectLabel=>Project==""?ShortId:Safe.Project(Project);
    public string ModifiedStamp=>Modified==default?"—":Modified.ToLocalTime().ToString("yyyy-MM-dd HH:mm");
    public string Filename=>Path.GetFileName(FullPath);
    public string Location=>Path.GetDirectoryName(FullPath)??"";
    public string Stamp=>Time==default?"—":Time.ToLocalTime().ToString("yyyy-MM-dd HH:mm");
    public string Action=>Ui.T(Missing?"路径失效":Allowed?"可打开":"仅定位");
    public string SourceLabel=>Ui.T(Source);
    public string Group=>IsDirectory?"文件夹":Path.GetExtension(FullPath).ToLowerInvariant() switch {
        ".pdf" or ".doc" or ".docx" or ".odt" or ".docm" or ".dotx" or ".rtf" or ".wps" or ".txt" or ".md" or ".markdown" or ".tex" or ".epub" or ".xps" or ".ofd" => "文档",
        ".xlsx" or ".xls" or ".xlsm" or ".xlsb" or ".csv" or ".tsv" or ".ods" or ".et" => "表格",
        ".ppt" or ".pptx" or ".pptm" or ".pps" or ".ppsx" or ".odp" or ".potx" or ".dps" => "演示",
        ".png" or ".jpg" or ".jpeg" or ".webp" or ".bmp" or ".tif" or ".tiff" or ".svg" or ".ico" or ".gif" or ".heic" or ".avif" or ".raw" or ".psd" or ".ai" or ".eps" or ".jfif"=>"图片",
        ".mp3" or ".mp4" or ".flac" or ".wav" or ".mkv" or ".avi" or ".webm" or ".mov" or ".m4a" or ".aac" or ".ogg" or ".wmv" or ".m4v" or ".srt"=>"音视频",
        ".zip" or ".7z" or ".rar" or ".tar" or ".gz" or ".bz2" or ".xz"=>"压缩包",
        ".dwg" or ".dxf" or ".step" or ".stp" or ".stl" or ".obj" or ".gds" or ".gdsii" or ".glb" or ".gltf" or ".oas" or ".blend" or ".kicad_pcb" or ".kicad_sch" or ".mat" or ".fig"=>"工程文件",
        ".cs" or ".c" or ".h" or ".cpp" or ".hpp" or ".java" or ".css" or ".sql" or ".go" or ".rs" or ".ipynb" or ".json" or ".xml" or ".toml" or ".jsonl" or ".ini" or ".yml" or ".yaml" or ".html" or ".js" or ".py" or ".ts" or ".xaml" or ".m"=>"代码与数据",
        _=>"其他"
    };
    public string GroupLabel=>Ui.T(Group);
}
public record ScanResult(FileHit[] Hits,bool Partial,int Unresolved,int Skipped)
{
    public string[] Projects {get;init;}=[];
    public int Sessions {get;init;}
    public FileHit[] Missing {get;init;}=[];
}

// Operates only on metadata supplied by the host. No file access or shell launch.
public static class FileQuery
{
    public static string[] Terms(string term)=>term.Split((char[]?)null,StringSplitOptions.RemoveEmptyEntries);
    public static bool Matches(string path,string term)=>Matches(path,Terms(term));
    public static bool Matches(string path,string[] terms){
        foreach(var term in terms)if(!path.Contains(term,StringComparison.OrdinalIgnoreCase))return false;
        return true;
    }
    public static List<FileHit> Filter(IEnumerable<FileHit> hits,string query,string? source,string? group,int order)
    {
        var terms=Terms(query);
        var filtered=hits.Where(x=>(source==null || source==x.Source) &&
            (group==null || group==x.Group) && Matches(x.FullPath,terms));
        return order switch {
            3=>filtered.OrderByDescending(x=>x.Modified).ThenByDescending(x=>x.Time)
                .ThenBy(x=>x.FullPath,StringComparer.OrdinalIgnoreCase).ToList(),
            1=>filtered.OrderBy(x=>x.Filename,StringComparer.OrdinalIgnoreCase).ToList(),
            2=>filtered.OrderBy(x=>x.GroupLabel).ThenBy(x=>x.Filename).ToList(),
            _=>filtered.OrderByDescending(x=>x.Time).ThenBy(x=>x.IsDirectory).ThenByDescending(x=>x.Modified).ToList()
        };
    }
}
