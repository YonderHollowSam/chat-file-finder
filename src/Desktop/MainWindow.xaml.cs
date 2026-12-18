// SPDX-License-Identifier: MPL-2.0
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Forms=System.Windows.Forms;
using Watch;

namespace WatchDesktop;

public partial class MainWindow : Window
{
    private readonly CodexLaunch.Launcher launcher;
    private CancellationTokenSource? stop;
    private Engine? current;
    private Details? details;
    internal Profile SourceProfile=>profile;
    internal Engine? ActiveEngine=>current;
    internal Lane? SelectedLane=>selected;
    internal MiniWindow? mini;
    Lane? selected;
    void UsageClick(object sender,RoutedEventArgs e)=>ShowUsage();
    internal void ShowUsage()=>launcher.ShowUsage();
    internal void MiniClick(object sender,RoutedEventArgs e)
    {
        if(mini==null){
            mini=new MiniWindow(this);
            mini.Closed+=(_,_)=>mini=null;
        }
        details?.Hide();Hide();
        mini.Display(Data?.Usage??Activity.Empty,selected);
        mini.Show();mini.Activate();
    }
    private string? pinned;
    private string[] choices=[];
    private Lane[]? renderedRows;
    private bool renderEnglish;
    private bool renderConnected;
    private bool renderFault;
    private bool filling,exiting;
    private DateTimeOffset? attempted;
    private Profile profile;
    public View? Data { get; private set; }
    public MainWindow(CodexLaunch.Launcher host,Profile input)
    {
        launcher=host;
        InitializeComponent();
        CodexLaunch.Graphite.Apply(this);
        CodexLaunch.FileCard.AllowSingleDrop(this,CodexLaunch.QuickFiles.Open);
        profile=input;
        StateChanged+=(_,_)=>{ if(WindowState==WindowState.Minimized) HideWindow(); };
        Change(input);
    }
    public bool HasConnection => Data?.Connected==true;
    public bool DefaultSource=>!profile.Manual && !profile.Wsl && profile.TextLog==null;
    public void Launched()=>attempted=DateTimeOffset.Now;
    internal void Change(Profile input)
    {
        launcher.MonitorSourceChanged(input);
        stop?.Cancel();
        current?.Wake();current=null;
        stop=new CancellationTokenSource();
        var token=stop.Token;
        profile=input;
        pinned=null;
        attempted=null;
        Pin.IsChecked=false;
        Data=null;
        filling=true; Threads.ItemsSource=null; choices=[]; filling=false;
        LiveBadge.Text=Ui.T("正在读取");
        Render(null);
        details?.ResetProfile(input);
        _=Task.Run(async ()=>{
            try {
                using var engine=new Engine(input,true,token);
                if(token.IsCancellationRequested)return;
                await Dispatcher.InvokeAsync(()=>{if(!token.IsCancellationRequested)current=engine;});
                engine.Alert+=item=>Dispatcher.InvokeAsync(()=>{
                    if (!token.IsCancellationRequested && Mute.IsChecked!=true)
                        launcher.Tray.ShowBalloonTip(5000,Ui.T("Codex 已报告改道"),$"{item.Request} → {item.Server}",
                            Forms.ToolTipIcon.Warning);
                });
                var stock=StockPipe.Listen(input,engine.PostSample,token);
                while(!token.IsCancellationRequested) {
                    try {
                        var result=engine.Scan(false);
                        await Dispatcher.InvokeAsync(()=>{if(!token.IsCancellationRequested) Accept(result);});
                    } catch(Exception) {
                        if(!token.IsCancellationRequested) await Dispatcher.InvokeAsync(()=>
                            LiveBadge.Text=Ui.T("暂不可读 · 正在重试"));
                    }
                    if(!token.IsCancellationRequested)engine.Wait(520);
                }
                await stock;
            } catch(Exception) {
                if(!token.IsCancellationRequested) await Dispatcher.InvokeAsync(()=>LiveBadge.Text=Ui.T("目录不可用"));
            }
        });
    }
    internal void LanguageChanged()
    {
        choices=[];renderedRows=null;
        filling=true;
        Threads.ItemsSource=null;
        filling=false;
        if(Data!=null) {
            Accept(Data);
            details?.UpdateData(Data,Threads.SelectedValue as string,true);
        }
    }
    private void Accept(View view)
    {
        Data=view;
        if(!Threads.IsDropDownOpen) {
            filling=true;
            if(!ReferenceEquals(renderedRows,view.Lanes)){
                renderedRows=view.Lanes;
                var next=view.Lanes.Select(l=>l.Id+"|"+l.Caption).ToArray();
                if (!choices.SequenceEqual(next)) {
                    Threads.ItemsSource=view.Lanes;
                    choices=next;
                }
            }
            var row=pinned==null ? view.Lanes.FirstOrDefault() : view.Lanes.FirstOrDefault(l=>l.Id==pinned);
            Threads.SelectedValue=row?.Id;
            Pin.IsEnabled=row!=null || pinned!=null;
            filling=false;
            Render(row);
        }
        if(details?.IsVisible==true) details.UpdateData(view,Threads.SelectedValue as string);
    }
    static readonly Dictionary<string,Brush> brushes=new();
    private static Brush ColorOf(string html){
        if(brushes.TryGetValue(html,out var brush))return brush;
        brush=(Brush)new BrushConverter().ConvertFromString(html)!;
        brush.Freeze();return brushes[html]=brush;
    }
    private void Render(Lane? lane)
    {
        var unchanged=ReferenceEquals(selected,lane);
        selected=lane;
        if(current!=null && Data?.Usage is {} activity)launcher.analysis?.UseShared(current,activity,lane);
        if(mini?.IsVisible==true)mini.Display(Data?.Usage??Activity.Empty,lane);
        var e=lane?.Best;
        Diagnostic.Text=Data?.Diagnostic??Ui.T("诊断未连接");
        Diagnostic.Foreground=Data?.Connected==true?ColorOf("#F2F2F2"):ColorOf("#AAAAAA");
        var stamp=Data?.Scan.ToString("HH:mm:ss")??"";
        if(Data!=null) LiveBadge.Text=lane==null ? Ui.T("等待读取")+"  "+stamp : $"{lane.Status}  ·  {stamp}";
        bool hasFault=Data?.Sources.Any(s=>s.Contains("没有权限") || s.Contains("读取失败") || s.Contains("数据库忙") || s.Contains("Access denied") || s.Contains("Read failed") || s.Contains("Database busy"))==true;
        if(Data!=null && unchanged && Ui.English==renderEnglish && renderConnected==Data.Connected &&
            hasFault==renderFault && attempted==null)return;
        renderEnglish=Ui.English;renderConnected=Data?.Connected==true;renderFault=hasFault;
        WireInfo.Visibility=e?.Wire==null?Visibility.Collapsed:Visibility.Visible;
        WireInfo.Text=e?.Wire is { } w ? Ui.English?$"Created {WireFields.Show(w.Created)}  |  Completed {WireFields.Show(w.Completed)}":$"创建 {WireFields.Show(w.Created)}  |  完成 {WireFields.Show(w.Completed)}" : "";
        WireInfo.ToolTip=WireInfo.Text;
        HeaderInfo.Text=Ui.T("事件模型头")+"  ·  "+(e?.Wire?.HeaderText??Ui.T("未观测到"));
        HeaderInfo.ToolTip=e?.Wire is {Headers.Length:>0} info ?
            string.Join("\n",info.Headers.Select(h=>$"{h.Event} · {h.Path}.{h.Name} = {h.Value}")) :
            Ui.T("当前响应没有已关联的模型头。全部记录请查看 并行与详情 → 模型头。");
        ReportTitle.Text=e?.Wire is {Headers.Length:>0}?Ui.T("响应标识（含事件头）"):
            e?.Wire!=null?Ui.T("响应正文模型"):Ui.T("服务端报告");

        Requested.Text=e?.Request is {Length:>0} q ? q : Ui.T("未知");
        Reported.Text=e?.Wire?.Status.StartsWith("标识冲突")==true ? Ui.T("标识冲突，见下方") :
            e?.Server is {Length:>0} r ? r : Ui.T("未知");
        Requested.ToolTip=Requested.Text;Reported.ToolTip=Reported.Text;
        RequestSource.Text=e?.Kind switch {
            Signal.Wire=>Ui.T("响应 ID 已关联"),
            Signal.Context=>Ui.T("轮次设置"), Signal.Usage when e.HasModel=>Ui.T("采样用量字段"),
            Signal.Match=>e.Paired?Ui.T("同一响应 ID 核对"):Ui.T("由一致日志推得"),Signal.Different=>Ui.T("同一条模型报告"),
            Signal.Route=>Ui.T("改道通知"),_=>""
        };
        bool warning=e?.Kind is Signal.Route or Signal.Different ||
            (e?.Wire?.Status is {} st && (st.StartsWith("标识不同") || st.StartsWith("标识冲突")));
        Banner.Background=ColorOf(warning?"#ECECEC":"#292929");
        Banner.BorderThickness=new Thickness(0,1,0,0);
        Banner.BorderBrush=ColorOf(warning?"#FFFFFF":"#373737");
        Route.Foreground=ColorOf(warning?"#111111":"#F1F1F1");
        Conclusion.Foreground=ColorOf(warning?"#242424":"#CBCBCB");
        Route.Text=e?.Confirmed==true ? Ui.T("改道通知 · 已收到") :
            warning?Ui.T("!  模型标识有差异"):Ui.T("改道通知 · 未接入");
        Conclusion.Text=e?.Verdict??Ui.T("尚未观测到模型信息");
        Conclusion.ToolTip=Conclusion.Text;
        Source.Text=lane==null? Ui.T("数据源")+"  "+profile.Prefix+"  ·  "+Ui.T("未选择线程") :
            $"{profile.Prefix}  ·  {lane.Owner.ClientLabel} / {e!.SourceLabel}  ·  {e.Epoch}  ·  {lane.Owner.RoleLabel}  ·  {Ui.T("线程")} {Short(lane.Owner.Thread)}";
        Last.Text=lane==null ? Ui.T("最近事件  未知") :
            Ui.English?$"Last {lane.Last.ToLocalTime():MM-dd HH:mm:ss}   ·   Turn {e!.Scope}   ·   Reports {lane.Reports}":$"最近事件  {lane.Last.ToLocalTime():MM-dd HH:mm:ss}    ·    轮次 {e!.Scope}    ·    {lane.Reports} 条报告";
        Limit.Text=e?.Source=="CLI JSONL" ?
            Ui.T("CLI 独立进程。轮次为本地序号，不与桌面会话配对。") :
            Ui.T("桌面端未接入改道通知流。缺少服务端报告时，路由未知。");
        if(Data?.Connected==true) {
            attempted=null;
            Limit.Text=Ui.T("仅解析诊断输出。正文标识不等于实际权重，未读取桌面通知通道。");
        } else if (attempted.HasValue)
            Limit.Text=(DateTimeOffset.Now-attempted.Value).TotalSeconds>35 ?
                Ui.T("未检测到启动器连接。当前仅被动监测，不会重复启动。") : Ui.T("已请求启动原版桌面应用，等待诊断通道连接。");
        if (hasFault)
            Limit.Text=Ui.T("部分来源读取受限，请查看详情。桌面改道通知未接入。");
        if(lane?.Changes>0 && e?.Confirmed==true)
            Limit.Text=Ui.T("本轮曾收到明确通知。优先展示改道记录，详情可查后续事件。");
    }
    private static string Short(string s)=>s=="" ? Ui.T("未归属") : Identity.Short(s);
    internal string? CurrentThread=>Data?.Lanes.FirstOrDefault(l=>l.Id==Threads.SelectedValue as string)?.Owner.Thread;
    private void FileClicked(object sender,RoutedEventArgs e)=>CodexLaunch.QuickFiles.ShowPanel(this);
    private void LaunchClicked(object sender,RoutedEventArgs args)=>launcher.Restore();
    internal void FocusLane(string id)
    {
        if(Data==null || !Data.Lanes.Any(x=>x.Id==id))return;
        pinned=id; Pin.IsChecked=true;Accept(Data);
    }
    private void Selected(object sender,SelectionChangedEventArgs args)
    {
        if(filling || Threads.SelectedItem is not Lane lane) return;
        pinned=lane.Id;
        Pin.IsChecked=true;
        Render(Data?.Lanes.FirstOrDefault(x=>x.Id==pinned)??lane);
        if(Data!=null)details?.UpdateData(Data,pinned,true);
    }
    private void PinChanged(object sender,RoutedEventArgs args)
    {
        pinned=Pin.IsChecked==true ? Threads.SelectedValue as string : null;
        if(Data!=null) Accept(Data);
    }
    private void TopChanged(object sender,RoutedEventArgs e) {Topmost=OnTop.IsChecked==true;}
    private void HideClick(object sender,RoutedEventArgs e)=>HideWindow();
    private void ExitClick(object sender,RoutedEventArgs e)=>launcher.Quit();
    private void DetailsClick(object sender,RoutedEventArgs e)=>OpenInfo();
    public void OpenInfo()
    {
        if(details==null) {
            details=new Details(this,profile){Owner=this};
            details.Closed+=(_,_)=>details=null;
        }
        if(Data!=null)details.UpdateData(Data,Threads.SelectedValue as string,true);
        details.Show();
        details.Activate();
    }
    public void HideWindow(){mini?.Hide();details?.Hide();Hide();}
    public void RestoreWindow(){mini?.Hide();Show();WindowState=WindowState.Normal;Activate();}
    internal void ShutdownMonitor()
    {
        exiting=true;
        stop?.Cancel();current?.Wake();
        mini?.Close();details?.Close();
        Close();
    }
    protected override void OnClosing(CancelEventArgs e)
    {
        if(!exiting) {e.Cancel=true;HideWindow();}
        base.OnClosing(e);
    }
}
