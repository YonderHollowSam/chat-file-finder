// SPDX-License-Identifier: MPL-2.0
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using Watch;
namespace WatchDesktop;

internal sealed record SamplingHours(TimeOnly From,TimeOnly To,int Minutes){
    internal static SamplingHours? Parse(string from,string to,string minutes){
        if(!TimeOnly.TryParseExact(from.Trim(),"HH:mm",CultureInfo.InvariantCulture,DateTimeStyles.None,out var a) ||
           !TimeOnly.TryParseExact(to.Trim(),"HH:mm",CultureInfo.InvariantCulture,DateTimeStyles.None,out var b) ||
           !int.TryParse(minutes,out var gap) || gap is <2 or >1440 || a==b)return null;
        return new(a,b,gap);
    }
    internal DateTimeOffset Next(DateTimeOffset now,DateTimeOffset? last){
        var local=now.LocalDateTime;
        var start=local.Date+From.ToTimeSpan();
        if(To<From && local.TimeOfDay<To.ToTimeSpan())start=start.AddDays(-1);
        var end=start.Date+To.ToTimeSpan();
        if(end<=start)end=end.AddDays(1);
        var next=last?.AddMinutes(Minutes).LocalDateTime??local;
        if(next<local)next=local;
        if(next<start)return new(start);
        if(next>=end)return new(start.AddDays(1));
        return new(next);
    }
}

internal sealed record BalanceChange(Limits Before,Limits After,LimitWindow A,LimitWindow B){
    public string Period=>A.Minutes==300?"5h":"7d";
    public string Was=>Before.At.ToLocalTime().ToString("MM-dd HH:mm:ss");
    public string Now=>After.At.ToLocalTime().ToString("MM-dd HH:mm:ss");
    public string Window=>A.Reset?.ToLocalTime().ToString("MM-dd HH:mm")??"—";
    public string Used=>$"{A.Used:0.##}%";
    public string Left=>$"{Math.Clamp(100-A.Used,0,100):0.##}%";
    public string NewLeft=>$"{Math.Clamp(100-B.Used,0,100):0.##}%";
    public string Source=>Before.Live?Ui.Pick("查询","Query"):Ui.Pick("本地","Local");
    public string Label=>A.Reset==null?Ui.Pick("余额回升","Increase"):
        A.Reset<=After.At?Ui.Pick("跨计划时间","Crossed reset"):Ui.Pick("计划前回升","Early increase");
    public string Gap=>(After.At-Before.At).ToString(@"d\.hh\:mm\:ss");
    public static BalanceChange[] Detect(IEnumerable<Limits> samples){
        var rows=new List<BalanceChange>();
        foreach(var stream in samples.GroupBy(s=>s.Live)){
            var sorted=stream.Distinct().OrderBy(x=>x.At).ToList();
            foreach(int period in new[]{300,10080}){
                Limits? prior=null;
                LimitWindow? old=null;
                foreach(var point in sorted){
                    var next=period==300?point.Five:point.Week;
                    if(next==null || next.Expired(point.At) || next.Used is <0 or >100 || !double.IsFinite(next.Used))continue;
                    if(prior!=null && old!=null && point.At>prior.At && next.Used<old.Used)
                        rows.Add(new(prior,point,old,next));
                    prior=point;old=next;
                }
            }
        }
        return rows.OrderByDescending(x=>x.After.At).ToArray();
    }
}

// One encrypted bucket per UTC day. Do not serialize account IDs or response bodies.
internal sealed class QuotaJournal {
    readonly string folder;
    readonly byte[] entropy;
    internal QuotaJournal(Profile profile,string home){
        var key=Safe.Token(profile.Id);
        folder=Path.Combine(home,"ChatFileFinder","quota-v1",key);
        entropy=System.Text.Encoding.UTF8.GetBytes("quota-v1/"+key);
    }
    static string Day(DateTimeOffset at)=>at.UtcDateTime.ToString("yyyyMMdd",CultureInfo.InvariantCulture);
    string PathOf(DateTimeOffset at)=>Path.Combine(folder,Day(at)+".bin");
    IEnumerable<FileInfo> Files(){
        if(!LocalPath.DirectoryAllowed(folder))return [];
        return new DirectoryInfo(folder).EnumerateFiles("????????.bin")
            .Where(f=>!f.Attributes.HasFlag(FileAttributes.ReparsePoint) && DateTime.TryParseExact(Path.GetFileNameWithoutExtension(f.Name),
                "yyyyMMdd",CultureInfo.InvariantCulture,DateTimeStyles.None,out _));
    }
    internal long Size=>Files().Sum(f=>f.Length);
    internal void Prune(DateTimeOffset now,int days){
        var cutoff=Day(now.AddDays(1-days));
        if(!LocalPath.DirectoryAllowed(folder))return;
        using var writer=new FileStream(Path.Combine(folder,"write.lock"),FileMode.CreateNew,FileAccess.Write,FileShare.None,1,FileOptions.DeleteOnClose);
        foreach(var file in Files())if(days==0 || string.CompareOrdinal(file.Name[..8],cutoff)<0)file.Delete();
    }
    internal Limits[] Read()=>Files().OrderByDescending(f=>f.Name).Take(90).SelectMany(f=>Load(f.FullName)).ToArray();
    Limits[] Load(string path){
        if(!File.Exists(path))return [];
        var info=new FileInfo(path);
        if(info.Attributes.HasFlag(FileAttributes.ReparsePoint)||info.Length>100000)throw new IOException();
        var bytes=ProtectedData.Unprotect(File.ReadAllBytes(path),entropy,DataProtectionScope.CurrentUser);
        try{
            using var data=new BinaryReader(new MemoryStream(bytes));
            List<Limits> result=[];
            LimitWindow? Window(int minutes){
                var used=data.ReadDouble();long reset=data.ReadInt64();
                return used<0?null:new(minutes,used,reset==0?null:DateTimeOffset.FromUnixTimeSeconds(reset));
            }
            while(data.BaseStream.Position<bytes.Length)
                result.Add(new(DateTimeOffset.FromUnixTimeMilliseconds(data.ReadInt64()),Window(300),Window(10080),true));
            return result.ToArray();
        }finally{CryptographicOperations.ZeroMemory(bytes);}
    }
    internal void Append(Limits sample){
        if(!sample.Live)return;
        LocalPreferences.EnsureDirectory(folder);
        using var writer=new FileStream(Path.Combine(folder,"write.lock"),FileMode.CreateNew,FileAccess.Write,FileShare.None,1,FileOptions.DeleteOnClose);
        var path=PathOf(sample.At);
        var records=Load(path).Append(sample).DistinctBy(x=>x.At.ToUnixTimeMilliseconds()).TakeLast(1440);
        using var mem=new MemoryStream();
        using var data=new BinaryWriter(mem);
        foreach(var item in records){
            data.Write(item.At.ToUnixTimeMilliseconds());
            foreach(var w in new[]{item.Five,item.Week}){
                data.Write(w?.Used??-1);data.Write(w?.Reset?.ToUnixTimeSeconds()??0);
            }
        }
        var raw=mem.ToArray();
        var temp=path+"."+Guid.NewGuid().ToString("N");
        try{
            var encrypted=ProtectedData.Protect(raw,entropy,DataProtectionScope.CurrentUser);
            using(var output=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None))output.Write(encrypted);
            File.Move(temp,path,true);
        }finally{
            CryptographicOperations.ZeroMemory(raw);CryptographicOperations.ZeroMemory(mem.GetBuffer());
            if(File.Exists(temp))File.Delete(temp);
        }
    }
}
