// SPDX-License-Identifier: MPL-2.0
using System;
using System.Linq;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using System.Threading;
using System.Threading.Tasks;
using System.Collections.Generic;
using Microsoft.Win32;
using Watch;
using Forms=System.Windows.Forms;

namespace CodexLaunch;

internal sealed class Notices:IDisposable {
    Forms.NotifyIcon? tray;
    System.Drawing.Icon? icon;
    readonly DispatcherTimer hide=new(){Interval=TimeSpan.FromSeconds(15)};
    internal Notices(){hide.Tick+=(_,_)=>{hide.Stop();if(tray!=null)tray.Visible=false;};}
    internal void Show(Window host,string text){
        try{
            if(tray==null){
                icon=System.Drawing.Icon.ExtractAssociatedIcon(Environment.ProcessPath!);
                tray=new Forms.NotifyIcon{Icon=icon??System.Drawing.SystemIcons.Application,Text="Chat File Finder"};
                tray.BalloonTipClicked+=(_,_)=>host.Dispatcher.InvokeAsync(()=>{if(host.IsLoaded){host.WindowState=WindowState.Normal;host.Activate();}});
            }
            tray.Visible=true;tray.ShowBalloonTip(5000,"Chat File Finder",text,Forms.ToolTipIcon.Info);
            hide.Stop();hide.Start();
        }catch{/* System notification policy may suppress balloons. */}
    }
    public void Dispose(){hide.Stop();tray?.Dispose();icon?.Dispose();}
}

