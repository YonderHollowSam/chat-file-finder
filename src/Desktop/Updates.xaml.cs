// SPDX-License-Identifier: MPL-2.0
using System;
using System.IO;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using Watch;
using WatchDesktop;

namespace CodexLaunch;

internal sealed class UpdateController:IDisposable
{
    internal static readonly TimeSpan Interval=TimeSpan.FromHours(6);
    readonly DispatcherTimer timer=new(){Interval=TimeSpan.FromMinutes(1)};
    readonly Launcher launcher;
    readonly ReleaseSource local;
    readonly ReleaseSource? https;
    readonly string? settings;
    CancellationTokenSource? pending;
    Updates? dialog;
    bool installing,disposed,confirming;
    ReleaseSource Source=>Online?https!:local;
    public bool Auto {get;private set;}=true;
    public bool Online {get;private set;}
    public string Address=>https?.Address??"";
    public string Package {get;private set;}=Ui.T("检查中");
    public string Compatibility {get;private set;}=Ui.T("正在检查本机安装");
    public string Notice {get;private set;}="";
    public Catalog? Current {get;private set;}
    public bool Verified {get;private set;}
    public bool Working=>pending!=null || confirming;
    public bool CanCancel=>pending is {IsCancellationRequested:false};
    public bool Downloading=>installing;
    public long Received {get;private set;}
    public DateTimeOffset? Next {get;private set;}
    public bool CanUpdate=>Verified && Current?.Release is {} r && Current.Expires>DateTimeOffset.UtcNow &&
        Versions.Newer(r.Version,Versions.Current);
    string Consent=>"online-"+Safe.Token(Address);
    static ReleaseSource? Configured(){
        if(ReleaseSource.OnlineRoot=="")return null;
        try{return new ReleaseSource(true);}catch(InvalidDataException){return null;}
    }
    static string? PreferencesPath(){
        try{return Path.Combine(UpdateCatalog.Preferences,"settings.txt");}catch{return null;}
    }
    public UpdateController(Launcher host):this(host,new ReleaseSource(false),Configured(),PreferencesPath()){}
    internal UpdateController(Launcher host,ReleaseSource offline,ReleaseSource? network,string? path)
    {
        launcher=host;local=offline;https=network;settings=path;
        var flags=LocalPreferences.Read(path);
        // Bind consent to this specific origin. A new publisher URL requires new opt-in.
        if(flags!=null){
            Auto=flags.StartsWith("auto:",StringComparison.Ordinal);
            Online=https!=null && (flags=="auto:"+Consent || flags=="manual:"+Consent);
        }
        Schedule();
        timer.Tick+=(_,_)=>Tick(DateTimeOffset.UtcNow);
        timer.Start();
    }
    void Schedule()=>Next=Auto?DateTimeOffset.UtcNow+Interval:null;
    internal void Tick(DateTimeOffset now){
        if(disposed || Working)return;
        if(Next is {} next && now>=next){Check(true);return;}
        if(Current!=null && Current.Expires<=now)Verified=false;
        Update();
    }
    public void Start()=>Check(Auto);
    public void Configure(bool automatic,bool online)
    {
        if(Working || disposed)return;
        bool wasAuto=Auto,wasOnline=Online;
        Auto=automatic;Online=online && https!=null;
        if(Online!=wasOnline){Verified=false;Current=null;}
        Schedule();
        try{
            if(settings==null)throw new IOException();
            LocalPreferences.Save(settings,(Auto?"auto:":"manual:")+(Online?Consent:"local"));
            Notice=Ui.T("设置已保存。可点击「检查更新」立即核验。");
        }catch{Notice=Ui.T("本次设置已生效，无法写入本地偏好。");}
        Update();
        if(Auto && (!wasAuto || Online!=wasOnline))Check(true);
    }
    public void LanguageChanged(){
        if(!Working)Check(false);
        else Update();
    }
    public void Show(){
        if(dialog==null){
            dialog=new Updates(this);
            dialog.Closed+=(_,_)=>dialog=null;
        }
        Update();dialog.Show();dialog.WindowState=WindowState.Normal;dialog.Activate();
    }
    void Update(){
        if(disposed)return;
        launcher.UpdatesButton.Content=CanUpdate?Ui.T("有新版本"):Ui.T("版本与更新");
        launcher.UpdatesButton.ToolTip=Compatibility;
        dialog?.Render();
    }
    public void Cancel(){
        if(!CanCancel)return;
        pending!.Cancel();
        Notice=Ui.Pick("正在取消…","Canceling…");
        Update();
    }
    public void Check(bool refresh)=>_=CheckAsync(refresh);
    internal async Task CheckAsync(bool refresh)
    {
        if(Working || disposed)return;
        using var operation=pending=new CancellationTokenSource();
        var token=operation.Token;
        var source=Source;
        if(refresh)Verified=false;
        try{
            Notice=Ui.T("正在核验…");Update();
            var result=await Task.Run(async ()=>{
                string status=Auto?Ui.Pick("自动检查已启用。","Automatic checks enabled."):Ui.T("已关闭自动检查，按需手动检查。");
                Catalog? verified=null;
                if(refresh){
                    try{
                        verified=await source.Check(token);
                        status=Ui.T("签名已验证，兼容表已生效。");
                    }catch(Exception e)when(!Online && e is FileNotFoundException or DirectoryNotFoundException){
                        status=Ui.T("尚未放入本地更新清单，继续使用可用的兼容记录。");
                    }catch(OperationCanceledException)when(!token.IsCancellationRequested){
                        status=Ui.T("更新检查超时，稍后重试。");
                    }catch(Exception e)when(e is HttpRequestException or IOException){
                        status=Ui.T("无法读取更新源，已保留现有版本。");
                    }catch(Exception)when(!token.IsCancellationRequested){
                        status=Ui.T("更新清单未通过核验，未采用。");
                    }
                }
                token.ThrowIfCancellationRequested();
                var pkg=Install.Find();
                var info=pkg==null?Ui.T("没有找到商店版，可继续使用文件功能。"):
                    new StockInstall(pkg.Root).Inspect() switch{
                        (true,var reason)=>Ui.T("诊断可用 · ")+Ui.T(reason),
                        (false,var reason)=>Ui.T("诊断暂停 · ")+Ui.T(reason)
                    };
                var catalog=verified??source.Store.Cached();
                return (status,version:pkg?.Version??Ui.T("未安装"),info,catalog,fresh:verified!=null);
            },token);
            token.ThrowIfCancellationRequested();
            Package=result.version;Compatibility=result.info;
            Verified=refresh?result.fresh:Verified && Current?.Sequence==result.catalog?.Sequence;
            Current=result.catalog;
            Notice=$"{DateTime.Now:HH:mm}  {result.status}";
        }catch(OperationCanceledException){
            Notice=Ui.Pick("已取消检查。","Check canceled.");
        }catch{
            Verified=false;
            Notice=Ui.T("未完成兼容性检查，仍可普通打开。");Compatibility=Ui.T("未确认");
        }finally{
            pending=null;
            if(refresh)Schedule();
            Update();
        }
    }
    public async void Apply()
    {
        if(!CanUpdate || Working || disposed || dialog==null)return;
        if(launcher.Busy || UpdateInstall.Busy()){
            Notice=Ui.T("请等所有任务结束，正常退出 Codex 后再更新。不会关闭任何任务。");Update();return;
        }
        var file=Current!.Release!;
        var source=Source;
        string location=Online?Address:Ui.Pick("本机 updates 目录","local updates folder");
        confirming=true;
        try{
            string prompt=Ui.Pick($"从 {location} 获取 {file.Version}（{file.Size/1048576d:F1} MiB）？\n将再次核验清单及文件，保留备份并重启助手。请先保存工作。",
                $"Get {file.Version} ({file.Size/1048576d:F1} MiB) from {location}?\nThe helper will recheck the release, keep a backup and restart. Save your work first.");
            if(MessageBox.Show(dialog,prompt,Ui.T("确认更新"),MessageBoxButton.OKCancel,
                MessageBoxImage.None,MessageBoxResult.Cancel)!=MessageBoxResult.OK)return;
        }finally{confirming=false;}
        if(disposed)return;
        if(!CanUpdate || launcher.Busy || UpdateInstall.Busy()){
            Notice=Ui.Pick("版本或任务状态已变化，请在空闲时重新检查。","The offer or task state changed. Check again when idle.");
            Update();return;
        }
        installing=true;Received=0;
        using var operation=pending=new CancellationTokenSource(TimeSpan.FromMinutes(6));
        var token=operation.Token;
        var progress=new Progress<long>(bytes=>{
            if(disposed || operation!=pending || token.IsCancellationRequested)return;
            Received=bytes;
            Notice=bytes==file.Size?Ui.Pick("正在核验文件…","Verifying the package…"):
                Ui.Pick($"正在读取 {bytes/1048576d:F1} / {file.Size/1048576d:F1} MiB",$"Reading {bytes/1048576d:F1} / {file.Size/1048576d:F1} MiB");
            Update();
        });
        launcher.IsEnabled=false;
        try{
            Notice=Ui.Pick("正在复核更新清单…","Rechecking the signed catalog…");Update();
            await Task.Run(()=>source.Stage(file,UpdateInstall.Staged,token,progress),token);
            token.ThrowIfCancellationRequested();
            if(!disposed && !launcher.Busy && UpdateInstall.Start(file)){
                launcher.Quit();return;
            }
            Notice=Ui.T("暂未安装。请确认任务已结束、文件名为 ChatFileFinder.exe，且目录可写。");
        }catch(OfferChangedException){
            Verified=false;
            Notice=Ui.Pick("清单已变化，请重新检查并确认版本。","The offer changed. Check again before installing.");
        }catch(OperationCanceledException){
            Notice=Ui.Pick("更新已取消或超时，当前版本保留。","Canceled or timed out. Current version retained.");
        }catch{
            Verified=false;
            Notice=Ui.T("更新中止。请检查文件来源、签名、版本、空间和目录权限。");
        }finally{
            pending=null;installing=false;
            if(!disposed){launcher.IsEnabled=true;Update();}
        }
    }
    public void Dispose(){
        if(disposed)return;
        disposed=true;timer.Stop();pending?.Cancel();dialog?.Close();
    }
}

