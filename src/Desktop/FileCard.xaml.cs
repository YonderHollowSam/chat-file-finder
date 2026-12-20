// SPDX-License-Identifier: MPL-2.0
using Watch;
using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;
using WatchDesktop;

namespace CodexLaunch;

public partial class FileCard:UserControl
{
    public FileCard(){InitializeComponent();}
    internal void ExpandForLauncher()
    {
        SearchHome.Visibility=ActionRow.Visibility=Visibility.Visible;
        DirectHeader.Children.Remove(FromChat);
        ActionRow.Children.Insert(0,FromChat);
        FromChat.Background=Brushes.WhiteSmoke;
        FromChat.Foreground=Brushes.Black;
        FromChat.FontWeight=FontWeights.SemiBold;
        FromChat.FontSize=14;
        FromChat.Height=40;
        Surface.Padding=new Thickness(18,16,18,12);
    }
    internal void RefreshLanguage()=>Status.Text=Ui.Reword(Status.Text);
    internal Action<string>? LocateInShell;
    internal Func<string?>? PickForLocation;
    internal event Action? Submitted;
    internal Action<string>? OpenInShell;
    internal static void AllowSingleDrop(Window window,Action<string?> submit)
    {
        window.AllowDrop=true;
        window.PreviewDragOver+=(_,e)=>{
            e.Effects=e.Data.GetDataPresent(DataFormats.FileDrop) || e.Data.GetDataPresent(DataFormats.UnicodeText)
                ? DragDropEffects.Copy : DragDropEffects.None;
            e.Handled=true;
        };
        window.PreviewDrop+=(_,e)=>{
            e.Handled=true;
            try{submit(DirectOpen.ReadDrop(e.Data));}
            catch{submit("");}
        };
    }
    void InputChanged(object sender,TextChangedEventArgs e)
    {
        if(Status==null)return;
        Status.Text=Ui.T("可粘贴或拖入本地文件和文件夹。");
        Status.Foreground=Brushes.Silver;
    }
    void InputKey(object sender,KeyEventArgs e)
    {
        if(e.Key==Key.Enter){e.Handled=true;OpenPath(PathBox.Text);}
        else if(e.Key==Key.Escape){e.Handled=true;PathBox.Clear();}
    }
    internal void ShowResult(OpenResult result)
    {
        PathBox.Text=result.File??"";
        PathBox.CaretIndex=PathBox.Text.Length;
        Status.Text=result.Error??result.SuccessMessage;
        Status.Foreground=result.Ready?Brushes.Silver:Brushes.White;
        if(result.Ready)Submitted?.Invoke();
    }
    internal void OpenPath(string? raw)
    {
        ShowResult(raw==null?new OpenResult(null,DirectOpen.OneFile):DirectOpen.Open(raw,OpenInShell));
    }
    internal string? PreferredThread {get;set;}
    void ShowFinder(object sender,RoutedEventArgs e)=>Finder.ShowSearch();
    void Find(bool recent)=>ChatPicker.OpenFor(Window.GetWindow(this),PreferredThread,
        SearchHome.Visibility==Visibility.Visible?Keyword.Text.Trim():null,recent);
    void FromChatClick(object sender,RoutedEventArgs e)=>Find(false);
    void RecentClick(object sender,RoutedEventArgs e)=>Find(true);
    void HistoryClick(object sender,RoutedEventArgs e)=>ChatPicker.OpenFor(Window.GetWindow(this),PreferredThread,Keyword.Text.Trim(),history:true);
    void SearchKey(object sender,KeyEventArgs e){
        if(e.Key==Key.Enter){e.Handled=true;if(Keyboard.Modifiers==ModifierKeys.Control)HistoryClick(sender,e);else Find(true);}
        else if(e.Key==Key.Escape){e.Handled=true;Keyword.Clear();}
    }
    void PasteClick(object sender,RoutedEventArgs e)=>OpenPath(DirectOpen.ClipboardPath());
    void OpenClick(object sender,RoutedEventArgs e)=>OpenPath(PathBox.Text);
    string? ChooseFile(string title)
    {
        var picker=new OpenFileDialog{Title=Ui.T(title),CheckFileExists=true,Multiselect=false,
            DereferenceLinks=false,AddToRecent=false};
        return picker.ShowDialog(Window.GetWindow(this))==true?picker.FileName:null;
    }
    void BrowseClick(object sender,RoutedEventArgs e)
    {
        if(ChooseFile("选择用默认应用打开的文件") is {} path)OpenPath(path);
    }
    void LocateClick(object sender,RoutedEventArgs e)
    {
        try{
            string? path=PathBox.Text;
            if(string.IsNullOrWhiteSpace(path))
                path=PickForLocation!=null?PickForLocation():ChooseFile("选择要定位的文件");
            if(path==null)return;
            // Only reveal the current path. Never launch the file or submit the quick panel.
            var result=DirectOpen.Resolve(path);
            if(result.File is not {} file){
                Status.Text=result.Error;
                return;
            }
            if(LocateInShell!=null)LocateInShell(file);
            else DirectOpen.Locate(file);
            PathBox.Text=file;
            PathBox.CaretIndex=file.Length;
            Status.Text=result.IsDirectory?result.SuccessMessage:Ui.T("已请求在资源管理器中选中文件。");
            Status.Foreground=Brushes.Silver;
        }catch{Status.Text=Ui.T("无法在资源管理器中定位文件。");}
    }
}

