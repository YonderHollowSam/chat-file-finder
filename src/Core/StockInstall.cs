// SPDX-License-Identifier: MPL-2.0
using System.Diagnostics;
using System.Security.Cryptography;

namespace Watch;

public sealed record StockInstall(string Root)
{
    // This list ships inside the binary. Never trust a file placed beside the EXE.
    private static readonly Lazy<Dictionary<string,string>> Known = new(() => {
        using var data=typeof(StockInstall).Assembly.GetManifestResourceStream("Watch.Compatibility");
        if(data==null)return new();
        return System.Text.Json.JsonSerializer.Deserialize<Dictionary<string,string>>(data)??new();
    });
    public static bool Compatible(string version,string hash) =>
        hash.Length==64 && Known.Value.TryGetValue(version,out var expected) &&
        string.Equals(hash,expected,StringComparison.OrdinalIgnoreCase);
    public static string Classify(string version,string hash,Catalog? signed){
        if(hash.Length!=64)return "";
        if(Compatible(version,hash))return "内置兼容表";
        if(signed!=null && signed.Compatibility.TryGetValue(version,out var verified) &&
           hash.Equals(verified,StringComparison.OrdinalIgnoreCase))return "签名兼容表";
        // Never accept a different binary under an already registered version implicitly.
        if(Known.Value.ContainsKey(version) || signed?.Compatibility.ContainsKey(version)==true)return "";
        return Known.Value.Values.Contains(hash,StringComparer.OrdinalIgnoreCase) ||
            signed?.Compatibility.Values.Contains(hash,StringComparer.OrdinalIgnoreCase)==true ?
            "沿用已验证核心" : "";
    }
    public string Gui=>Path.Combine(Root,"app","ChatGPT.exe");
    public string Core=>Path.Combine(Root,"app","resources","codex.exe");
    public static string Relay=>Environment.ProcessPath ?? throw new InvalidOperationException();
    public static bool Busy()
    {
        foreach(var name in new[]{"ChatGPT","Codex"}) {
            var all=Process.GetProcessesByName(name);
            bool active=all.Length>0;
            foreach(var p in all)p.Dispose();
            if(active)return true;
        }
        return false;
    }
    public bool Verify()=>Inspect().Allowed;
    public bool VerifyQuota(){
        try{return InspectLocal(true).Allowed;}catch{return false;}
    }
    public (bool Allowed,string Reason) Inspect()
    {
        try{return InspectLocal();}
        catch{return (false,"无法核对安装文件");}
    }
    public bool TrustedPackage(){
        try{return PackageError()==null;}catch{return false;}
    }
    private string? PackageError()
    {
        if(!Path.IsPathFullyQualified(Root) || Root.StartsWith(@"\\") ||
            !Path.GetFileName(Root).StartsWith("OpenAI.Codex_",StringComparison.OrdinalIgnoreCase) ||
            !File.Exists(Gui)|| !File.Exists(Core))return "安装文件不完整";
        var parts=Path.GetFileName(Root).Split('_');
        if(parts.Length!=5 || parts[0]!="OpenAI.Codex" || parts[2]!="x64" ||
            parts[3]!="" || parts[4]!="2p2nqsd0c76g0" || !OfficialPackage.Registered(Root))
            return "未验证的商店包路径";
        if(!OfficialPackage.Signed(Core) || !OfficialPackage.Signed(Gui))return "Windows 签名检查未通过";
        return null;
    }
    private (bool Allowed,string Reason) InspectLocal(bool queryOnly=false)
    {
        if(PackageError() is {} error)return (false,error);
        var parts=Path.GetFileName(Root).Split('_');
        using var file=File.OpenRead(Core);
        string hash=Convert.ToHexString(SHA256.HashData(file));
        // Offline schema verified for account/rateLimits/read only. No diagnostic launch permission.
        if(queryOnly && parts[1]=="26.1215.5372.0" && hash=="EEC68E349BE489DAE916A63C8D63DED1E5ED4467D8938672F48FD8FCD3F47E57")
            return (true,"quota");
        string mode=Classify(parts[1],hash,UpdateCatalog.Saved());
        return mode=="" ? (false,"新核心尚未验证，可普通启动") : (true,mode);
    }
    public ProcessStartInfo Options()
    {
        if(!Verify()||!File.Exists(Relay))throw new InvalidOperationException();
        var info=new ProcessStartInfo(Gui){UseShellExecute=false,WorkingDirectory=Path.GetDirectoryName(Gui)!};
        info.Environment["CODEX_CLI_PATH"]=Relay;
        info.Environment["MODELWATCH_INTEGRATED"]="1";
        info.Environment["MODELWATCH_STOCK_ROOT"]=Root;
        return info;
    }
}
