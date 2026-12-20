// SPDX-License-Identifier: MPL-2.0
using System;
using System.Linq;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Threading;
using System.Threading.Tasks;
using Watch;

namespace CodexLaunch;

public partial class ChatPicker: Window
{

    static ChatPicker? active;
    readonly Profile profile;
    List<Conversation> catalog=[];
    FileHit[] hits=[];
    CancellationTokenSource? current;
    bool filling,searchMode;
    string? preferred;
    Conversation? Chat=>Chats.SelectedItem as Conversation;
    FileHit? Pick=>Results.SelectedItem as FileHit;
    internal static void OpenFor(Window? host,string? thread,string? query=null,bool recent=false,bool history=false)
    {
        if(active!=null){
            active.WindowState=WindowState.Normal;active.Activate();
            if(query!=null)active.SetSearch(thread,query,recent,history);
            else if(!string.IsNullOrEmpty(thread))active.SetSearch(thread,"",false);
            return;
        }
        active=new ChatPicker(Profile.Open(),thread);
        if(query!=null)active.SetSearch(thread,query,recent,history);
        if(host?.IsVisible==true)active.Owner=host;
        active.Closed+=(_,_)=>active=null;
        active.Show();
    }
    internal ChatPicker(Profile source,string? thread,Conversation? exact=null)
    {
        Library=source.Manual?new SearchLibrary(source,null):SearchLibrary.Current;
        InitializeComponent();Graphite.Apply(this);
        profile=source;preferred=thread;Relabel();FileInteractions.Attach(Results,Hint);
        Loaded+=(_,_)=>{
            if(exact!=null){
                filling=true;catalog=[exact];Projects.ItemsSource=catalog;Projects.SelectedItem=exact;
                FillChats(exact);filling=false;RefreshFiles();
            }else if(Full)RefreshFiles();else LoadChats(preferred);
        };
        Closed+=(_,_)=>{current?.Cancel();current?.Dispose();};
        PreviewKeyDown+=(_,e)=>{
            if(e.Key==Key.Escape && !Projects.IsDropDownOpen && !Chats.IsDropDownOpen && !HistoryProjects.IsDropDownOpen && !OrderBy.IsDropDownOpen && !Sources.IsDropDownOpen && !Types.IsDropDownOpen){e.Handled=true;Close();}
            if(e.Key==Key.Space && Results.IsKeyboardFocusWithin && ViewFile.IsEnabled){e.Handled=true;PreviewSelected();}
            if(e.Key==Key.Enter && Search.IsKeyboardFocusWithin && searchMode && origin==null && !scanning){
                e.Handled=true;RefreshFiles(true);
            }
            if(e.Key==Key.Enter && Results.IsKeyboardFocusWithin && Pick!=null){e.Handled=true;OpenSelected();}
        };
    }

