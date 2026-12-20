// SPDX-License-Identifier: MPL-2.0
using System;
using System.Threading.Tasks;
using System.Diagnostics;
using System.Windows;
using System.ComponentModel;
using Watch;
using WatchDesktop;

namespace CodexLaunch;

public partial class Launcher
{
    void EnsureViewer()
    {
        viewer??=new MainWindow(this,profile);
        if(!viewer.DefaultSource)viewer.Change(profile);
    }
    internal void ShowMonitor()
    {
        if(quitting)return;
        viewer??=new MainWindow(this,profile);
        viewer.RestoreWindow();
        if(!Busy)Hide();
    }
    TaskBoard? board;
    void TasksClicked(object sender,RoutedEventArgs e)=>ShowBoard();
    void ShowBoard(){
        if(quitting)return;
        if(board==null){
            board=new TaskBoard(SearchLibrary.Current);
            board.Closed+=(_,_)=>board=null;
        }
        board.Show();board.WindowState=WindowState.Normal;board.Activate();
    }
    internal UsageWindow? analysis;
    void UsageClicked(object sender,RoutedEventArgs e)=>ShowUsage();
    internal void ShowUsage()
    {
        if(quitting)return;
        var input=viewer?.SourceProfile??profile;
        if(analysis==null){
            analysis=new UsageWindow(input);
            analysis.Closed+=(_,_)=>analysis=null;
        }
        if(viewer?.ActiveEngine is {} engine && viewer.Data?.Usage is {} activity)
            analysis.UseShared(engine,activity,viewer.SelectedLane);
        else analysis.UseLocal();
        analysis.Show();analysis.WindowState=WindowState.Normal;analysis.Activate();
    }
    internal void MonitorSourceChanged(Profile input)
    {
        if(analysis!=null && analysis.SourceProfile!=input)analysis.Close();
    }
    void ViewClicked(object sender,RoutedEventArgs e)=>ShowMonitor();
    void TrayClicked(object sender,RoutedEventArgs e)=>Hide();
    void ExitClicked(object sender,RoutedEventArgs e)=>Quit();
    public void Restore()
    {
        if(quitting)return;
        Files.PreferredThread=viewer?.CurrentThread;
        viewer?.HideWindow();
        Show();WindowState=WindowState.Normal;Activate();
    }
    void MissingClient()
    {
        Step(0,Ui.T("未安装"),3);
        Step(1,Ui.T("未检查"),0);
        Step(2,Ui.T("未启动"),0);
        TitleLine(Ui.T("未找到 Codex 桌面版"),
            Ui.T("请先安装 Microsoft Store 版 Codex，再点「重新检查」。"),
            Ui.T("仍可使用文件直开和本地用量分析。"));
        Actions(Ui.T("重新检查"),CheckAccount,Ui.T("返回"),Idle);
    }
    void RunningScreen(bool diagnostic)
    {
        Step(2,Ui.T("已运行"),2);
        TitleLine(Ui.T("Codex 已打开"),diagnostic?Ui.T("客户端已启动，监测窗口可查看本轮模型和并行项目。"):
            Ui.T("助手会继续运行。你可以收起到托盘，或者稍后重新检查账户。"),
            Ui.T("退出助手不会关闭 Codex 或中断任务。"));
        Actions(Ui.T("切回 Codex"),Open,Ui.T("重新检查"),CheckAccount);
    }
    async void Open()=>await Launch();
    async void OpenRegular()=>await Launch(true);
    internal async Task Launch(bool regularOnly=false)
    {
        if(Busy || quitting)return;
        bool requested=Monitor && !regularOnly;
        var token=Begin(true);
        bool sent=false;
        try {
            if(ops.Running()){
                ops.Regular();
                RunningScreen(viewer?.HasConnection==true);
                return;
            }
            TitleLine(Ui.T("正在准备启动"),Ui.T("正在确认客户端安装位置和启动方式。"),Ui.T("不会关闭已有进程。"));
            Step(2,Ui.T("准备中"),1);
            var pkg=await Task.Run(ops.Locate);
            token.ThrowIfCancellationRequested();
            if(pkg==null){MissingClient();return;}
            Step(0,pkg.Version,2);
            bool verified=!requested || await Task.Run(()=>ops.Verified(pkg),token);
            token.ThrowIfCancellationRequested();
            if(!verified) {
                Step(2,Ui.T("未启动"),3);
                TitleLine(Ui.T("暂不能启动诊断"),Ui.T("此版本或核心文件尚未通过兼容性校验。仍可普通打开，模型诊断将保持关闭。"),Ui.T("原版文件与监测偏好保持原样。"));
                Actions(Ui.T("普通打开"),OpenRegular,Ui.T("返回"),Idle);return;
            }
            token.ThrowIfCancellationRequested();
            if(ops.Running()){RunningScreen(false);return;}
            if(requested && ops.Busy()){
                Step(2,Ui.T("已暂停"),3);
                TitleLine(Ui.T("已有后台任务"),Ui.T("检测到其他 Codex 进程，未重复启动。可等待任务结束或使用普通方式打开。"),
                    Ui.T("不会强制退出已有进程。"));
                Actions(Ui.T("返回"),Idle,Ui.T("普通打开"),OpenRegular);return;
            }
            if(requested) EnsureViewer();
            var log=new StartupLog(DateTime.UtcNow);
            if(requested){
                await Task.Run(()=>ops.Monitored(pkg),token); viewer!.Launched();
            }else ops.Regular();
            sent=true;
            token.ThrowIfCancellationRequested();
            Step(2,Ui.T("正在确认"),1);
            TitleLine(Ui.T("正在确认启动结果"),Ui.T("等待桌面版读取账户。停止等待不会关闭已打开的客户端。"),Ui.T("最多等待 55 秒，助手不会自动退出。"));
            var watch=Stopwatch.StartNew();
            while(watch.Elapsed.TotalSeconds<55) {
                token.ThrowIfCancellationRequested();
                var status=await Task.Run(()=>ops.Poll(log));
                token.ThrowIfCancellationRequested();
                if(status==DesktopStatus.Ready) {
                    RunningScreen(requested);
                    if(requested && IsVisible) {viewer!.RestoreWindow();Hide();}
                    return;
                }
                if(status==DesktopStatus.TimedOut) {
                    Step(2,Ui.T("账户请求超时"),3);
                    TitleLine(Ui.T("客户端仍在等待账户"),Ui.T("后台检查与客户端启动是两次独立读取。请在客户端内点「重试」。"),Ui.T("助手不会结束你的客户端。"));
                    Actions(Ui.T("切回 Codex"),Open,Ui.T("重新检查"),CheckAccount);return;
                }
                await Task.Delay(700,token);
            }
            Step(2,ops.Running()?Ui.T("已运行，未确认"):Ui.T("未确认"),3);
            TitleLine(Ui.T("请查看客户端窗口"),Ui.T("未读到启动完成记录。若窗口已正常打开，可继续工作。"),Ui.T("不会自动重试或关闭客户端。"));
            Actions(Ui.T("返回"),Idle,Ui.T("重新检查"),CheckAccount);
        }catch(OperationCanceledException){
            Idle();
            Heading.Text=sent?Ui.T("已停止等待"):Ui.T("已取消启动");
        }catch{
            Step(2,Ui.T("尚未确认"),3);
            TitleLine(Ui.T("未能确认启动结果"),Ui.T("请先查看客户端是否已打开。也可以从原快捷方式启动。"),Ui.T("不会自动重试或结束已有任务。"));
            Actions(Ui.T("返回"),Idle);
        }finally{End();}
    }
    protected override void OnClosing(CancelEventArgs e)
    {
        if(!quitting){e.Cancel=true;Hide();}
        base.OnClosing(e);
    }
    public void Quit()
    {
        if(quitting)return;
        if(Busy){exitRequested=true;Cancel();return;}
        quitting=true;
        updates?.Dispose();
        clock.Stop();
        board?.Close();
        analysis?.Close();
        viewer?.ShutdownMonitor();
        restoreWait.Unregister(null);restoreSignal.Dispose();
        Tray.Visible=false;Tray.ContextMenuStrip?.Dispose();Tray.Dispose();icon.Dispose();
        Application.Current.Shutdown();
    }
}
