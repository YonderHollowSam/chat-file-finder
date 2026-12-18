// SPDX-License-Identifier: MPL-2.0
using Microsoft.Win32;
using System;
using System.IO;
using System.Linq;
using System.Windows;
using Watch;

namespace WatchDesktop;

public partial class Details : Window
{
    private Profile profile;
    private readonly MainWindow host;
    private View? data;
    private string? lane;
    private Evidence[] rows=[];
    public Details(MainWindow main,Profile source)
    {
        profile=source;host=main;
        InitializeComponent();
        CodexLaunch.Graphite.Apply(this);
        ResetProfile(source);
    }
    internal void Relabel()
    {
        CodexLaunch.LanguagePack.Columns(Projects,HeaderRows,Items);
        if(data!=null)UpdateData(data,lane,true);
    }
    public void ResetProfile(Profile source)
    {
        profile=source;data=null;lane=null;
        DirectoryLabel.Text=source.Prefix+"  ·  "+source.Home+(source.TextLog!=null?"\n"+Ui.T("手选日志")+"  "+source.TextLog:"");
        Heading.Text=Ui.T("等待读取");
        Health.Text=Stats.Text="";
        Projects.ItemsSource=null;Items.ItemsSource=null;HeaderRows.ItemsSource=null;HeaderStatus.Text=""; rows=[];
    }
    public void UpdateData(View snapshot,string? id,bool force=false)
    {
        if(force)DirectoryLabel.Text=profile.Prefix+"  ·  "+profile.Home+(profile.TextLog!=null?"\n"+Ui.T("手选日志")+"  "+profile.TextLog:"");
        var current=snapshot.Lanes.FirstOrDefault(l=>l.Id==id);
        Heading.Text=current?.Caption??Ui.T("未选择线程");
        string effort=current?.Effort is {Length:>0} v ? v : Ui.T("未知");
        Stats.Text=Ui.English?$"Effort {effort}   ·   History {snapshot.Total-snapshot.Live}   ·   Live {snapshot.Live}   ·   Reroutes {current?.Changes??0}   ·   Last scan {snapshot.Scan:HH:mm:ss}":$"推理强度 {effort}    ·    回放 {snapshot.Total-snapshot.Live} 条    ·    实时 {snapshot.Live} 条    ·    本轮改道 {current?.Changes??0} 条    ·    最近检查 {snapshot.Scan:HH:mm:ss}";
        string health=string.Join("\n\n",snapshot.Sources);
        if(Health.Text!=health) Health.Text=health;
        HeaderStatus.Text=snapshot.Sources.ElementAtOrDefault(1)??snapshot.Diagnostic;
        if(force || !(snapshot.Headers??[]).SequenceEqual(data?.Headers??[]))
            HeaderRows.ItemsSource=snapshot.Headers;
        bool change=force || lane!=id || data?.Total!=snapshot.Total;
        data=snapshot;lane=id;
        if(change) {
            Projects.ItemsSource=snapshot.Lanes;
            Refresh();
        }
    }
    void FocusProject(object sender,System.Windows.Input.MouseButtonEventArgs args)
    {
        if(Projects.SelectedItem is Lane row)host.FocusLane(row.Id);
    }
    void Filter(object sender,RoutedEventArgs args){if(data!=null)Refresh();}
    void Refresh()
    {
        if(data==null)return;
        rows=data.Recent.Where(x=>(Only.IsChecked!=true || x.Lane==lane) &&
            (Period.SelectedIndex switch {1=>!x.Replay, 2=>x.Replay,3=>x.Server!="",_=>true})).ToArray();
        static string Value(string text)=>text.Length==0?Ui.T("未知"):text;
        Items.ItemsSource=rows.Select(e=>new {e.Epoch,e.Clock,Thread=e.Owner.Thread==""?Ui.T("未归属"):Identity.Short(e.Owner.Thread),
            e.Scope,e.Label,Request=Value(e.Request),Server=Value(e.Server),
            Response=Value(Identity.Short(e.Response)),Source=e.SourceLabel,e.ReportNote}).ToArray();
    }
    void Export(object sender,RoutedEventArgs args)
    {
        if(data==null)return;
        var picker=new SaveFileDialog{AddToRecent=false,Filter=Ui.Pick("JSON 文件|*.json","JSON files|*.json"),FileName="model-watch-"+DateTime.Now.ToString("yyyyMMdd-HHmmss")+".json"};
        if(picker.ShowDialog(this)!=true)return;
        try {
            using var stream=new FileStream(picker.FileName,FileMode.CreateNew,FileAccess.Write);
            using var writer=new StreamWriter(stream);
            writer.Write(Ledger.Export(data with{Recent=rows}));
        } catch { MessageBox.Show(this,Ui.T("未写入文件。请选择可写目录及未使用的文件名。"),Ui.T("导出")); }
    }
    void Set(string? folder,string? log,bool wsl)
    {
        try{host.Change(Profile.Open(folder,log,wsl));}
        catch{MessageBox.Show(this,Ui.T("请选择同一环境中的可读目录和日志。"),Ui.T("来源"));}
    }
    void Browse(bool wsl)
    {
        var dialog=new OpenFolderDialog{Title=wsl?Ui.T("选择 WSL 中的 .codex 目录"):Ui.T("选择 .codex 目录")};
        if(dialog.ShowDialog(this)==true)Set(dialog.FolderName,null,wsl);
    }
    void ChooseHome(object sender,RoutedEventArgs args)=>Browse(false);
    void ChooseWsl(object sender,RoutedEventArgs args)=>Browse(true);
    void DefaultHome(object sender,RoutedEventArgs args)=>Set(null,null,false);
    void ChooseLog(object sender,RoutedEventArgs args)
    {
        var picker=new OpenFileDialog{Title=Ui.T("选择 Codex TUI 文本日志"),Filter=Ui.Pick("文本日志|*.log;*.log.*;*.txt","Text logs|*.log;*.log.*;*.txt")};
        if(picker.ShowDialog(this)==true) Set(profile.Manual?profile.Home:null,picker.FileName,profile.Wsl);
    }
}