    internal void SetSearch(string? thread,string query,bool recent,bool history=false)
    {
        filling=true;
        searchMode=false;
        if(history){History.IsChecked=true;HistoryProjects.SelectedIndex=0;Archives.IsChecked=false;}else if(recent)Recent.IsChecked=true;else ThisChat.IsChecked=true;
        Search.Text=query;
        filling=false;
        if(!IsLoaded)return;
        if(history)RefreshFiles();
        else if(Chat==null || (!string.IsNullOrEmpty(thread) && thread!=Chat.Id))LoadChats(thread);
        else RefreshFiles();
    }
    private sealed record Choice(string Key)
    {
        public string Label=>Ui.T(Key);
    }
    static readonly string[] sourceKeys=["全部来源","文件变动","回复链接","回复路径","同名候选","找回候选","项目搜索"];
    static readonly string[] typeKeys=["全部类型","文档","表格","演示","图片","音视频","压缩包","代码与数据","工程文件","其他","文件夹"];
    bool scanning;
    string? origin;
    ScanResult? last,historySnapshot;
    string? HistoryProject=>(HistoryProjects.SelectedItem as ScopeProject)?.Path;
    void UpdateProjectSearch()
    {
        bool enabled=Full ? !string.IsNullOrEmpty(HistoryProject) : Chat!=null;
        SearchProject.Visibility=Full && !enabled?Visibility.Collapsed:Visibility.Visible;
        SearchProject.IsEnabled=!scanning && enabled;
    }
    bool Full=>History.IsChecked==true;
    private sealed record ScopeProject(string Path){
        public string Label=>Path.Length==0?Ui.T("所有项目"):Path;
    }
    bool Across=>Recent.IsChecked==true;
    bool MissingView=>Lost.IsChecked==true && !searchMode;
    internal void Relabel()
    {
        LanguagePack.Columns(Results);
        string? selected=Pick?.FullPath;
        int s=Math.Max(0,Sources.SelectedIndex),t=Math.Max(0,Types.SelectedIndex);
        bool before=filling;
        filling=true;
        Sources.ItemsSource=sourceKeys.Select(x=>new Choice(x)).ToList();
        Types.ItemsSource=typeKeys.Select(x=>new Choice(x)).ToList();
        Sources.SelectedIndex=s;Types.SelectedIndex=t;
        Chats.Items.Refresh();HistoryProjects.Items.Refresh();
        filling=before;
        Subtitle.Text=Ui.Pick("选择项目，查看对话中的文件。双击打开，重名时请先核对目录。",
            "Choose a project. Double-click to open a file. Check the folder when names match.");
        if(scanning) Empty.Text=Ui.T("读取中…");
        else if(last!=null) {
            Describe(last);ShowFiltered();
            if(selected!=null)Results.SelectedItem=hits.FirstOrDefault(x=>x.FullPath==selected);
        } else { Empty.Text=Ui.Reword(Empty.Text);Hint.Text=Ui.Reword(Hint.Text); }
    }
    void SetBusy(bool value)
    {
        scanning=value;
        StopScan.Visibility=value?Visibility.Visible:Visibility.Collapsed;
        UpdateProjectSearch();
        AllHistory.Visibility=Full?Visibility.Collapsed:Visibility.Visible;
        AllHistory.IsEnabled=!Across && !value && !searchMode;
        Projects.Visibility=ChatControls.Visibility=Full?Visibility.Collapsed:Visibility.Visible;
        HistoryProjects.Visibility=HistoryControls.Visibility=Full?Visibility.Visible:Visibility.Collapsed;
        HistoryProjects.IsEnabled=!value && !searchMode;
        Archives.IsEnabled=!value && !searchMode;
        MentionColumn.Visibility=searchMode?Visibility.Collapsed:Visibility.Visible;
        ModifiedColumn.Visibility=MissingView?Visibility.Collapsed:Visibility.Visible;
        OrderBy.IsEnabled=!searchMode && !MissingView;
        if(searchMode)OrderBy.SelectedIndex=3;
        if(MissingView)OrderBy.SelectedIndex=0;
        Chats.IsEnabled=!Across;
        Sources.IsEnabled=Types.IsEnabled=!value;
        ChatColumn.Visibility=(Across||Full) && !searchMode?Visibility.Visible:Visibility.Collapsed;
    }
    void StopClick(object sender,RoutedEventArgs e)
    {
        current?.Cancel();
        filling=false;
        SetBusy(false);
        Empty.Visibility=Visibility.Visible;
        Empty.Text=Ui.T("已停止扫描");
        HistorySummary.Text="";Count.Text="";
        Hint.Text=Ui.Pick("点刷新可重新读取。","Refresh to scan again.");
    }
    CancellationToken Start(string text)
    {
        current?.Cancel();current?.Dispose();current=new();
        last=null;
        hits=[];Results.ItemsSource=null;SetActions();Count.Text="";Hint.Text="";
        Empty.Visibility=Visibility.Visible;Empty.Text=text;
        SetBusy(true);
        return current.Token;
    }
    void ReloadClick(object sender,RoutedEventArgs e){if(Full)RefreshFiles();else LoadChats(Chat?.Id);}
    async void LoadChats(string? id)
    {
        var token=Start(Ui.T("正在读取会话索引…"));
        filling=true;Projects.ItemsSource=null;Chats.ItemsSource=null;
        try {
            var records=await Task.Run(()=>Conversation.Recent(profile,token),token);
            if(token.IsCancellationRequested)return;
            catalog=records;
            if(records.Count==0){Empty.Text=Ui.T("未找到本地会话");Hint.Text=Ui.T("仅支持已保存在本机的 Windows 会话。");return;}
            var pick=records.FirstOrDefault(x=>x.Id==id)??records[0];
            var projects=records.DistinctBy(x=>x.Project,StringComparer.OrdinalIgnoreCase).ToArray();
            Projects.ItemsSource=projects;
            Projects.SelectedItem=projects.First(x=>Same(x.Project,pick.Project));
            FillChats(pick);
        }catch(OperationCanceledException){return;}
        catch{if(!token.IsCancellationRequested)Empty.Text=Ui.T("无法读取会话索引，请稍后刷新。");return;}
        finally{if(!token.IsCancellationRequested){filling=false;SetBusy(false);}}
        RefreshFiles();
    }
    static bool Same(string a,string b)=>a.Equals(b,StringComparison.OrdinalIgnoreCase);
    void FillChats(Conversation item)
    {
        Chats.ItemsSource=catalog.Where(x=>Same(x.Project,item.Project)).ToArray();
        Chats.SelectedItem=item;
    }
    void ProjectChanged(object sender,SelectionChangedEventArgs e)
    {
        if(filling || Projects.SelectedItem is not Conversation project)return;
        filling=true;FillChats(project);filling=false;RefreshFiles();
    }
    void ChatChanged(object sender,SelectionChangedEventArgs e){if(!filling)RefreshFiles();}
    void ReadAgain(object sender,RoutedEventArgs e)
    {
        if(Full && searchMode && historySnapshot!=null){
            current?.Cancel();
            searchMode=false;ReturnBar.Visibility=Visibility.Collapsed;
            filling=true;
            last=historySnapshot;hits=last.Hits;
            Sources.SelectedIndex=Types.SelectedIndex=0;
            filling=false;
            SetBusy(false);Describe(last);ShowFiltered();
        }else RefreshFiles();
    }
    void ScopeChanged(object sender,RoutedEventArgs e){
        if(!IsLoaded || filling)return;
        if(!Full){historySnapshot=null;Archives.IsChecked=false;HistoryProjects.ItemsSource=null;}
        if(!Full && Chat==null)LoadChats(preferred);
        else RefreshFiles();
    }
    void SearchClick(object sender,RoutedEventArgs e)
    {
        if(Search.Text.Trim()==""){Hint.Text=Ui.T("请输入完整或部分文件名再查找。");Search.Focus();return;}
        RefreshFiles(true);
    }
    void RecoverClick(object sender,RoutedEventArgs e)
    {
        if(Pick is {} old)RefreshFiles(true,old);
    }
    async void RefreshFiles(bool projectSearch=false,FileHit? old=null)
    {
        var chat=Chat;
        bool history=Full && !projectSearch,archives=Archives.IsChecked==true;
        var selectedProject=HistoryProject;
        var project=Full?selectedProject:chat?.Project;
        if(!history && string.IsNullOrEmpty(project))return;
        if(!Full || history)historySnapshot=null;
        if(history)HistorySummary.Text=Ui.Pick("正在读取本机会话…","Reading local chats…");
        bool searchModeBefore=searchMode;
        origin=old?.FullPath;
        searchMode=projectSearch;
        ReturnBar.Visibility=projectSearch?Visibility.Visible:Visibility.Collapsed;
        var token=Start(Ui.T(projectSearch?"正在查找项目文件…":"正在核对对话中的文件…"));
        filling=true;
        Sources.SelectedIndex=Types.SelectedIndex=0;
        if(old!=null || (searchModeBefore && !projectSearch && !Full))Search.Clear();
        filling=false;
        bool all=AllHistory.IsChecked==true,across=Across;
        var snapshot=catalog;
        string query=Search.Text.Trim();
        var progress=new Progress<int>(value=>{
            if(!token.IsCancellationRequested && scanning)Count.Text=$"{value}%";
        });
        try {
            var result=await Task.Run(()=>history?(archives?ConversationFiles.History(profile,true,token,progress):Library.Scan(token,progress)):
                old!=null?ConversationFiles.Recover(chat!.Project,old,token):
                projectSearch?ConversationFiles.Search(project!,null,query,token):
                across?ConversationFiles.RecentFiles(snapshot,chat!.Project,token,progress):
                ConversationFiles.Read(chat!,all,token,false,progress),token);
            if(token.IsCancellationRequested)return;
            if(history){
                historySnapshot=result;
                var choices=result.Projects.Prepend("").Select(x=>new ScopeProject(x)).ToArray();
                HistoryProjects.ItemsSource=choices;
                HistoryProjects.SelectedItem=choices.FirstOrDefault(x=>x.Path==selectedProject)??choices[0];
            }
            last=result;
            hits=MissingView?result.Missing:result.Hits;
            Describe(result);
            ShowFiltered();
        }catch(OperationCanceledException){}
        catch{if(!token.IsCancellationRequested){HistorySummary.Text="";Empty.Text=Ui.T("记录暂不可读，请刷新或在项目内查找。");Count.Text="";}}
        finally{if(!token.IsCancellationRequested)SetBusy(false);}
    }
    void Describe(ScanResult result)
    {
        if(Full)HistorySummary.Text=searchMode?Ui.T("项目搜索"):
            Ui.Pick($"{result.Sessions} 份会话记录 · {result.Projects.Length} 个项目",
                $"{result.Sessions} logs · {result.Projects.Length} projects");
        ContextHint.Text=origin==null?Ui.T("项目搜索"):Ui.T("原路径")+"  "+origin;
        ContextHint.ToolTip=ContextHint.Text;
        Hint.Text=origin!=null?Ui.T("选择同名候选并核对目录。不会改写对话或自动打开文件。"):
            Full && !searchMode?Ui.Pick("仅显示对话引用和文件变动。选定项目后可搜索本地目录。","Chat references and changes. Select a project to search its folder.") :
            searchMode?Ui.Pick("项目内的名称或路径匹配，请核对目录。","Name or path matches in this project. Check the folder."):
            MissingView?Ui.T("文件已不存在。可查找同名候选，不会改写原对话。"):
            Across?Ui.Pick("最近 12 个会话的交付引用、链接和文件变动。每个会话最多读末尾 4 MiB。",
                "Citations, links and changes in the latest 12 chats, up to 4 MiB per chat."):
            Ui.T("多条同名记录请先核对目录，双击可打开。");
        if(!searchMode && !Across && !MissingView && result.Missing.Length>0)
            Hint.Text+=Ui.Pick($"  路径失效 {result.Missing.Length} 条。",$"  Missing paths: {result.Missing.Length}.");
        if(result.Partial&&!Full&&!searchMode&&!Across&&AllHistory.IsChecked!=true)
            Hint.Text+=Ui.Pick("  可勾选完整记录。","  Select Full history to scan more.");
        else if(result.Partial)Hint.Text+=Ui.Pick("  结果可能不完整。","  Partial results.");
        if(result.Skipped>0)Hint.Text+=Ui.Pick($"  跳过 {result.Skipped} 项。",$"  Skipped: {result.Skipped}.");
    }
    void Filter(object sender,TextChangedEventArgs e)
    {
        if(filling || Results==null || current==null || scanning)return;
        if(searchMode && origin==null && Search.Text.Trim()==""){ReadAgain(sender,e);return;}
        if(last!=null){
            ShowFiltered();
            if(searchMode && origin==null)Hint.Text=Ui.Pick("回车重新搜索项目。","Press Enter to search the project again.");
        }
    }
    void FilterChoice(object sender,SelectionChangedEventArgs e)
    {
        if(!filling && !scanning && last!=null){UpdateProjectSearch();ShowFiltered();}
    }
    void ShowFiltered()
    {
        string query=Search.Text.Trim();
        string? src=Sources.SelectedValue as string,type=Types.SelectedValue as string;
        IEnumerable<FileHit> rows=hits;
        if(Full && !searchMode && HistoryProjects.SelectedItem is ScopeProject {Path.Length:>0} scope)
            rows=rows.Where(x=>Same(x.Project,scope.Path));
        var filtered=FileQuery.Filter(rows,query,Sources.SelectedIndex<=0?null:src,
            Types.SelectedIndex<=0?null:type,OrderBy.SelectedIndex);
        var prior=Pick;
        Results.ItemsSource=filtered;
        if(prior!=null && filtered.Contains(prior))Results.SelectedItem=prior;
        int duplicates=filtered.GroupBy(x=>x.Filename,StringComparer.OrdinalIgnoreCase).Count(g=>g.Count()>1);
        Count.Text=(filtered.Any(x=>x.IsDirectory)?Ui.Pick($"{filtered.Count} 项",$"Items: {filtered.Count}"):
            Ui.Pick($"{filtered.Count} 个文件",$"Files: {filtered.Count}"))+
            (duplicates>0?Ui.Pick($"  ·  {duplicates} 组重名",$"  ·  Duplicate names: {duplicates}"):"");
        Empty.Visibility=filtered.Count>0?Visibility.Collapsed:Visibility.Visible;
        Empty.Text=MissingView && hits.Length==0?Ui.Pick("没有可找回的失效路径","No missing file paths"):
            Ui.T("无匹配结果，试试调整筛选条件。");
        SetActions();
    }
    internal Action<string>? OpenInShell {get;set;}
    void ModeChanged(object sender,RoutedEventArgs e)=>SetActions();
    void SetActions()
    {
        if(Locate==null || OpenFile==null)return;
        bool missing=Pick?.Missing==true || MissingView;
        SelectedPath.Text=Pick?.FullPath??"";
        OpenFile.SetResourceReference(ContentControl.ContentProperty,Pick?.IsDirectory==true?"打开文件夹":"打开文件");
        ViewFile.IsEnabled=Pick is {Missing:false,IsDirectory:false} hit && PreviewData.Accepts(hit.FullPath);
        ViewFile.Visibility=missing?Visibility.Collapsed:Visibility.Visible;
        Locate.IsEnabled=Pick is {Missing:false};
        Copy.IsEnabled=Pick!=null;
        Favorite.IsEnabled=Pick!=null && !missing;
        try{Favorite.Content=Ui.T(Pick is {} marked && Library.State.Stars.Contains(marked.FullPath,StringComparer.OrdinalIgnoreCase)?"取消收藏":"加入收藏");}
        catch{Favorite.IsEnabled=false;}
        OpenFile.IsEnabled=Pick is {Allowed:true,Missing:false};
        ViewFile.SetResourceReference(ContentControl.ContentProperty,OfficePdf.PreviewKey(Pick,OfficeMode.IsChecked==true));
        RecoverFile.Visibility=missing?Visibility.Visible:Visibility.Collapsed;
        RecoverFile.IsEnabled=Pick!=null;
        OpenFile.Visibility=missing?Visibility.Collapsed:Visibility.Visible;
        CopyFiles.IsEnabled=Results.SelectedItems.Count>0 && !missing;
        if(Results.SelectedItems.Count>1){
            Copy.IsEnabled=Favorite.IsEnabled=OpenFile.IsEnabled=ViewFile.IsEnabled=Locate.IsEnabled=RecoverFile.IsEnabled=false;
            SelectedPath.Text=Ui.Pick($"已选 {Results.SelectedItems.Count} 项 · Ctrl+C 复制或拖出",$"{Results.SelectedItems.Count} selected · Ctrl+C or drag");
        }
    }
    void TraceClick(object sender,RoutedEventArgs e)=>RevisionWindow.ShowFor(this,Library,Results);
    void CopySelection(object sender,RoutedEventArgs e)=>FileInteractions.Copy(Results,Hint);
    void Selection(object sender,SelectionChangedEventArgs args)=>SetActions();
    void DoubleClick(object sender,MouseButtonEventArgs e)
    {
        if(e.OriginalSource is DependencyObject d && ItemsControl.ContainerFromElement(Results,d) is DataGridRow row &&
           row.Item is FileHit hit && Pick==hit)OpenSelected();
    }
    void PreviewClick(object sender,RoutedEventArgs args)=>PreviewSelected();
    void PreviewSelected(){
        if(ViewFile.IsEnabled && Pick is {Missing:false} hit)new PreviewWindow(hit.FullPath,OfficeMode.IsChecked==true){Owner=this}.ShowDialog();
    }
    void OpenClick(object sender,RoutedEventArgs args)=>OpenSelected();
    void OpenSelected()
    {
        if(Results.SelectedItems.Count!=1 || Pick is not {} hit)return;
        if(hit.Missing){RefreshFiles(true,hit);return;}
        var result=DirectOpen.Open(hit.FullPath,OpenInShell);
        if(!result.Ready && result.File==null) {
            OpenFile.Visibility=Visibility.Collapsed;
            RecoverFile.Visibility=Visibility.Visible;RecoverFile.IsEnabled=true;
        }
        Hint.Text=result.Ready?result.SuccessMessage:result.Error;
    }
    void ShowFolder(object sender,RoutedEventArgs args)
    {
        try{if(Pick is {} hit)DirectOpen.Locate(hit.FullPath);}catch{Hint.Text=Ui.T("文件已移动或无法定位。");}
    }
    readonly SearchLibrary Library;
    void FavoriteClick(object sender,RoutedEventArgs args){
        if(Pick is {} hit && !Library.Star(hit.FullPath))
            Hint.Text=Ui.Pick("无法保存，请检查排除目录和权限。","Check exclusions and write access.");
        SetActions();
    }
    void CopyPath(object sender,RoutedEventArgs args)
    {
        try{if(Pick is {} hit){Clipboard.SetText(hit.FullPath);Hint.Text=Ui.T("已复制完整路径。");}}
        catch{Hint.Text=Ui.T("剪贴板暂不可用，请重试。");}
    }
}
