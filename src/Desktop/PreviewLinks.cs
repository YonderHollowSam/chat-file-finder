// SPDX-License-Identifier: MPL-2.0
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Xml;
using System.Xml.Linq;

namespace CodexLaunch;

// This code parses URIs locally. It never follows a relationship.
internal static class PreviewLinks {
    const string Rel="http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    const string Strict="http://purl.oclc.org/ooxml/officeDocument/relationships";
    const string Package="http://schemas.openxmlformats.org/package/2006/relationships";
    internal static bool Web(XmlReader reader,string name){
        var type=reader.GetAttribute("Type");
        var target=reader.GetAttribute("Target");
        return name.EndsWith(".rels",StringComparison.Ordinal) &&
            reader.LocalName=="Relationship" && reader.NamespaceURI==Package &&
            (type==Rel+"/hyperlink" || type==Strict+"/hyperlink") &&
            target is {Length:>0 and <=8192} && !target.Contains('\\') && !target.Any(char.IsControl) &&
            Uri.TryCreate(target,UriKind.Absolute,out var uri) && uri.Scheme is "http" or "https" &&
            uri.Host.Length!=0 && uri.UserInfo.Length==0;
    }
    static XDocument Read(ZipArchiveEntry entry){
        if(entry.Length>16777216)throw new InvalidDataException();
        using var input=entry.Open();
        using var reader=XmlReader.Create(input,new XmlReaderSettings{
            DtdProcessing=DtdProcessing.Prohibit,XmlResolver=null,MaxCharactersInDocument=16777216});
        return XDocument.Load(reader,LoadOptions.PreserveWhitespace);
    }
    static void Disable(XDocument doc,HashSet<string> ids){
        var seen=new HashSet<string>();
        foreach(var node in doc.Descendants().ToArray()){
            var id=node.Attribute(XName.Get("id",Rel))??node.Attribute(XName.Get("id",Strict));
            if(id==null || !ids.Contains(id.Value))continue;
            seen.Add(id.Value);
            var ns=node.Name.NamespaceName;
            if(node.Name.LocalName=="hyperlink" && ns is "http://schemas.openxmlformats.org/wordprocessingml/2006/main" or "http://purl.oclc.org/ooxml/wordprocessingml/main"){
                // Preserve all runs, run properties, bookmarks and inline drawings in place.
                node.ReplaceWith(node.Nodes().ToArray());
            }else if((node.Name.LocalName=="hyperlink" && ns is "http://schemas.openxmlformats.org/spreadsheetml/2006/main" or "http://purl.oclc.org/ooxml/spreadsheetml/main") ||
                    (node.Name.LocalName is "hlinkClick" or "hlinkHover" && ns is "http://schemas.openxmlformats.org/drawingml/2006/main" or "http://purl.oclc.org/ooxml/drawingml/main")){
                node.Remove();
            }else throw new InvalidDataException();
        }
        if(!seen.SetEquals(ids))throw new InvalidDataException();
        foreach(var container in doc.Descendants().Where(x=>x.Name.LocalName=="hyperlinks" && !x.HasElements).ToArray())container.Remove();
    }
    internal static void Copy(FileStream original,string output,HashSet<string> parts){
        original.Position=0;
        using var zip=new ZipArchive(original,ZipArchiveMode.Read,true);
        var edits=new Dictionary<string,XDocument>(StringComparer.Ordinal);
        foreach(var name in parts){
            int pos=name.LastIndexOf("/_rels/",StringComparison.Ordinal);
            if(pos<0)throw new InvalidDataException();
            var owner=name[..(pos+1)]+name[(pos+7)..^5];
            if(!owner.EndsWith(".xml",StringComparison.Ordinal))throw new InvalidDataException();
            var links=Read(zip.GetEntry(name)??throw new InvalidDataException());
            var ids=new HashSet<string>();
            foreach(var link in links.Root!.Elements().ToArray()){
                if(!string.Equals(link.Attribute("TargetMode")?.Value,"External",StringComparison.OrdinalIgnoreCase))continue;
                var id=link.Attribute("Id")?.Value;
                if(string.IsNullOrEmpty(id)||!ids.Add(id))throw new InvalidDataException();
                link.Remove();
            }
            if(ids.Count==0 || links.Root.Elements().Any(x=>ids.Contains(x.Attribute("Id")?.Value??"")))throw new InvalidDataException();
            var doc=Read(zip.GetEntry(owner)??throw new InvalidDataException());
            Disable(doc,ids);
            edits.Add(name,links);edits.Add(owner,doc);
        }
        using var file=new FileStream(output,FileMode.CreateNew,FileAccess.Write,FileShare.None);
        using var copy=new ZipArchive(file,ZipArchiveMode.Create);
        foreach(var part in zip.Entries){
            using var dest=copy.CreateEntry(part.FullName,CompressionLevel.Fastest).Open();
            if(edits.TryGetValue(part.FullName,out var changed))changed.Save(dest,SaveOptions.DisableFormatting);
            else {using var src=part.Open();src.CopyTo(dest);}
        }
    }
}
