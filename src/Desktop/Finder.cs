// SPDX-License-Identifier: MPL-2.0
using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Input;
using System.Windows.Media;
using System.Runtime.InteropServices;
using Watch;

namespace CodexLaunch;

internal sealed class SearchKey : IDisposable {
    [DllImport("user32.dll")]static extern bool RegisterHotKey(IntPtr h,int id,uint mods,uint key);
    [DllImport("user32.dll")]static extern bool UnregisterHotKey(IntPtr h,int id);
    readonly HwndSource source;
    readonly Action activate;
    int active;
    internal bool Conflict {get;private set;}
    internal SearchKey(Window host,Action show,int initial){
        source=HwndSource.FromHwnd(new WindowInteropHelper(host).Handle);
        activate=show;source.AddHook(Hook);Set(initial);
        host.Closed+=(_,_)=>Dispose();
    }
    internal bool Set(int next){
        if(active==next){Conflict=false;return true;}
        if(next<0 || next>3)return false;
        if(next!=0 && !RegisterHotKey(source.Handle,0x4710+next,0x4003,next switch{1=>74u,2=>75u,_=>32u})){
            Conflict=true;return false;
        }
        if(active!=0)UnregisterHotKey(source.Handle,0x4710+active);
        active=next;Conflict=false;return true;
    }
    IntPtr Hook(IntPtr h,int m,IntPtr w,IntPtr l,ref bool handled){
        if(m==0x312 && active!=0 && w.ToInt32()==0x4710+active){
            handled=true;source.Dispatcher.InvokeAsync(activate);
        }
        return IntPtr.Zero;
    }
    public void Dispose(){
        if(source.IsDisposed)return;
        Set(0);source.RemoveHook(Hook);
    }
}

