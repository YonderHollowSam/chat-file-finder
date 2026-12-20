// SPDX-License-Identifier: MPL-2.0
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using Watch;

namespace WatchDesktop;
public partial class UsageWindow {
    SamplingHours? custom;
    DateTimeOffset retryAfter;
    int failures;
    int Days=>Range.SelectedIndex switch{0=>1,4=>30,5=>90,_=>7};
    int HistoryDays=>Range.SelectedIndex switch{4=>30,5=>90,_=>7};
    QuotaJournal? journal;
    Limits[] restored=[];
    Limits[]? lastSamples,lastImported;
    DateTime nextClean;
    int Retain=>Retention.SelectedIndex switch{0=>7,2=>90,_=>30};
    string? keepFile;
    bool configuring;
    void InitInsights(){
        configuring=true;
        try{
            if(!CanQuery || UpdateCatalog.DataRoot is not {} root){KeepQueries.IsEnabled=Retention.IsEnabled=false;return;}
            journal=new(profile,root);
            keepFile=System.IO.Path.Combine(root,"ChatFileFinder","quota-v1",Safe.Token(profile.Id),"days.txt");
            var pref=LocalPreferences.Read(keepFile);
            KeepQueries.IsChecked=pref is "7" or "30" or "90";
            Retention.SelectedIndex=pref switch{"7"=>0,"90"=>2,_=>1};
            UpdateStore();
        }catch{StorageError();}
        finally{configuring=false;}
    }
    void StorageError()=>StoredSize.Text=Ui.Pick("记录不可用，请检查权限。","Storage unavailable.");
    void UpdateStore(){
        if(journal==null)return;
        Retention.IsEnabled=KeepQueries.IsChecked==true;
        if(Retention.IsEnabled)journal.Prune(DateTimeOffset.UtcNow,Retain);
        restored=Retention.IsEnabled?journal.Read():[];
        savedWindows=ResetPoint.Latest(restored.SelectMany(q=>new[]{q.Five,q.Week}.Where(w=>w?.Reset>q.At)
            .Select(w=>new ResetPoint(w!.Minutes,w.Reset!.Value,q.At,w.Used,true))));
        nextClean=DateTime.UtcNow.Date.AddDays(1);
        StoredSize.Text=$"{journal.Size/1024.0:N1} KiB";
        lastSamples=null;
    }
    void KeepDays(object sender,SelectionChangedEventArgs e){
        if(ready && !configuring && KeepQueries.IsChecked==true)SaveSetting();
    }
    void ChangeRetention(object sender,RoutedEventArgs e)=>SaveSetting();
    void SaveSetting(){
        if(keepFile==null || journal==null)return;
        try{
            LocalPreferences.Save(keepFile,KeepQueries.IsChecked==true?Retain.ToString():"off");
            if(KeepQueries.IsChecked!=true)journal.Prune(DateTimeOffset.UtcNow,0);
            UpdateStore();Changes();
        }catch{StorageError();}
    }
    void ClearSamples(object sender,RoutedEventArgs e){
        if(journal==null || MessageBox.Show(this,Ui.Pick("清除助手保存的全部查询样本？不会删除 Codex 日志，已加载快照保留至窗口关闭。","Delete saved query samples? Codex logs are untouched. Loaded samples remain until this window closes."),
            "Chat File Finder",MessageBoxButton.YesNo,MessageBoxImage.None,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
        try{journal.Prune(DateTimeOffset.UtcNow,0);UpdateStore();Changes();}catch{StorageError();}
    }
    void SaveSample(Limits sample){
        if(journal==null || KeepQueries.IsChecked!=true)return;
        try{
            if(LocalPreferences.Read(keepFile) is not ("7" or "30" or "90")){
                KeepQueries.IsChecked=false;UpdateStore();return;
            }
            journal.Append(sample);StoredSize.Text=$"{journal.Size/1024.0:N1} KiB";}catch{StorageError();}
    }
    void ChangeFilter(object sender,RoutedEventArgs e){lastSamples=null;Changes();}
    void Changes(){
        if(ReferenceEquals(lastSamples,snapshot.Samples)&&ReferenceEquals(lastImported,pendingHistory?.Samples))return;
        lastSamples=snapshot.Samples;lastImported=pendingHistory?.Samples;
        var changes=BalanceChange.Detect(restored.Concat(lastImported??[]).Concat(lastSamples));
        changes=changes.Where(x=>(OnlineOnly.IsChecked!=true || x.Before.Live) &&
            (EarlyOnly.IsChecked!=true || x.A.Reset>x.After.At) &&
            (Exhausted.IsChecked!=true || x.A.Used>=100)).Take(500).ToArray();
        ChangesTable.ItemsSource=changes;
        ChangeNote.Text=Ui.Pick($"发现 {changes.Length} 次回升（最多 500 条）。比较同来源、同周期的相邻采样。可能是临时重置、账户切换或数据修正。之前剩余为最后观测值。关闭保存会删除查询样本。",
            $"{changes.Length} increases (up to 500). Adjacent samples by source and period. Resets, account changes and corrections can look alike. Disabling storage deletes saved samples.");
    }
    void EditedSchedule(object sender,TextChangedEventArgs e){
        if(!ready || Interval.SelectedIndex!=5)return;
        approvedMode=0;automatic?.Cancel();custom=null;lastAttempt=null;
        Notice.Text=Ui.Pick("已暂停。按本地时间输入 HH:mm，支持跨午夜；间隔 2–1440 分钟。","Paused. Use local HH:mm. Overnight supported. Interval 2–1440 min.");
    }
    void ApplySchedule(object sender,RoutedEventArgs e){
        if(!CanQuery || Interval.SelectedIndex!=5)return;
        var proposed=SamplingHours.Parse(BeginAt.Text,EndAt.Text,Every.Text);
        if(proposed==null){Notice.Text=Ui.Pick("请检查起止时间和间隔，开始与结束不能相同。","Check start, end and interval. Times must differ.");return;}
        if(MessageBox.Show(this,Ui.Pick($"允许每天 {proposed.From:HH:mm} 至 {proposed.To:HH:mm} 每 {proposed.Minutes} 分钟通过官方 Codex 联网查询额度？仅本窗口打开时生效，不发起推理。",
            $"Allow online checks via Codex daily {proposed.From:HH:mm}–{proposed.To:HH:mm} every {proposed.Minutes} min while open? No inference."),
            "Chat File Finder",MessageBoxButton.YesNo,MessageBoxImage.None,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
        custom=proposed;approvedMode=5;
        Notice.Text=Ui.Pick("自定义时段已启用。修改任意字段即暂停。","Schedule enabled. Editing pauses it.");
        TickSchedule(DateTimeOffset.Now);
    }
    void Trends(List<UsageItem> data){
        bool hourly=Range.SelectedIndex==0;
        var today=DateTime.Today;
        var groups=data.GroupBy(x=>{
            var dt=x.Original.At.LocalDateTime;
            return hourly?dt.Date.AddHours(dt.Hour):dt.Date;
        }).ToDictionary(x=>x.Key,x=>x.ToArray());
        var end=hourly?today.AddHours(DateTime.Now.Hour):today;
        var start=hourly?today:Range.SelectedIndex is 2 or 3?
            (groups.Count==0?today:groups.Keys.Min()):today.AddDays(1-Days);
        var dates=Range.SelectedIndex is 2 or 3?groups.Keys.Order().ToArray():
            Enumerable.Range(0,hourly?end.Hour+1:Days).Select(i=>hourly?today.AddHours(i):start.AddDays(i)).ToArray();
        var totals=groups.ToDictionary(p=>p.Key,p=>p.Value.Sum(v=>v.Cost!.Total));
        long peak=totals.Count==0?0:totals.Values.Max();
        var rows=dates.Select(d=>{
            var items=groups.GetValueOrDefault(d)??[];
            var top=items.GroupBy(i=>i.ProjectKey).OrderByDescending(g=>g.Sum(i=>i.Cost!.Total)).FirstOrDefault()?.First().Project??"—";
            var count=Tokens.Sum(items.Select(x=>x.Cost!));
            var date=d.ToString(hourly?"MM-dd HH:00":"yyyy-MM-dd");
            string amount=Tokens.Number(count?.Total);
            return new {Date=date,N=items.Length==0?"—":items.Length.ToString("N0"),Input=Tokens.Number(count?.Input),Cached=Tokens.Number(count?.Cached),
                Output=Tokens.Number(count?.Output),Reason=Tokens.Number(count?.Reasoning),Total=amount,Project=top,
                Tip=date+" · "+amount,Color=count?.Total==peak?"#F1F1F1":"#999999",
                Height=count==null?0:Math.Max(2,74d*count.Total/Math.Max(peak,1))};
        }).ToArray();
        var visible=rows.TakeLast(90).ToArray();
        Bars.ItemsSource=visible;Daily.ItemsSource=rows.Reverse().ToArray();
        ChartStart.Text=visible.FirstOrDefault()?.Date??"";ChartEnd.Text=visible.LastOrDefault()?.Date??"";
        string max=peak==0?"—":Tokens.Number(peak);
        TrendNote.Text=Ui.Pick($"有记录的{(hourly?"小时":"日期")} {groups.Count} · 峰值 {max} Token · 横线表示无记录，无法判断用量是否为零。图示最近 90 个点。",
            $"{groups.Count} observed {(hourly?"hours":"days")} · Peak {max} tokens · Dashes indicate missing records. Chart shows up to 90 points.");
    }
}
