// SPDX-License-Identifier: MPL-2.0
using System;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using Watch;

namespace WatchDesktop;
public partial class MiniWindow : Window
{
    readonly MainWindow host;
    Activity? last;
    string? lane;
    string amount="—";
    internal MiniWindow(MainWindow parent)
    {
        host=parent;
        InitializeComponent();
        CodexLaunch.Graphite.Apply(this);
    }
    void Drag(object sender,MouseButtonEventArgs e){if(e.LeftButton==MouseButtonState.Pressed)DragMove();}
    void Expand(object sender,RoutedEventArgs e)=>host.RestoreWindow();
    void Usage(object sender,RoutedEventArgs e)=>host.ShowUsage();
    void Tray(object sender,RoutedEventArgs e)=>Hide();
    internal void Display(Activity data,Lane? row)
    {
        var now=DateTimeOffset.Now;
        if(last!=data || lane!=row?.Id){
            lane=row?.Id;last=data;
            amount=Tokens.Number(Tokens.Sum(data.Items.Where(x=>x.LaneKey==lane && x.Cost!=null).Select(x=>x.Cost!))?.Total);
        }
        Project.Text=row==null?Ui.T("等待读取"):row.Owner.Project+"  ·  "+row.ThreadShort;
        Project.ToolTip=row?.Caption;
        Models.Text=row==null?"—":row.RequestLabel+"  →  "+row.ServerLabel;
        Models.ToolTip=Ui.T("请求模型")+" → "+Ui.T("服务端报告")+"  ·  "+Models.Text;
        EvidenceLine.Text=row==null?Ui.T("尚未观测到模型信息"):row.Status+"  ·  "+row.Best.Label+"  ·  "+row.Best.Clock;
        EvidenceLine.ToolTip=row?.Best.Verdict;
        Stats.Text=$"Token  {amount}     5h  {LimitWindow.Remaining(data.Quota?.Five,now)}     7d  {LimitWindow.Remaining(data.Quota?.Week,now)}";
        Stats.ToolTip=Ui.Pick("当前线程已读总量 · 账户剩余额度","Loaded thread tokens · Account limits remaining")+
            "  "+data.Quota?.At.ToLocalTime().ToString("MM-dd HH:mm");
    }
}
