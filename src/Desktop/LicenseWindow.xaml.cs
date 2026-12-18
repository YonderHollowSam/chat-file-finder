// SPDX-License-Identifier: MPL-2.0
using System;
using System.IO;
using System.Windows;
using Microsoft.Win32;
using Watch;

namespace CodexLaunch;

internal static class SourceBundle
{
    internal static string Filename=>$"chat-file-finder-{Versions.Current}-source.zip";
    static Stream? Open(string name)=>typeof(SourceBundle).Assembly.GetManifestResourceStream(name);
    internal static bool Available {get {using var stream=Open("Watch.Source.zip");return stream!=null;}}
    internal static string License {
        get {
            using var text=new StreamReader(Open("Watch.LICENSE")??throw new InvalidDataException());
            return text.ReadToEnd();
        }
    }
    // Only read the compiled resource. Never enumerate local projects, logs or accounts.
    internal static void Save(string path)
    {
        if(!path.EndsWith(".zip",StringComparison.OrdinalIgnoreCase))throw new ArgumentException();
        using var zip=Open("Watch.Source.zip")??throw new InvalidDataException();
        var target=Path.GetFullPath(path);
        var staging=target+"."+Guid.NewGuid().ToString("N")+".tmp";
        bool created=false;
        try{
            using(var file=new FileStream(staging,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
                created=true;
                zip.CopyTo(file);
            }
            File.Move(staging,target,false);
            created=false;
        }finally{
            if(created)File.Delete(staging);
        }
    }
}
public partial class LicenseWindow:Window
{
    public LicenseWindow()
    {
        InitializeComponent();
        Graphite.Apply(this);
        Product.Text=Ui.T("对话文件助手")+"  ·  "+Versions.Current;
        Terms.Text=SourceBundle.License;
        SaveSource.IsEnabled=SourceBundle.Available;
        Summary.Text=SourceBundle.Available?
            Ui.Pick("本版源码已随程序提供，可离线导出 ZIP。导出只包含构建时打包的项目文件，不会读取你的对话、账户或工作目录。",
                "Export the source for this version offline. The ZIP contains only files packaged at build time. Your chats, account and workspace are not scanned."):
            Ui.Pick("开发构建未嵌入源码，请查看构建时使用的源码目录。","This development build uses the original source tree and has no embedded ZIP.");
    }
    void CloseClick(object sender,RoutedEventArgs e)=>Close();
    void ExportClick(object sender,RoutedEventArgs e)
    {
        var picker=new SaveFileDialog{Title=Ui.T("导出本版源码"),FileName=SourceBundle.Filename,
            Filter="ZIP (*.zip)|*.zip",AddToRecent=false,DefaultExt=".zip",OverwritePrompt=false};
        try{
            if(picker.ShowDialog(this)!=true)return;
            SourceBundle.Save(picker.FileName);
            ResultText.Text=Ui.Pick("源码已导出。","Source ZIP saved.");
        }catch{
            ResultText.Text=Ui.Pick("未写入。请使用新的 ZIP 文件名并检查权限。","Choose a new ZIP filename in a writable folder.");
        }
    }
}
