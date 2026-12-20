// SPDX-License-Identifier: MPL-2.0
using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using System.Threading;
using Watch;

namespace CodexLaunch;

internal static class VersionText {
    static XDocument Xml(ZipArchive zip,string name,ref long budget){
        var entry=zip.GetEntry(name)??throw new InvalidDataException();
        if(entry.Length>8388608 || (budget-=entry.Length)<0)throw new InvalidDataException();
        using var input=entry.Open();
        using var reader=XmlReader.Create(input,new XmlReaderSettings{MaxCharactersInDocument=8388608,
            DtdProcessing=DtdProcessing.Prohibit,XmlResolver=null});
        return XDocument.Load(reader);
    }
    static string Text(XElement node)=>string.Concat(node.Descendants().Where(n=>n.Name.LocalName=="t").Select(n=>n.Value));
    internal static string[] Slides(string path){
        using var input=DocumentView.Validate(path);
        using var zip=new ZipArchive(input,ZipArchiveMode.Read);
        long budget=33554432;
        var order=Xml(zip,"ppt/presentation.xml",ref budget);
        var links=Xml(zip,"ppt/_rels/presentation.xml.rels",ref budget).Root!.Elements()
            .Where(e=>e.Attribute("Type")?.Value.EndsWith("/slide",StringComparison.Ordinal)==true &&
                e.Attribute("TargetMode")?.Value!="External")
            .ToDictionary(e=>e.Attribute("Id")!.Value,e=>e.Attribute("Target")!.Value);
        var list=new List<string>();
        foreach(var id in order.Descendants().Where(n=>n.Name.LocalName=="sldId" && n.Parent?.Name.LocalName=="sldIdLst")){
            if(list.Count>=500)throw new InvalidDataException();
            var target=links[id.Attributes().Single(x=>x.Name.LocalName=="id" && x.Name.NamespaceName!="").Value];
            string name=target.StartsWith('/')?target[1..]:"ppt/"+target;
            if(!name.StartsWith("ppt/slides/") || name.Contains(".."))throw new InvalidDataException();
            var page=Xml(zip,name,ref budget);
            string value=string.Join("\n",page.Descendants().Where(n=>n.Name.LocalName=="p").Select(Text).Where(x=>x.Length>0));
            list.Add($"────  {list.Count+1}  ────\n"+(value.Length==0?Ui.Pick("无可提取文字","No slide text"):value));
        }
        if(list.Count==0)throw new InvalidDataException();
        return list.ToArray();
    }
    static string? Extract(string path){
        string ext=Path.GetExtension(path).ToLowerInvariant();
        if(ext==".pptx")return string.Join("\n",Slides(path));
        if(ext!=".docx" && ext!=".xlsx"){
            var preview=PreviewData.Read(path);
            return preview is {Truncated:false}?preview.Text:null;
        }
        using var input=DocumentView.Validate(path);
        using var zip=new ZipArchive(input,ZipArchiveMode.Read);
        long budget=33554432;
        if(ext==".docx")return string.Join("\n",Xml(zip,"word/document.xml",ref budget).Descendants()
            .Where(p=>p.Name.LocalName=="p").Select(Text));
        var shared=zip.GetEntry("xl/sharedStrings.xml")==null?Array.Empty<string>():
            Xml(zip,"xl/sharedStrings.xml",ref budget).Root!.Elements().Where(e=>e.Name.LocalName=="si").Select(Text).ToArray();
        var result=new StringBuilder();
        foreach(var entry in zip.Entries.Where(e=>e.FullName.StartsWith("xl/worksheets/sheet") && e.FullName.EndsWith(".xml")).OrderBy(x=>x.FullName)){
            result.AppendLine(entry.Name);
            foreach(var cell in Xml(zip,entry.FullName,ref budget).Descendants().Where(n=>n.Name.LocalName=="c")){
                var value=cell.Elements().FirstOrDefault(x=>x.Name.LocalName=="v")?.Value??Text(cell);
                var formula=cell.Elements().FirstOrDefault(x=>x.Name.LocalName=="f")?.Value;
                if(cell.Attribute("t")?.Value=="s")value=shared[int.Parse(value)];
                result.AppendLine($"{cell.Attribute("r")?.Value}  {(formula==null?"":"="+formula+"  ")}{value}");
                if(result.Length>300000)throw new InvalidDataException();
            }
        }
        return result.ToString();
    }
    internal static string Digest(string path,CancellationToken token){
        if(!PreviewData.SafeFile(path))throw new IOException();
        using var input=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);
        if(input.Length>268435456)throw new IOException();
        using var hash=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var block=new byte[65536];int count;
        while((count=input.Read(block))>0){token.ThrowIfCancellationRequested();hash.AppendData(block,0,count);}
        return Convert.ToHexString(hash.GetHashAndReset());
    }
    internal static string Compare(string a,string b,CancellationToken token){
        using var left=Guard(a);using var right=Guard(b);
        bool equal=Digest(a,token)==Digest(b,token);
        string title=$"A   {a}   ({left.Length:N0} B)\nB   {b}   ({right.Length:N0} B)\n\n";
        if(equal)return title+Ui.Pick("文件字节完全相同。","Identical bytes.");
        title+=Ui.Pick("文件字节不同。","Different bytes.");
        try{
            var first=Extract(a);token.ThrowIfCancellationRequested();var second=Extract(b);
            if(first!=null && second!=null)return title+Ui.Pick("仅比较提取的文字，未比较排版、图形或样式。\n"," Comparing extracted text only. Layout, graphics and styles are not compared.\n")+
                Diff(first,second,token);
        }catch(OperationCanceledException){throw;}catch{}
        return title+Ui.Pick(" 此格式或大小无法安全提取文字。"," Text comparison unavailable for this format or size.");
        static FileStream Guard(string path){
            if(!PreviewData.SafeFile(path))throw new IOException();
            return new(path,FileMode.Open,FileAccess.Read,FileShare.Read);
        }
    }
    internal static string Diff(string first,string second,CancellationToken token){
        if(first.Length>300000 || second.Length>300000)return Ui.Pick("文本过长，未逐行比较。","Too much text for line comparison.");
        var a=first.ReplaceLineEndings("\n").Split('\n');var b=second.ReplaceLineEndings("\n").Split('\n');
        if(a.SequenceEqual(b))return Ui.Pick("提取的文本相同。","Extracted text matches.");
        if((long)(a.Length+1)*(b.Length+1)>4000000)return Ui.Pick("行数过多，未逐行比较。","Too many lines for comparison.");
        var lengths=new int[a.Length+1,b.Length+1];
        for(int i=a.Length-1;i>=0;i--){
            token.ThrowIfCancellationRequested();
            for(int j=b.Length-1;j>=0;j--)lengths[i,j]=a[i]==b[j]?1+lengths[i+1,j+1]:Math.Max(lengths[i+1,j],lengths[i,j+1]);
        }
        int x=0,y=0;var output=new StringBuilder();
        while(x<a.Length || y<b.Length){
            if(x<a.Length && y<b.Length && a[x]==b[y]){x++;y++;continue;}
            if(x<a.Length && (y==b.Length || lengths[x+1,y]>=lengths[x,y+1]))output.AppendLine($"− A{x+1}  {a[x++]}");
            else output.AppendLine($"+ B{y+1}  {b[y++]}");
        }
        return output.ToString();
    }
}