public partial class Finder:Window {
    static Finder? live;
    static SearchKey? binding;
    readonly SearchLibrary store;
    LibraryState state=new();
    FileHit[] files=[];
    CancellationTokenSource? scan;
    bool syncing,loading;
    Button tab=null!;
    FileHit? Pick=>List.SelectedItem as FileHit;
    internal static void AttachStandalone(Finder window){live=window;Attach(window);}
    internal static void Attach(Window owner){
        owner.SourceInitialized+=(_,_)=>{
            try{binding=new SearchKey(owner,ShowSearch,SearchLibrary.Current.State.Shortcut);}
            catch{binding=new SearchKey(owner,ShowSearch,0);}
        };
    }
    internal static void ShowSearch(){
        if(live==null){
            live=new Finder(SearchLibrary.Current);
            live.Closed+=(_,_)=>live=null;
            live.Show();
        }else{
            live.WindowState=WindowState.Normal;live.Activate();
            live.tab=live.All;
            live.Query.Focus();live.Query.SelectAll();
            if(!live.loading)live.RefreshIndex();
        }
    }
    internal Finder(SearchLibrary library){
        store=library;
        InitializeComponent();Graphite.Apply(this);
        tab=All;FileInteractions.Attach(List,Hint);
        Loaded+=(_,_)=>{Query.Focus();RefreshIndex();};
        Closed+=(_,_)=>Cancel();
        PreviewKeyDown+=Keys;
    }
    void Cancel(){scan?.Cancel();scan?.Dispose();scan=null;loading=false;}
    void Error()=>Hint.Text=Ui.Pick("本地数据不可用，请检查权限或重试。","Local data unavailable. Check access or retry.");
    void Sync(){
        syncing=true;
        try{
            state=store.State;
            Shortcut.SelectedIndex=state.Shortcut;
            Persist.IsChecked=state.Persist;Remember.IsChecked=state.Remember;
            Blocked.ItemsSource=state.Excluded;Blocked.SelectedIndex=0;
        }finally{syncing=false;}
    }
    async void RefreshIndex(){
        Cancel();
        scan=new();var token=scan.Token;
        try{
            Sync();loading=true;files=store.Last(state.Generation);
            Hint.Text=Refreshing(0);
            Render();
            var progress=new Progress<int>(n=>{if(!token.IsCancellationRequested && loading)Hint.Text=Refreshing(n);});
            var result=await Task.Run(()=>store.Scan(token,progress),token);
            if(token.IsCancellationRequested)return;
            files=store.Last(state.Generation);
            Hint.Text=Ui.Pick($"{result.Sessions} 份记录 · 复用 {store.Reused}",$"{result.Sessions} logs · {store.Reused} reused");
            if(result.Skipped>0)Hint.Text+=Ui.Pick($" · 跳过 {result.Skipped}",$" · {result.Skipped} skipped");
            if(store.CacheError)Hint.Text=Ui.Pick("磁盘索引不可用，已使用内存。","Index unavailable on disk. Using memory.");
            if(binding?.Conflict==true)Hint.Text=Conflict;
        }catch(OperationCanceledException){}
        catch{if(!token.IsCancellationRequested){files=[];Error();}}
        finally{if(!token.IsCancellationRequested){loading=false;Render();}}
    }
    string Refreshing(int n)=>files.Length>0?Ui.Pick($"上次结果 · 刷新中 {n}%",$"Previous results · Refreshing {n}%"):
        Ui.Pick($"更新本地索引 {n}%",$"Updating index {n}%");
    void Reload(object sender,RoutedEventArgs e)=>RefreshIndex();
    void OptionsClick(object sender,RoutedEventArgs e){
        Options.Visibility=Options.IsVisible?Visibility.Collapsed:Visibility.Visible;
        try{Sync();}catch{Error();}
    }
    string Conflict=>Ui.Pick("快捷键不可用，请更换组合。","Shortcut unavailable. Choose another.");
    void KeyChanged(object sender,SelectionChangedEventArgs e){
        if(syncing || !IsLoaded)return;
        int key=Shortcut.SelectedIndex,old=state.Shortcut;
        if(binding==null || !binding.Set(key)){
            Hint.Text=Conflict;syncing=true;Shortcut.SelectedIndex=old;syncing=false;return;
        }
        if(!Edit(s=>s with{Shortcut=key}))binding.Set(old);
        else Hint.Text=Ui.Pick("快捷键设置已保存","Shortcut saved");
    }
    bool Edit(Func<LibraryState,LibraryState> change,bool clear=false){
        if(clear){Cancel();files=[];}
        var ok=store.Change(change,clear);
        try{Sync();Render();}catch{ok=false;}
        if(!ok)Error();
        return ok;
    }
    void Preferences(object sender,RoutedEventArgs e){
        bool remember=Remember.IsChecked==true,persist=Persist.IsChecked==true;
        if(Edit(s=>s with{Remember=remember,Recents=remember?s.Recents:[],Persist=persist},sender==Persist) && sender==Persist)
            RefreshIndex();
    }
    void ClearIndex(object sender,RoutedEventArgs e){
        if(Edit(s=>s,true))Hint.Text=Ui.Pick("已清除索引，刷新后重新读取。","Index cleared. Refresh to rebuild.");
    }
    void ClearRecent(object sender,RoutedEventArgs e){
        if(Edit(s=>s with{Recents=[]}))Hint.Text=Ui.Pick("已清空最近打开","Recent files cleared");
    }
    void Exclude(object sender,RoutedEventArgs e){
        var d=new Microsoft.Win32.OpenFolderDialog{AddToRecent=false,Multiselect=false};
        if(d.ShowDialog(this)!=true || !LocalPath.DirectoryAllowed(d.FolderName))return;
        var path=Path.TrimEndingDirectorySeparator(d.FolderName);
        if(Edit(s=>s with{Excluded=s.Excluded.Append(path).Distinct(StringComparer.OrdinalIgnoreCase).ToArray()},true))RefreshIndex();
    }
    void Include(object sender,RoutedEventArgs e){
        if(Blocked.SelectedItem is string path && Edit(s=>s with{Excluded=s.Excluded.Where(x=>x!=path).ToArray()},true))RefreshIndex();
    }
    void Switch(object sender,RoutedEventArgs e){
        tab=(Button)sender;
        try{Sync();}catch{Error();}
        Render();Query.Focus();
    }
    void Changed(object sender,TextChangedEventArgs e){if(IsLoaded){List.SelectedItem=null;Render();}}
    void Render(){
        foreach(var b in new[]{All,Stars,Recent}){
            b.Background=b==tab?Brushes.WhiteSmoke:Brushes.Transparent;
            b.Foreground=b==tab?Brushes.Black:Brushes.WhiteSmoke;
        }
        Placeholder.Visibility=Query.Text.Length>0?Visibility.Collapsed:Visibility.Visible;
        var path=Pick?.FullPath;
        var terms=FileQuery.Terms(Query.Text);
        var rows=tab==All?files.Where(x=>FileQuery.Matches(x.FullPath,terms)).ToArray():
            (tab==Stars?state.Stars:state.Recents).Where(p=>FileQuery.Matches(p,terms))
                .Select(p=>SearchLibrary.Resolve(p,"",default)).ToArray();
        List.ItemsSource=rows;
        int keep=path==null?-1:Array.FindIndex(rows,r=>r.FullPath==path);
        List.SelectedIndex=rows.Length>0?Math.Max(0,keep):-1;
        if(Pick!=null)List.ScrollIntoView(Pick);
        Count.Text=Ui.Pick($"{rows.Length} 项",$"{rows.Length} items");
        Empty.Text=rows.Length!=0?"":tab==Recent&&!state.Remember?Ui.Pick("可在搜索设置中开启最近记录","Enable recent files in Settings"):
            loading && tab==All?Ui.T("读取中…"):Ui.Pick("暂无匹配项","No matches");
        Actions();
    }
    void Selected(object sender,SelectionChangedEventArgs e){if(IsLoaded)Actions();}
    internal Action<string>? OpenInShell {get;set;}
    void ModeChanged(object sender,RoutedEventArgs e)=>Actions();
    void Actions(){
        Preview.SetResourceReference(ContentControl.ContentProperty,OfficePdf.PreviewKey(Pick,OfficeMode.IsChecked==true));
        Open.IsEnabled=Pick?.Allowed==true;
        Locate.IsEnabled=Pick is {Missing:false};
        Star.IsEnabled=Pick!=null;
        CopyFiles.IsEnabled=List.SelectedItems.Count>0;
        Preview.IsEnabled=Pick is {IsDirectory:false,Missing:false} hit && PreviewData.Accepts(hit.FullPath);
        if(List.SelectedItems.Count>1){
            Open.IsEnabled=Star.IsEnabled=Preview.IsEnabled=Locate.IsEnabled=false;
            Count.Text=Ui.Pick($"已选 {List.SelectedItems.Count} 项",$"{List.SelectedItems.Count} selected");
        }else Count.Text=Ui.Pick($"{List.Items.Count} 项",$"{List.Items.Count} items");
        Star.Content=Ui.T(Pick!=null && state.Stars.Contains(Pick.FullPath,StringComparer.OrdinalIgnoreCase)?"取消收藏":"加入收藏");
    }
    void TraceClick(object sender,RoutedEventArgs e)=>RevisionWindow.ShowFor(this,store,List);
    void CopySelection(object sender,RoutedEventArgs e)=>FileInteractions.Copy(List,Hint);
    void ShowPreview(object sender,RoutedEventArgs e){
        if(Preview.IsEnabled && Pick is {} item)new PreviewWindow(item.FullPath,OfficeMode.IsChecked==true){Owner=this}.ShowDialog();
    }
    void StarClick(object sender,RoutedEventArgs e){
        if(Pick is not {} hit)return;
        if(!store.Star(hit.FullPath)){Error();return;}
        try{Sync();if(tab==Stars)Render();else Actions();}catch{Error();}
    }
    void OpenClick(object sender,RoutedEventArgs e){
        if(!Open.IsEnabled || Pick is not {Allowed:true} hit)return;
        var result=DirectOpen.Open(hit.FullPath,OpenInShell);
        Hint.Text=result.Error??result.SuccessMessage;
    }
    void LocateClick(object sender,RoutedEventArgs e){
        try{if(Pick is {} h)DirectOpen.Locate(h.FullPath);}catch{Hint.Text=Ui.T("文件已移动或无法定位。");}
    }
    void DoubleClick(object sender,MouseButtonEventArgs e){
        if(e.OriginalSource is DependencyObject d && ItemsControl.ContainerFromElement(List,d) is DataGridRow row && row.Item is FileHit item && item==Pick)OpenClick(sender,e);
    }
    void Keys(object sender,KeyEventArgs e){
        if(Shortcut.IsDropDownOpen || Blocked.IsDropDownOpen)return;
        if(e.Key==Key.Escape){Close();e.Handled=true;return;}
        if(!Query.IsKeyboardFocusWithin && !List.IsKeyboardFocusWithin)return;
        if(e.Key==Key.Space && List.IsKeyboardFocusWithin)ShowPreview(sender,e);
        else if(e.Key==Key.Enter)OpenClick(sender,e);
        else if(e.Key==Key.D && Star.IsEnabled && Keyboard.Modifiers==ModifierKeys.Control)StarClick(sender,e);
        else if(Keyboard.Modifiers==ModifierKeys.None && (e.Key==Key.Up || e.Key==Key.Down)){
            if(List.Items.Count>0){
                List.SelectedIndex=Math.Clamp(List.SelectedIndex+(e.Key==Key.Down?1:-1),0,List.Items.Count-1);
                List.ScrollIntoView(Pick);
            }
        }else return;
        e.Handled=true;
    }
}
