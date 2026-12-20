// SPDX-License-Identifier: MPL-2.0
using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Watch;

namespace CodexLaunch;

public sealed class ImageTile:Image {
    static readonly SemaphoreSlim decoder=new(1);
    CancellationTokenSource? pending;
    public ImageTile(){
        Stretch=Stretch.Uniform;
        Loaded+=(_,_)=>Load();
        DataContextChanged+=(_,_)=>Load();
        Unloaded+=(_,_)=>Reset();
    }
    void Reset(){
        pending?.Cancel();pending?.Dispose();pending=null;
        Source=null;Width=0;
    }
    async void Load(){
        Reset();
        if(!IsLoaded || DataContext is not FileHit {Missing:false,IsDirectory:false} file ||
            !PreviewData.RasterAllowed(file.FullPath))return;
        pending=new();var cancel=pending.Token;
        try{
            await decoder.WaitAsync(cancel);
            try{
                var picture=await Task.Run(()=>Decode(file.FullPath),cancel);
                if(!cancel.IsCancellationRequested && picture!=null){Source=picture;Width=48;}
            }finally{decoder.Release();}
        }catch(OperationCanceledException){}
    }
    internal static BitmapSource? Decode(string path){
        try{
            if(!PreviewData.RasterAllowed(path) || PreviewData.Read(path)?.Picture is not {} bitmap)return null;
            double ratio=Math.Min(1,96d/Math.Max(bitmap.PixelWidth,bitmap.PixelHeight));
            if(ratio==1)return bitmap;
            var scaled=new TransformedBitmap(bitmap,new ScaleTransform(ratio,ratio));
            var result=new WriteableBitmap(scaled);result.Freeze();return result;
        }catch{return null;}
    }
}

internal static class FileInteractions {
    internal static DataObject? Payload(FileHit[] selection){
        if(selection.Length==0)return null;
        foreach(var item in selection){
            if(item.Missing)return null;
            var actual=DirectOpen.Resolve(item.FullPath);
            if(!StringComparer.OrdinalIgnoreCase.Equals(actual.File,item.FullPath) ||
                actual.IsDirectory!=item.IsDirectory)return null;
        }
        var paths=selection.Select(h=>h.FullPath).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        var data=new DataObject();
        data.SetData(DataFormats.FileDrop,paths);
        data.SetData("Preferred DropEffect",new MemoryStream(BitConverter.GetBytes(1)));
        return data;
    }
    static DataObject? Prepare(DataGrid grid,TextBlock hint){
        var data=Payload(grid.SelectedItems.Cast<FileHit>().ToArray());
        if(data==null)hint.Text=Ui.Pick("选择中有路径不可用，未传送文件。","Unavailable selection. No files transferred.");
        return data;
    }
    internal static void Copy(DataGrid grid,TextBlock hint){
        try{
            var data=Prepare(grid,hint);
            if(data==null)return;
            Clipboard.SetDataObject(data,true);
            int count=((string[])data.GetData(DataFormats.FileDrop)!).Length;
            hint.Text=Ui.Pick($"已复制 {count} 项，可在目标目录粘贴。",$"Copied {count} items. Paste into a folder.");
        }catch{hint.Text=Ui.T("剪贴板暂不可用，请重试。");}
    }
    internal static void Attach(DataGrid grid,TextBlock hint){
        Point? down=null;
        DataGridRow? held=null;
        grid.PreviewKeyDown+=(_,e)=>{
            if(e.Key==Key.C && Keyboard.Modifiers==ModifierKeys.Control){
                e.Handled=true;Copy(grid,hint);
            }
        };
        grid.PreviewMouseLeftButtonDown+=(_,e)=>{
            down=null;held=null;
            if(e.ClickCount!=1 || Keyboard.Modifiers!=ModifierKeys.None ||
               e.OriginalSource is not DependencyObject d ||
               ItemsControl.ContainerFromElement(grid,d) is not DataGridRow row)return;
            down=e.GetPosition(grid);
            if(row.IsSelected && grid.SelectedItems.Count>1){held=row;e.Handled=true;}
        };
        grid.PreviewMouseLeftButtonUp+=(_,_)=>{
            if(held!=null){grid.SelectedItems.Clear();grid.SelectedItem=held.Item;}
            held=null;down=null;
        };
        grid.PreviewMouseMove+=(_,e)=>{
            if(e.LeftButton!=MouseButtonState.Pressed){held=null;down=null;return;}
            if(down is not Point start)return;
            Vector delta=e.GetPosition(grid)-start;
            if(Math.Abs(delta.X)<SystemParameters.MinimumHorizontalDragDistance &&
               Math.Abs(delta.Y)<SystemParameters.MinimumVerticalDragDistance)return;
            down=null;held=null;e.Handled=true;
            if(Mouse.Captured!=null)Mouse.Capture(null);
            try{
                var data=Prepare(grid,hint);
                if(data!=null)DragDrop.DoDragDrop(grid,data,DragDropEffects.Copy);
            }catch{hint.Text=Ui.Pick("拖放未完成。","Drag cancelled.");}
        };
    }
}