public partial class TaskBoard:Window {
    readonly SearchLibrary store;
    readonly CancellationTokenSource lifetime=new();
    readonly DispatcherTimer timer=new(){Interval=TimeSpan.FromSeconds(6)};
    readonly TaskReader reader=new();
    readonly CompletionGate gate=new(DateTimeOffset.Now);
    readonly Notices notices=new();
    sealed record ProjectChoice(string Path){public string Label=>Path==""?Ui.T("全部项目"):Path;}
    JobRow[] jobs=[];
    Deliverable[] candidates=[];
    bool refreshing,filling,working;
    string? key;
    internal TaskBoard(SearchLibrary library){
        store=library;
        InitializeComponent();Graphite.Apply(this);
        Alert.IsChecked=!store.Profile.Manual;
        Hint.Text=Ui.Pick("选择任务，再读取本轮文件。通知仅在看板打开时有效，最小化可继续监测。",
            "Select a task to load its files. Keep this window open or minimized for notifications.");
        Buttons();
        timer.Tick+=(_,_)=>Update();
        Loaded+=(_,_)=>{Update();timer.Start();};
        Closed+=(_,_)=>{timer.Stop();lifetime.Cancel();notices.Dispose();};
    }
    void Reload(object sender,RoutedEventArgs e)=>Update(true);
    async void Update(bool force=false){
        if(refreshing || lifetime.IsCancellationRequested)return;
        refreshing=true;Refresh.IsEnabled=false;var token=lifetime.Token;
        try{
            var next=await Task.Run(()=>reader.Scan(store.Profile,store.State,token,force),token);
            if(token.IsCancellationRequested)return;
            var completed=gate.Observe(next);
            if(completed>0 && Alert.IsChecked==true)
                notices.Show(this,Ui.Pick($"有 {completed} 个任务完成。打开看板查看本轮文件。",$"{completed} tasks completed. Review files in Tasks."));
            var path=(Projects.SelectedItem as ProjectChoice)?.Path;
            var projects=next.Select(x=>x.Chat.Project).Distinct(StringComparer.OrdinalIgnoreCase).Order().Prepend("").Select(x=>new ProjectChoice(x)).ToArray();
            int count=next.Count(RecentActivity);
            Summary.Text=Ui.Pick($"{projects.Length-1} 个项目 · {count} 个活动轮次",$"{projects.Length-1} projects · {count} active turns");
            Coverage.Text=Ui.Pick($"最近 80 个会话 · 每份末尾 4 MiB · 跳过 {reader.Skipped}",$"Latest 80 chats · 4 MiB tails · {reader.Skipped} skipped");
            if(!working && !Projects.IsDropDownOpen && !Jobs.IsMouseCaptureWithin){
                bool changed=!jobs.SequenceEqual(next) || Projects.Items.Count==0 || force;
                if(!changed && Active.IsChecked!=true){Jobs.Items.Refresh();return;}
                jobs=next;
                filling=true;
                Projects.ItemsSource=projects;Projects.SelectedItem=projects.FirstOrDefault(x=>x.Path==path)??projects[0];
                filling=false;
                Render();
            }
        }catch(OperationCanceledException){}catch{Coverage.Text=Ui.Pick("读取失败，显示上次结果","Read failed. Previous results shown.");}
        finally{refreshing=false;Refresh.IsEnabled=true;}
    }
    static bool RecentActivity(JobRow row)=>row.State is "进行中" or "有活动" && DateTimeOffset.Now-row.At<=TimeSpan.FromMinutes(5);
    void Filter(object sender,RoutedEventArgs args){if(IsLoaded&&!filling)Render();}
    void Render(){
        var selected=(Projects.SelectedItem as ProjectChoice)?.Path;
        var visible=jobs.Where(x=>(string.IsNullOrEmpty(selected)||x.Chat.Project==selected) &&
            (Active.IsChecked!=true||RecentActivity(x))).ToArray();
        filling=true;
        if(Jobs.ItemsSource is JobRow[] previous && previous.SequenceEqual(visible)){
            Jobs.Items.Refresh();filling=false;return;
        }
        Jobs.ItemsSource=visible;Jobs.SelectedItem=visible.FirstOrDefault(x=>x.Key==key);
        filling=false;ChangeJob();
    }
    void PickJob(object sender,SelectionChangedEventArgs e){if(!filling && IsLoaded)ChangeJob();}
    void ChangeJob(){
        var row=Jobs.SelectedItem as JobRow;
        if(row?.Key!=key){
            key=row?.Key;candidates=[];Files.ItemsSource=null;
            SelectedJob.Text=row==null?"":row.Project+" · "+Identity.Short(row.Turn);
            Hint.Text=Ui.Pick("只列本轮明确引用或改动的现存文件。请核对内容，ZIP 不加密。","Review current files before export. ZIP contents are not encrypted.");
        }
        Buttons();
    }
    void Buttons(){
        Jobs.IsEnabled=Active.IsEnabled=Projects.IsEnabled=Files.IsEnabled=!working;
        Add.IsEnabled=Read.IsEnabled=key!=null && !working;
        Export.IsEnabled=!working && candidates.Any(x=>x.Checked);
    }
    internal void CheckedFile(object sender,RoutedEventArgs e){
        if(sender is CheckBox {DataContext:Deliverable item} box)item.Checked=box.IsChecked==true;
        Buttons();
    }
    async void Find(object sender,RoutedEventArgs e){
        if(working || Jobs.SelectedItem is not JobRow job)return;
        working=true;Buttons();var token=lifetime.Token;
        Hint.Text=Ui.Pick("正在核对所选轮次…","Reading selected turn…");
        try{
            var result=await Task.Run(()=>{
                var state=store.State;
                if(state.Blocks(job.Chat.Project))throw new IOException();
                var scan=ConversationFiles.Read(job.Chat,true,token,true,onlyTurn:job.Turn);
                var files=scan.Hits.Select(x=>Deliverable.Inspect(x.FullPath,x.Source,state)).OfType<Deliverable>().ToArray();
                return (files,skipped:scan.Skipped+scan.Unresolved+scan.Hits.Length-files.Length);
            },token);
            candidates=result.files;Files.ItemsSource=candidates;
            Hint.Text=Ui.Pick($"{candidates.Length} 个候选 · 跳过 {result.skipped} 项。只打包勾选文件的当前内容，引用不代表由本轮生成。",
                $"{candidates.Length} candidates · {result.skipped} skipped. Verify references and current contents before selecting.");
        }catch{candidates=[];Files.ItemsSource=null;Hint.Text=Ui.Pick("无法读取本轮记录。","Cannot read this turn.");}
        finally{working=false;Buttons();}
    }
    void AddFiles(object sender,RoutedEventArgs e){
        var picker=new OpenFileDialog{Multiselect=true,CheckFileExists=true,DereferenceLinks=false,AddToRecent=false};
        if(picker.ShowDialog(this)!=true)return;
        try{
            var state=store.State;
            var before=candidates.Length;
            candidates=candidates.Concat(picker.FileNames.Select(x=>Deliverable.Inspect(x,"手动添加",state)).OfType<Deliverable>())
                .DistinctBy(x=>x.Path,StringComparer.OrdinalIgnoreCase).ToArray();
            Files.ItemsSource=candidates;Buttons();
            Hint.Text=Ui.Pick($"加入 {candidates.Length-before} 份。重复、受限及疑似敏感文件已跳过。",$"Added {candidates.Length-before}. Duplicates and restricted files skipped.");
        }catch{Hint.Text=Ui.Pick("无法添加文件。","Cannot add files.");}
    }
    async void Pack(object sender,RoutedEventArgs e){
        var files=candidates.Where(x=>x.Checked).ToArray();
        if(working || files.Length==0)return;
        var owner=Jobs.SelectedItem as JobRow;
        if(owner==null)return;
        var dialog=new SaveFileDialog{FileName="Delivery-"+DateTime.Now.ToString("yyyyMMdd-HHmmss")+".zip",
            Filter="ZIP|*.zip",DefaultExt=".zip",OverwritePrompt=false,AddToRecent=false};
        string title=Ui.Pick($"仅包含以下 {files.Length} 份文件，ZIP 未加密。请核对内容和文件名。",$"{files.Length} files in an unencrypted ZIP. Check names and contents.");
        var names=string.Join("\n",files.Take(10).Select(f=>f.Name))+(files.Length>10?"\n…":"");
        if(MessageBox.Show(this,title+"\n\n"+names,"Chat File Finder",MessageBoxButton.OKCancel,MessageBoxImage.None,MessageBoxResult.Cancel)!=MessageBoxResult.OK ||
           dialog.ShowDialog(this)!=true)return;
        var path=dialog.FileName;var token=lifetime.Token;
        working=true;Buttons();Hint.Text=Ui.Pick("打包中…","Exporting…");
        try{
            await Task.Run(()=>{
                var state=store.State;
                if(state.Blocks(owner.Chat.Project))throw new IOException();
                Deliverable.Pack(files,path,state,token);
            },token);
            Hint.Text=Ui.Pick($"已打包 {files.Length} 份文件 · ",$"Exported {files.Length} files · ")+path;
        }catch{Hint.Text=Ui.Pick("未完成。请检查文件是否变更、重名、受限或超过 500 份 / 2 GiB。","Export failed. Check changes, destination, permissions and 500-file / 2 GiB limits.");}
        finally{working=false;Buttons();}
    }
}