internal static class QuickFiles
{
    static Window? tool;
    internal static void RefreshLanguage(){
        if(tool==null)return;
        tool.Title=Ui.T("对话文件助手 · 文件直开");
        ((FileCard)tool.Content).RefreshLanguage();
    }
    internal static Window Create(OpenResult? result=null)
    {
        var card=new FileCard{Width=496,Height=142,Margin=new Thickness(18)};
        var window=new Window {
            Title=Ui.T("对话文件助手 · 文件直开"),Content=card,Icon=(ImageSource)Application.Current.FindResource("AppIcon"),
            Background=new SolidColorBrush(Color.FromRgb(16,16,16)),WindowStartupLocation=WindowStartupLocation.CenterScreen,
            ResizeMode=ResizeMode.CanMinimize,SizeToContent=SizeToContent.WidthAndHeight
        };
        Graphite.Apply(window);
        FileCard.AllowSingleDrop(window,card.OpenPath);
        window.PreviewKeyDown+=(_,e)=>{if(e.Key==Key.Escape){e.Handled=true;window.Close();}};
        window.ContentRendered+=(_,_)=>card.PathBox.Focus();
        card.Submitted+=window.Close;
        if(result!=null)card.ShowResult(result);
        return window;
    }
    internal static void ShowPanel(Window? owner=null,OpenResult? result=null)
    {
        if(tool==null) {
            tool=Create(result);
            if(owner?.IsVisible==true)tool.Owner=owner;
            tool.Closed+=(_,_)=>tool=null;
        } else if(result!=null)((FileCard)tool.Content).ShowResult(result);
        ((FileCard)tool.Content).PreferredThread=(owner as WatchDesktop.MainWindow)?.CurrentThread;
        tool.WindowState=WindowState.Normal;
        tool.Show();tool.Activate();
    }
    internal static void Open(string? raw)
    {
        var result=raw==null?new OpenResult(null,DirectOpen.OneFile):DirectOpen.Open(raw);
        if(!result.Ready)ShowPanel(null,result);
    }

    // A desktop drop or a shortcut may be invoked while the tray process exists.
    // Resolve it before the launcher's mutex. No clipboard or path is sent via IPC.
    internal static int Run(string[] args)
    {
        LanguagePack.ReadPreference();
        OpenResult? result=null;
        if(args is ["--versions"] or ["--usage"] or ["--tasks"]){
            var independent=new App();
            independent.InitializeComponent();LanguagePack.Load(true);
            independent.ShutdownMode=ShutdownMode.OnMainWindowClose;
            Window standalone;
            if(args[0]=="--tasks")standalone=new TaskBoard(SearchLibrary.Current);
            else if(args[0]=="--usage"){
                var usage=new UsageWindow(Profile.Open());
                usage.Loaded+=(_,_)=>usage.UseLocal();
                standalone=usage;
            }else standalone=new RevisionWindow(SearchLibrary.Current,[]);
            independent.MainWindow=standalone;
            return independent.Run(standalone);
        }
        if(args is ["--quick-search"]){
            var quickApp=new App();
            quickApp.InitializeComponent();LanguagePack.Load(true);
            quickApp.ShutdownMode=ShutdownMode.OnMainWindowClose;
            var finder=new Finder(SearchLibrary.Current);
            quickApp.MainWindow=finder;
            Finder.AttachStandalone(finder);
            return quickApp.Run(finder);
        }
        if(args is ["--file-center"]){
            var filesApp=new App();
            filesApp.InitializeComponent();
            LanguagePack.Load(true);
            filesApp.ShutdownMode=ShutdownMode.OnMainWindowClose;
            var picker=new ChatPicker(Profile.Open(),null);
            filesApp.MainWindow=picker;
            return filesApp.Run(picker);
        }
        if(args is ["--file"]) {}
        else if(args is ["--clipboard"]) {
            string? clip=DirectOpen.ClipboardPath();
            result=clip==null ? new(null,DirectOpen.OneFile):DirectOpen.Open(clip);
        }
        else if(args is ["--file",var file])result=DirectOpen.Open(file);
        else if(args.Length==1 && !args[0].StartsWith("--"))result=DirectOpen.Open(args[0]);
        else if(args.Length==1)return 2;
        else result=new(null,DirectOpen.OneFile);
        if(result?.Ready==true)return 0;
        var app=new App();
        app.InitializeComponent();
        LanguagePack.Load(true);
        app.ShutdownMode=ShutdownMode.OnMainWindowClose;
        var window=Create(result);
        app.MainWindow=window;
        return app.Run(window);
    }
}
