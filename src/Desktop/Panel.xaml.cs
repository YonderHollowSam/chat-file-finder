// SPDX-License-Identifier: MPL-2.0
using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Forms=System.Windows.Forms;
using Watch;
using WatchDesktop;

namespace CodexLaunch;

internal class LaunchOps
{
    internal virtual Install? Locate()=>Install.Find();
    internal virtual Result Check(Install pkg,CancellationToken token)=>Probe.Check(pkg,token);
    internal virtual bool Busy()=>StockInstall.Busy();
    internal virtual bool Running()=>Install.Running();
    internal virtual void Regular()=>Install.Open();
    internal virtual bool Verified(Install pkg)=>new StockInstall(pkg.Root).Verify();
    internal virtual void Monitored(Install pkg)
    {
        var info=new StockInstall(pkg.Root).Options();
        if(Busy())throw new InvalidOperationException();
        using var p=Process.Start(info)??throw new InvalidOperationException();
    }
    internal virtual DesktopStatus Poll(StartupLog log)=>log.Poll();
}

public partial class Launcher:Window
{
    readonly Profile profile;
    readonly LaunchOps ops;
    UpdateController? updates;
    void ShowUpdates(object? sender,RoutedEventArgs? args)=>(updates??=new UpdateController(this)).Show();
    readonly string? settings;
    readonly DispatcherTimer clock=new(){Interval=TimeSpan.FromMilliseconds(250)};
    readonly Stopwatch time=new();
    readonly EventWaitHandle restoreSignal;
    readonly RegisteredWaitHandle restoreWait;
    readonly System.Drawing.Icon icon;
    internal readonly Forms.NotifyIcon Tray;
    MainWindow? viewer;
    CancellationTokenSource? operation;
    Action? main,alt;
    bool quitting,exitRequested;
    internal static bool ReadMonitoringChoice(string? path)=>LocalPreferences.Read(path)=="1";
    bool Monitor=>MonitorToggle.IsChecked==true;
    internal bool Busy=>operation!=null;
    internal MainWindow? Viewer=>viewer;
    internal Launcher(Profile source,LaunchOps? services=null,string? preference=null)
    {
        LanguagePack.Load(services==null);
        InitializeComponent();
        LanguageButton.Content=Ui.English?"中文":"EN";
        Graphite.Apply(this);
        Fit.MaxHeight=Math.Max(320,SystemParameters.WorkArea.Height-62);
        Fit.MaxWidth=Math.Max(320,SystemParameters.WorkArea.Width-28);
        Files.ExpandForLauncher();
        if(services==null)Finder.Attach(this);
        FileCard.AllowSingleDrop(this,Files.OpenPath);
        profile=source;
        ops=services??new LaunchOps();
        if(services==null) {
            updates=new UpdateController(this);
            ContentRendered+=(_,_)=>updates.Start();
        }
        settings=services!=null?preference:UpdateCatalog.DataRoot is {} data?
            Path.Combine(data,"ChatFileFinder","monitor-enabled.txt"):null;
        bool enabled=ReadMonitoringChoice(settings);
        MonitorToggle.IsChecked=enabled;
        ViewMonitor.IsEnabled=enabled;
        icon=System.Drawing.Icon.ExtractAssociatedIcon(Environment.ProcessPath!)??
            (System.Drawing.Icon)System.Drawing.SystemIcons.Application.Clone();
        Tray=new Forms.NotifyIcon{Icon=icon,Visible=true,Text=Ui.T("对话文件助手")};
        var menu=Graphite.Menu();
        menu.Items.Add(Ui.T("启动助手"),null,(_,_)=>Dispatcher.InvokeAsync(Restore));
        menu.Items.Add(Ui.T("版本与更新"),null,(_,_)=>Dispatcher.InvokeAsync(()=>ShowUpdates(null,null)));
        menu.Items.Add(Ui.T("任务看板"),null,(_,_)=>Dispatcher.InvokeAsync(ShowBoard));
        menu.Items.Add(Ui.T("用量分析"),null,(_,_)=>Dispatcher.InvokeAsync(ShowUsage));
        menu.Items.Add(Ui.T("模型监测"),null,(_,_)=>Dispatcher.InvokeAsync(()=>{if(Monitor)ShowMonitor();else Restore();}));
        menu.Items.Add(Ui.T("从对话选文件"),null,(_,_)=>Dispatcher.InvokeAsync(()=>ChatPicker.OpenFor(null,viewer?.CurrentThread)));
        menu.Items.Add(Ui.T("快捷搜索"),null,(_,_)=>Dispatcher.InvokeAsync(Finder.ShowSearch));
        menu.Items.Add(Ui.T("文件直开"),null,(_,_)=>Dispatcher.InvokeAsync(()=>QuickFiles.ShowPanel()));
        menu.Items.Add(Ui.T("粘贴并打开文件"),null,(_,_)=>Dispatcher.InvokeAsync(()=>QuickFiles.Open(DirectOpen.ClipboardPath())));
        menu.Items.Add(Ui.T("退出助手"),null,(_,_)=>Dispatcher.InvokeAsync(Quit));
        Tray.ContextMenuStrip=menu;
        Tray.MouseClick+=(_,e)=>{if(e.Button==Forms.MouseButtons.Left)Dispatcher.InvokeAsync(Restore);};
        Tray.BalloonTipClicked+=(_,_)=>Dispatcher.InvokeAsync(()=>{if(Monitor)ShowMonitor();else Restore();});
        restoreSignal=new EventWaitHandle(false,EventResetMode.AutoReset,@"Local\"+Bridge.Name(profile)+"-open");
        restoreWait=ThreadPool.RegisterWaitForSingleObject(restoreSignal,(_,_)=>Dispatcher.InvokeAsync(Restore),null,-1,false);
        MainAction.Click+=(_,_)=>main?.Invoke();
        Alt.Click+=(_,_)=>alt?.Invoke();
        clock.Tick+=(_,_)=>ClockText.Text=time.Elapsed.ToString(@"mm\:ss");
        StateChanged+=(_,_)=>{if(WindowState==WindowState.Minimized)Hide();};
        Idle();
    }

    double checkedSeconds;
    string Passed()=>Ui.Pick($"通过  ·  {checkedSeconds:0.0} 秒",$"Ready  ·  {checkedSeconds:0.0} s");
    void SwitchLanguage(object sender,RoutedEventArgs args)
    {
        if(Busy)return;
        bool saved=LanguagePack.Apply(!Ui.English,settings!=null && ops.GetType()==typeof(LaunchOps));
        LanguageButton.Content=Ui.English?"中文":"EN";
        foreach(var block in new[]{Heading,Detail,Foot,Value0,Value1,Value2})
            block.Text=Ui.Reword(block.Text);
        if(Idx1.Text=="✓")Value1.Text=Passed();
        foreach(var b in new[]{MainAction,Alt,UpdatesButton}) {
            if(b.Content is string label)b.Content=Ui.Reword(label);
            if(b.ToolTip is string hint)b.ToolTip=Ui.Reword(hint);
        }
        foreach(Forms.ToolStripItem item in Tray.ContextMenuStrip!.Items)
            item.Text=Ui.Reword(item.Text??"");
        Tray.Text=Ui.T("对话文件助手");
        Files.RefreshLanguage();
        viewer?.LanguageChanged();
        updates?.LanguageChanged();
        QuickFiles.RefreshLanguage();
        if(!saved)Foot.Text=Ui.T("本次选择已生效，无法保存到下次启动。");
    }
    void TitleLine(string title,string detail,string foot)
    {Heading.Text=title;Detail.Text=detail;Foot.Text=foot;}
    void Step(int n,string text,int state)
    {
        var dot=new[]{Dot0,Dot1,Dot2}[n];
        var index=new[]{Idx0,Idx1,Idx2}[n];
        var value=new[]{Value0,Value1,Value2}[n];
        Brush Color(string hex)=>(Brush)new BrushConverter().ConvertFromString(hex)!;
        dot.Background=Color(new[]{"#303030","#383838","#EAEAEA","#484848"}[state]);
        dot.BorderThickness=new Thickness(state is 1 or 3?1:0);
        dot.BorderBrush=Color(state==3?"#F5F5F5":"#959595");
        index.Foreground=Color(new[]{"#ADADAD","#FFFFFF","#111111","#FFFFFF"}[state]);
        index.Text=state==2?"✓":state==3?"!":(n+1).ToString();
        value.Foreground=Color(new[]{"#A5A5A5","#F3F3F3","#DEDEDE","#F4F4F4"}[state]);
        value.Text=text;
    }
    void Actions(string label,Action primary,string? other=null,Action? secondary=null)
    {
        MainAction.Content=label;main=primary;Alt.Content=other;alt=secondary;
        MainAction.IsEnabled=true;Alt.IsEnabled=true;
        Alt.Visibility=other==null?Visibility.Collapsed:Visibility.Visible;
        Alt.ToolTip=other==Ui.T("直接打开")?Ui.T("跳过账户检查，沿用当前监测开关"):null;
    }
    void Idle()
    {
        bool running=ops.Running();
        TitleLine(running?Ui.T("Codex 已在运行"):Ui.T("准备就绪"),
            running?Ui.T("现有任务将保持运行。可查看监测记录或手动检查账户。"):Ui.T("先检查账户连接，通过后再手动启动。选择「直接打开」可跳过检查。"),
            running?Ui.T("已有会话保持原状。诊断开关在全新启动时生效。"):Ui.T("检查不会自动启动客户端，也不会切换网络。"));
        Step(0,running?Ui.T("已找到"):Ui.T("等待检查"),running?2:0);
        Step(1,Ui.T("未检查"),0);Step(2,running?Ui.T("已运行"):Ui.T("等待启动"),running?2:0);
        Actions(Ui.T("检查账户"),CheckAccount,running?Ui.T("切回 Codex"):Ui.T("直接打开"),Open);
    }
    void ToggleClicked(object sender,RoutedEventArgs args)
    {
        ViewMonitor.IsEnabled=Monitor;
        if(!Monitor && viewer!=null){viewer.ShutdownMonitor();viewer=null;analysis?.UseLocal();}
        Foot.Text=Monitor?Ui.T("全新启动时启用诊断。已有任务保持原状。"):
          Ui.T("下次按原方式启动。已启动的诊断进程随原版核心退出。");
        if(settings==null)return;
        try {
            LocalPreferences.Save(settings,Monitor?"1":"0");
        } catch{Foot.Text=Ui.T("本次选择已生效，无法保存到下次启动。");}
    }
    CancellationToken Begin(bool start)
    {
        LanguageButton.IsEnabled=false;
        operation=new();
        MonitorToggle.IsEnabled=!start;
        ClockText.Text="00:00";time.Restart();clock.Start();
        Actions(start?Ui.T("停止等待"):Ui.T("取消检查"),Cancel);
        return operation.Token;
    }
    void End()
    {
        clock.Stop();time.Stop();MonitorToggle.IsEnabled=true;LanguageButton.IsEnabled=true;
        operation?.Dispose();operation=null;
        if(exitRequested)Quit();
    }
    void Cancel()
    {
        MainAction.IsEnabled=false;
        operation?.Cancel();
    }
    void RetryScreen(int i,int sec)
    {
        Step(1,Ui.Pick($"第 {i} 次未成功",$"Attempt {i} failed"),3);
        TitleLine(Ui.T("等待连接恢复"),Ui.Pick($"{sec} 秒后自动进行第 {i+1} 次检查。检查通过后等待你手动打开。",$"Retry {i+1} in {sec} s. Launch stays manual."),
                  Ui.T("最多检查 3 次，期间不切换网络。"));
    }
    async void CheckAccount()
    {
        if(Busy || quitting)return;
        var token=Begin(false);
        try {
            TitleLine(Ui.T("正在准备检查"),Ui.T("正在查找本机的官方客户端。"),Ui.T("检查不会启动桌面应用。"));
            Step(0,Ui.T("查找中"),1);Step(1,Ui.T("等待中"),0);Step(2,Ui.T("等待确认"),0);
            var pkg=await Task.Run(ops.Locate);
            token.ThrowIfCancellationRequested();
            if(pkg==null){MissingClient();return;}
            Step(0,pkg.Version,2);
            string network=Ui.T("沿用系统当前网络，不切换节点。");
            int attempt=0;var elapsed=new Stopwatch();
            var result=await Task.Run(()=>Probe.Retry(i=>{
                attempt=i;elapsed.Restart();
                Dispatcher.Invoke(()=>{
                    Step(1,Ui.Pick($"正在检查  ·  {i} / 3",$"Checking  ·  {i} / 3"),1);
                    TitleLine(Ui.T("正在检查账户连接"),Ui.T("连接失败时会自动重试。检查通过后不会自动打开。"),network);
                });
                var status=ops.Check(pkg,token);elapsed.Stop();return status;
            },seconds=>{
                for(int j=seconds;j>0 && !token.IsCancellationRequested;--j) {
                    int left=j;Dispatcher.Invoke(()=>RetryScreen(attempt,left));
                    token.WaitHandle.WaitOne(1000);
                }
            },token));
            token.ThrowIfCancellationRequested();
            if(result==Result.Ready) {
                bool running=ops.Running();
                checkedSeconds=elapsed.Elapsed.TotalSeconds;
                Step(1,Passed(),2);
                Step(2,running?Ui.T("已运行"):Ui.T("等待点击"),running?2:0);
                TitleLine(Ui.T("账户检查通过"),running?Ui.T("客户端已在运行。切回窗口会保留当前任务。"):
                          Ui.T("请确认下方监测开关，再点击「打开 Codex」。"),network);
                Actions(running?Ui.T("切回 Codex"):Ui.T("打开 Codex"),Open,Ui.T("重新检查"),CheckAccount);
            } else if(result==Result.SignedOut) {
                Step(1,Ui.T("需要登录"),3);
                TitleLine(Ui.T("请在客户端内登录"),Ui.T("当前没有可用的登录状态。请在官方客户端完成登录。"),Ui.T("助手不会读取密码。"));
                Actions(Ui.T("打开 Codex"),Open,Ui.T("重新检查"),CheckAccount);
            } else {
                Step(1,result==Result.Timeout?Ui.T("连接超时"):Ui.T("读取失败"),3);
                TitleLine(Ui.T("暂时无法确认账户"),Ui.T("已尝试 3 次，可检查网络后重试，或选择直接打开。"),Ui.T("不会退出账户或改动网络。"));
                Actions(Ui.T("重新检查"),CheckAccount,Ui.T("直接打开"),Open);
            }
        } catch(OperationCanceledException){ Idle(); Heading.Text=Ui.T("已取消检查"); }
          catch {TitleLine(Ui.T("检查未完成"),Ui.T("请确认 Microsoft Store 版已安装，或稍后重试。"),Ui.T("未修改账户或客户端。"));
                 Actions(Ui.T("重新检查"),CheckAccount,Ui.T("直接打开"),Open);}
        finally {End();}
    }
}
