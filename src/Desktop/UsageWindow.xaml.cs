// SPDX-License-Identifier: MPL-2.0
using System;
using System.Linq;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using CodexLaunch;
using Watch;

namespace WatchDesktop;

public partial class UsageWindow : Window
{
    readonly Profile profile;
    internal Profile SourceProfile=>profile;
    internal bool LocalOnly=>local!=null;
    Engine? active;
    CancellationTokenSource? local;
    internal Task? ReaderTask {get;private set;}
    History? pendingHistory;
    Limits? queried;
    readonly CancellationTokenSource lifetime=new();
    CancellationTokenSource? scanning;
    DateTimeOffset nextRefresh;
    Activity snapshot=Activity.Empty;
    Lane? current;
    DateTime day;
    bool ready;
    string note="",scanNote="";
    public UsageWindow(Profile input)
    {
        profile=input;
        InitializeComponent();
        Graphite.Apply(this);
        InitInsights();
        ready=true;
        var ticker=new System.Windows.Threading.DispatcherTimer{Interval=TimeSpan.FromSeconds(1)};
        Interval.IsEnabled=CanQuery;
        NextQuery.Text=Ui.Pick("定时联网已关闭","Scheduled checks off");
        ticker.Tick+=(_,_)=>{Cards(DateTimeOffset.Now);TickSchedule(DateTimeOffset.Now);};
        ticker.Start();
        Closed+=(_,_)=>{ticker.Stop();notices.Dispose();lifetime.Cancel();StopLocal();active=null;};
        Relabel();
        UpdateData(Activity.Empty,null);
    }
    void SetMode(bool standalone)
    {
        SetResourceReference(TitleProperty,standalone?"用量分析":"用量与调用时间轴");
        HistoryTab.SetResourceReference(HeaderedContentControl.HeaderProperty,standalone?"用量明细":"调用时间轴");
        ProjectOption.SetResourceReference(ContentControl.ContentProperty,standalone?"最近项目":"当前项目");
        ThreadOption.SetResourceReference(ContentControl.ContentProperty,standalone?"最近线程":"当前线程");
        Diff.Visibility=standalone?Visibility.Collapsed:Visibility.Visible;
        if(standalone)Diff.IsChecked=false;
        foreach(var column in new[]{ModelColumn,StateColumn,HeaderColumn,CreatedColumn,CompletedColumn,EffortColumn})
            column.Visibility=standalone?Visibility.Collapsed:Visibility.Visible;
        int pos=4;
        foreach(var column in new[]{InColumn,CacheColumn,OutColumn,ReasonColumn}){
            column.Visibility=standalone?Visibility.Visible:Visibility.Collapsed;
            column.DisplayIndex=standalone?pos++:Timeline.Columns.Count-1;
        }
    }
    void StopLocal()
    {
        if(local==null)return;
        local.Cancel();active?.Wake();local=null;
    }
    void CarryTo(Engine target)
    {
        var rows=snapshot.Items.Where(x=>x.Original.Kind==Signal.Usage && x.Cost!=null)
            .Select(x=>x.Report==null?x:x with{Report=null}).ToArray();
        if(rows.Length!=0)target.Backfill(rows);
        if(snapshot.Quota!=null)target.UpdateLimits(snapshot.Quota);
        if(queried!=null)target.UpdateLimits(queried);
        if(pendingHistory!=null)target.Backfill(pendingHistory.Rows);
    }
    internal void UseShared(Engine engine,Activity data,Lane? lane)
    {
        if(!ReferenceEquals(active,engine)){
            StopLocal();
            CarryTo(engine);
            active=engine;
            SetMode(false);
        }
        UpdateData(data,lane);
    }
    internal void UseLocal()
    {
        if(local!=null)return;
        var source=local=new CancellationTokenSource();
        var token=source.Token;
        var reader=Engine.ForUsage(profile,token:token);
        CarryTo(reader);
        active=reader;
        SetMode(true);
        // Drop all model diagnostics immediately on disconnect. Keep only local usage.
        var rows=snapshot.Items.Where(x=>x.Original.Kind==Signal.Usage)
            .Select(x=>x with{Report=null}).ToArray();
        UpdateLocal(snapshot with{Items=rows});
        ReaderTask=Task.Run(async ()=>{
            using(source)
            using(reader){
                while(!token.IsCancellationRequested){
                    try{
                        var data=reader.ScanUsage();
                        await Dispatcher.InvokeAsync(()=>{if(!token.IsCancellationRequested)UpdateLocal(data);});
                    }catch(Exception){
                        if(!token.IsCancellationRequested)await Dispatcher.InvokeAsync(()=>{
                            if(!token.IsCancellationRequested)Status.Text=Ui.T("暂不可读 · 正在重试");
                        });
                    }
                    if(!token.IsCancellationRequested)reader.Wait(1000);
                }
            }
        });
    }
    void UpdateLocal(Activity data)
    {
        var latest=data.Items.FirstOrDefault()?.Original;
        Lane? lane=latest==null?null:new Lane(latest.Lane,latest.Owner,latest.Turn,latest,latest.At,
            latest.Effort,latest.Replay,false,0,0);
        UpdateData(data,lane);
    }
    internal void Relabel()
    {
        LanguagePack.Columns(Totals,Timeline,ResetRows,Daily,ChangesTable);
        lastSamples=null;Changes();
        Policy.Text=Ui.Pick("仅本窗口开启期间有效。周额度提前 24 / 6 / 1 小时提醒，5 小时额度提前 1 小时。临近重置模式仅最后 1 小时每 10 分钟查一次，最后 10 分钟每 2 分钟查询。",
            "While open only. Weekly alerts at 24/6/1h, 5h alerts at 1h. Near reset checks every 10 min in the final hour and every 2 min in the last 10 min.");
        translated=false;
        Refresh.ToolTip=CanQuery?Ui.Pick("手动联网查询原版 Codex 当前账户额度，不发起推理。","Query the current Codex account online. No inference."):
            Ui.Pick("仅支持默认 Windows 数据源。","Default Windows source only.");
        Scan.Content=scanning==null?Ui.Pick($"补扫近 {HistoryDays} 天",$"Scan {HistoryDays} days"):Ui.T("取消检查");
        note=scanNote="";
        Draw();
        Cards(DateTimeOffset.Now);
    }
    bool CanQuery=>!profile.Manual && !profile.Wsl && profile.TextLog==null;
    internal void UpdateData(Activity data,Lane? selected)
    {
        var now=DateTimeOffset.Now;
        bool redraw=!ReferenceEquals(snapshot.Items,data.Items) || day!=now.LocalDateTime.Date ||
            snapshot.Skipped!=data.Skipped || snapshot.Duplicates!=data.Duplicates || snapshot.Truncated!=data.Truncated ||
            (Scope.SelectedIndex is 1 or 2 && current?.Id!=selected?.Id);
        snapshot=data;current=selected;day=now.LocalDateTime.Date;
        Refresh.IsEnabled=CanQuery && !querying && active!=null && now>=nextRefresh;
        Scan.IsEnabled=active!=null;
        if(redraw)Draw();
        Changes();
        Cards(now);
    }
    ResetPoint[] savedWindows=[];
    bool translated;
    ResetPoint[] ended=[];
    void Cards(DateTimeOffset now)
    {
        void Limit(LimitWindow? w,TextBlock val,TextBlock detail,ProgressBar bar){
            val.Text=LimitWindow.Remaining(w,now);
            detail.Text=w?.Reset is {} r?Ui.Pick("重置 ","Reset ")+r.ToLocalTime().ToString("MM-dd HH:mm"):"—";
            if(w?.Reset is {} due && due>now){
                var gap=due-now;
                detail.Text+="\n"+Ui.Pick("剩余 ","In ")+(gap.TotalDays>=1?$"{gap.Days}d ":"")+gap.ToString(@"hh\:mm\:ss");
            }
            detail.ToolTip=detail.Text;
            bar.Value=w==null||w.Expired(now)?0:Math.Clamp(100-w.Used,0,100);
        }
        var prior=ResetPoint.Latest(savedWindows.Concat(snapshot.Resets).Concat(pendingHistory?.Resets??[]).Concat(ended))
            .Where(x=>x.Reset<=now).ToArray();
        if(!translated || !ended.SequenceEqual(prior)){
            translated=true;ended=prior;
            ResetRows.ItemsSource=ended;
            ResetNote.Text=(ended.Length==0?Ui.Pick("暂无已到期样本，可补扫近 7 天。 ","No elapsed windows. Try the 7-day scan. "):"")+
                Ui.Pick("按周期合并相差 10 分钟内的计划时间，显示最后采样余量。不能确认实际重置或瞬时余额，可能包含不同账户。",
                "Last sample before scheduled resets, grouped within 10 min per period. Exact resets unknown. May include other accounts.");
        }
        var q=snapshot.Quota;
        Limit(q?.Five,FiveVal,FiveDetail,FiveBar);
        Limit(q?.Week,WeekVal,WeekDetail,WeekBar);
        Stamp.Text=q==null?Ui.Pick("无额度快照","No limit snapshot"):
            (q.Live?Ui.Pick("账户查询","Account query"):Ui.Pick("本地额度快照","Local limit snapshot"))+"  ·  "+q.At.ToLocalTime().ToString("MM-dd HH:mm:ss");
    }
    void FilterChanged(object sender,RoutedEventArgs e){if(ready)Draw();}
    sealed class Bucket(UsageItem? first=null)
    {
        public UsageItem? First=>first;
        public int N;
        public long Input,Output,Total;
        public long? Cached=0,Reasoning=0;
        public void Include(Tokens value){
            N++;Input+=value.Input;Output+=value.Output;Total+=value.Total;
            Cached+=value.Cached;Reasoning+=value.Reasoning;
        }
    }
    void Draw()
    {
        if(scanning==null)Scan.Content=Ui.Pick($"补扫近 {HistoryDays} 天",$"Scan {HistoryDays} days");
        var trendItems=new List<UsageItem>();
        var query=Query.Text.Trim();
        Hint.Visibility=query==""?Visibility.Visible:Visibility.Collapsed;
        bool Changes(UsageItem x)=>x.Evidence.Kind is Signal.Different or Signal.Route ||
            x.Evidence.Wire?.Status.StartsWith("标识不同")==true || x.Evidence.Wire?.Status.StartsWith("标识冲突")==true;
        int group=Group.SelectedIndex;
        bool changedOnly=Diff.IsChecked==true;
        string Key(UsageItem x)=>group switch{1=>x.Model,2=>x.LaneKey,_=>x.ProjectKey};
        string Label(UsageItem x)=>group switch{1=>x.Model,2=>x.Project+" · "+x.Thread,_=>x.Project};
        var groups=new Dictionary<string,Bucket>(StringComparer.Ordinal);
        var sum=new Bucket();
        int matches=0;
        var visible=new List<UsageItem>(Math.Min(1000,snapshot.Items.Length));
        foreach(var item in Activity.Filter(snapshot.Items,Range.SelectedIndex,DateTimeOffset.Now,current,Scope.SelectedIndex)){
            if((changedOnly && !Changes(item)) || !item.Matches(query))continue;
            matches++;
            if(visible.Count<1000)visible.Add(item);
            if(item.Cost is not {} cost)continue;
            trendItems.Add(item);
            sum.Include(cost);
            var key=Key(item);
            if(!groups.TryGetValue(key,out var part))groups.Add(key,part=new Bucket(item));
            part.Include(cost);
        }
        void Set(TextBlock field,long? value){
            field.Text=Tokens.Number(sum.N==0?null:value);
            field.ToolTip=field.Text;
        }
        Set(InVal,sum.Input);Set(OutVal,sum.Output);Set(SumVal,sum.Total);
        InDetail.Text=Ui.T("缓存命中")+"  "+Tokens.Number(sum.N==0?null:sum.Cached);
        OutDetail.Text=Ui.T("推理")+"  "+Tokens.Number(sum.N==0?null:sum.Reasoning);
        SumDetail.Text=Ui.T("记录数")+"  "+Tokens.Number(sum.N);
        var repeats=groups.Values.GroupBy(g=>Label(g.First!)).Where(g=>g.Count()>1).Select(g=>g.Key).ToHashSet();
        Totals.ItemsSource=groups.OrderByDescending(g=>g.Value.Total).Select(pair=>{
            var g=pair.Value;
            string label=Label(g.First!);
            double share=sum.Total>0?100d*g.Total/sum.Total:0;
            return new {Name=label+(repeats.Contains(label)?" · "+Safe.Token(pair.Key)[..5]:""),g.N,
                Input=Tokens.Number(g.Input),Cache=Tokens.Number(g.Cached),Output=Tokens.Number(g.Output),
                Reason=Tokens.Number(g.Reasoning),Amount=Tokens.Number(g.Total),Share=share,Percent=share.ToString("0.#")+"%"};
        }).ToArray();
        Trends(trendItems);
        Timeline.ItemsSource=visible;
        Status.Text=(matches==0?Ui.T("当前范围无匹配记录"):Ui.T(LocalOnly?"用量明细":"调用时间轴")+Ui.Pick($" {Math.Min(matches,1000)} / {matches} 条 · 用量按响应 ID 去重",
            $" {Math.Min(matches,1000)} / {matches} · Tokens counted once per response"))+"    "+note;
        Coverage.Text=Ui.Pick($"默认仅读取近期文件尾部  ·  全局重复 {snapshot.Duplicates}  ·  缺失或跳过 {snapshot.Skipped}",
            $"Recent file tails by default  ·  Duplicates {snapshot.Duplicates}  ·  Missing or skipped {snapshot.Skipped}")+
            (snapshot.Truncated?Ui.Pick("  ·  已达容量限制","  ·  Capacity reached"):"")+"    "+scanNote;
    }
    readonly ResetPlanner planner=new();
    readonly Notices notices=new();
    DateTimeOffset? nextQuery;
    DateTimeOffset? lastAttempt;
    bool querying;
    int approvedMode;
    CancellationTokenSource? automatic;
    void ReminderChanged(object sender,RoutedEventArgs e){
        Notice.Text=Reminder.IsChecked==true?Ui.Pick("提醒已开启，依据最近快照。","Alerts enabled using the latest snapshot."):"";
        TickSchedule(DateTimeOffset.Now);
    }
    void IntervalChanged(object sender,SelectionChangedEventArgs e){
        if(!ready)return;
        approvedMode=0;
        automatic?.Cancel();
        nextQuery=null;lastAttempt=null;
        CustomHours.Visibility=Interval.SelectedIndex==5?Visibility.Visible:Visibility.Collapsed;
        if(Interval.SelectedIndex==5){EditedSchedule(this,null!);return;}
        custom=null;Notice.Text="";
        if(Interval.SelectedIndex>0 && (!CanQuery || MessageBox.Show(this,
            Ui.Pick("允许用量窗口在打开或最小化时通过官方 Codex 联网查询账户额度？不发起推理。切回仅手动或关闭窗口即可停止。",
            "Allow scheduled online account checks via Codex while open or minimized? No inference. Choose manual or close to stop."),
            "Chat File Finder",MessageBoxButton.YesNo,MessageBoxImage.None,MessageBoxResult.No)!=MessageBoxResult.Yes)){
            Interval.SelectedIndex=0;return;
        }
        approvedMode=Interval.SelectedIndex;
        TickSchedule(DateTimeOffset.Now);
    }
    void TickSchedule(DateTimeOffset now){
        if(lifetime.IsCancellationRequested)return;
        if(Reminder.IsChecked==true){
            var messages=planner.Due(snapshot.Quota,now).ToArray();
            if(messages.Length!=0){
                Notice.Text=string.Join(" · ",messages);
                notices.Show(this,string.Join("\n",messages));
            }
        }
        if(DateTime.UtcNow>=nextClean && journal!=null){
            nextClean=DateTime.UtcNow.AddDays(1);
            try{UpdateStore();Changes();}catch{StorageError();}
        }
        int mode=approvedMode;
        if(mode==5 && custom!=null && CanQuery){
            var allowed=now;
            if(nextRefresh>allowed)allowed=nextRefresh;
            if(retryAfter>allowed)allowed=retryAfter;
            nextQuery=custom.Next(allowed,lastAttempt);
            NextQuery.Text=Ui.Pick("下次查询 ","Next check ")+nextQuery.Value.ToLocalTime().ToString("MM-dd HH:mm:ss");
            if(!querying && now>=nextQuery && active!=null)QueryLimits(true);
            return;
        }
        var interval=ResetPlanner.Delay(mode,snapshot.Quota,now);
        if(interval==null || !CanQuery){
            nextQuery=null;
            NextQuery.Text=mode==4?Ui.Pick("等待重置前 1 小时的有效快照","Waiting for a reset within 1h"):Ui.Pick("定时联网已关闭","Scheduled checks off");return;
        }
        lastAttempt??=mode==4?now-interval.Value:now;
        nextQuery=lastAttempt+interval.Value;
        if(nextRefresh>nextQuery)nextQuery=nextRefresh;
        if(retryAfter>nextQuery)nextQuery=retryAfter;
        NextQuery.Text=Ui.Pick("下次查询 ","Next check ")+nextQuery.Value.ToLocalTime().ToString("HH:mm:ss");
        if(!querying && now>=nextQuery && active!=null)QueryLimits(true);
    }
    void RefreshClick(object sender,RoutedEventArgs e)=>QueryLimits(false);
    async void QueryLimits(bool scheduled)
    {
        if(querying || !CanQuery || active==null || DateTimeOffset.Now<nextRefresh)return;
        querying=true;lastAttempt=DateTimeOffset.Now;
        using var request=CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        if(scheduled)automatic=request;
        nextRefresh=DateTimeOffset.Now.AddMinutes(1);Refresh.IsEnabled=false;
        note=Ui.Pick("正在查询账户…","Checking account…");Draw();
        var token=request.Token;
        bool success=false;
        try{
            Limits? response=null;
            var result=await Task.Run(()=>Install.Find() is {} pkg && new StockInstall(pkg.Root).VerifyQuota() &&
                !token.IsCancellationRequested?Probe.Check(pkg,token,q=>response=q,scheduled):Result.Failed,token);
            if(result==Result.Ready && response!=null && !token.IsCancellationRequested){
                success=true;
                SaveSample(response);
                queried=response;
                active?.UpdateLimits(response);
            }
            note=result==Result.Ready && response!=null?Ui.Pick("已读取额度","Limits received"):Ui.Pick("未获取新额度，保留上次快照","No new limits. Previous snapshot retained.");
        }catch{note=Ui.Pick("无法查询额度","Limits unavailable");}
        finally{
            querying=false;if(scheduled)automatic=null;
            if(success){retryAfter=default;failures=0;}
            else if(scheduled && !token.IsCancellationRequested){
                failures=Math.Min(5,failures+1);
                retryAfter=DateTimeOffset.Now.AddMinutes(Math.Min(60,5*(1<<(failures-1))));
                Notice.Text=Ui.Pick("查询失败，已延后重试。","Check failed. Retrying later.");
            }
            if(token.IsCancellationRequested && !lifetime.IsCancellationRequested){
                note=Ui.Pick("定时查询已取消","Scheduled check cancelled");Draw();
            }
        }
        if(!token.IsCancellationRequested)Draw();
    }
    async void ScanClick(object sender,RoutedEventArgs e)
    {
        if(scanning!=null){scanning.Cancel();return;}
        if(active==null)return;
        using var source=CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        scanNote="";scanning=source;Scan.Content=Ui.T("取消检查");
        var progress=new Progress<int>(n=>{if(scanning==source)Scan.Content=Ui.T("取消检查")+" "+n+"%";});
        try{
            int selectedRange=HistoryDays switch{30=>4,90=>5,_=>1};
            var since=Activity.Since(selectedRange,DateTimeOffset.Now);
            var result=await Task.Run(()=>History.Read(profile,since,source.Token,progress),source.Token);
            source.Token.ThrowIfCancellationRequested();
            pendingHistory=result;
            active?.Backfill(result.Rows);
            Range.SelectedIndex=selectedRange;
            Changes();
            scanNote=Ui.Pick($"补扫 {result.Files} 文件 · 不可读 {result.Unreadable} · 跳过 {result.Skipped}",
                $"Scanned {result.Files} files · unreadable {result.Unreadable} · skipped {result.Skipped}")+
                (result.Capped?Ui.Pick(" · 已截断"," · Capped"):"");
        }catch(OperationCanceledException){scanNote=Ui.T("已取消检查");}
        catch{scanNote=Ui.Pick("补扫失败","Scan failed");}
        finally{scanning=null;Scan.Content=Ui.Pick($"补扫近 {HistoryDays} 天",$"Scan {HistoryDays} days");if(!lifetime.IsCancellationRequested)Draw();}
    }
}