public partial class Updates:Window
{
    readonly UpdateController controller;
    internal Updates(UpdateController control){
        controller=control;
        InitializeComponent();Graphite.Apply(this);
        Viewport.MaxHeight=Math.Max(260,SystemParameters.WorkArea.Height-64);
        LocalVersion.Text=Versions.Current;
    }
    internal void Render(){
        Installed.Text=controller.Package;
        Compatible.Text=controller.Compatibility;
        Available.Text=!controller.Verified?Ui.Pick("请检查更新以确认可安装版本","Check the source for available updates"):
            controller.CanUpdate?Ui.T("可更新至")+" "+controller.Current!.Release!.Version:
            controller.Current?.Release==null?Ui.T("没有可比较的助手版本"):Ui.T("当前没有更高版本");
        CatalogInfo.Text=controller.Current is {} c?Ui.Pick($"已验签清单 #{c.Sequence}  ·  有效至 {c.Expires.ToLocalTime():yyyy-MM-dd HH:mm}",$"Signed #{c.Sequence} · Valid until {c.Expires.ToLocalTime():yyyy-MM-dd HH:mm}"):Ui.T("使用内置兼容表");
        Automatic.IsChecked=controller.Auto;Online.IsChecked=controller.Online;
        Online.IsEnabled=controller.Address!="" && !controller.Working;
        Automatic.IsEnabled=!controller.Working;
        Origin.Text=controller.Online?controller.Address:Ui.Pick("本机 updates 目录","Local updates folder");
        Origin.ToolTip=controller.Address==""?Origin.Text:controller.Address;
        NextCheck.Text=controller.Next is {} next?Ui.Pick($"下次自动检查  {next.LocalDateTime:MM-dd HH:mm}",
            $"Next check  {next.LocalDateTime:MM-dd HH:mm}"):Ui.Pick("仅手动检查","Manual checks only");
        Policy.Text=controller.Address==""?
            Ui.Pick("此预览版未配置线上源，只读取本地签名清单。更新助手需要确认。",
                "No online source is configured. Only local signed catalogs are checked. Installation needs confirmation."):
            (controller.Online?"":Ui.Pick("可用地址 ","Available source ")+controller.Address+"\n")+
            Ui.Pick("联网只查公开清单，确认后才下载。服务端可见 IP 和访问时间。",
                "Online checks fetch only the catalog. Downloads require confirmation. The server sees your IP and access time.");
        CancelAction.Visibility=controller.Working?Visibility.Visible:Visibility.Collapsed;
        CancelAction.IsEnabled=controller.CanCancel;
        Refresh.Visibility=controller.Working?Visibility.Collapsed:Visibility.Visible;
        Transfer.Visibility=controller.Downloading?Visibility.Visible:Visibility.Collapsed;
        Transfer.Width=controller.Current?.Release is {} offer?(Width-64)*controller.Received/offer.Size:0;
        Notice.Text=controller.Notice;
        Refresh.IsEnabled=!controller.Working;
        Apply.IsEnabled=controller.CanUpdate && !controller.Working;
    }
    void CancelClick(object sender,RoutedEventArgs e)=>controller.Cancel();
    void Preference(object sender,RoutedEventArgs e)=>controller.Configure(Automatic.IsChecked==true,Online.IsChecked==true);
    void CheckClick(object sender,RoutedEventArgs e)=>controller.Check(true);
    void InstallClick(object sender,RoutedEventArgs e)=>controller.Apply();
    void LicenseClick(object sender,RoutedEventArgs e)=>new LicenseWindow{Owner=this}.ShowDialog();
    void Dismiss(object sender,RoutedEventArgs e)=>Close();
}
