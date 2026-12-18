// SPDX-License-Identifier: MPL-2.0
using System.Windows;
using System.Windows.Controls;
using WatchDesktop;
using Watch;
using CodexLaunch;

// Documentation only. This type is part of Tests.exe, never the shipped application.
// Render unshown controls. No Loaded handlers, file indexing or account calls.
internal static class DocsDemos
{
    internal static void Render(string tmp,Action<bool,string> check,Action<FrameworkElement,string> save)
    {
        void Capture(Window window,int width,int height,string name)
        {
            var root=(FrameworkElement)window.Content;
            root.Measure(new Size(width,height));
            root.Arrange(new Rect(0,0,width,height));
            root.UpdateLayout();
            check(!window.IsLoaded && !window.IsVisible,"documentation capture is offline: "+name);
            save(root,name);
            window.Close();
        }
        var profile=Profile.Open(tmp);
        var when=new DateTimeOffset(new DateTime(2026,10,15,14,32,10,DateTimeKind.Local));
        foreach(bool en in new[]{false,true}){
            LanguagePack.Apply(en,false);
            var suffix=en?"-en":"";
            string badge=Ui.Pick("演示数据","SAMPLE DATA");
            var picker=new ChatPicker(profile,null);
            picker.Projects.ItemsSource=new[]{new{ProjectCaption=@"Atlas  ·  D:\Demo\Atlas"}};
            picker.Projects.SelectedIndex=0;
            picker.Chats.ItemsSource=new[]{new{Caption=Ui.Pick("10-15 14:32  ·  月报与数据复核","10-15 14:32  ·  Monthly report review")}};
            picker.Chats.SelectedIndex=0;
            picker.Subtitle.Text=badge+"    /    "+Ui.Pick("两个同名文件，先核对所在目录。","Same filename, different folders. Check the path before opening.");
            string report=Ui.Pick("月报","Report");
            picker.Search.Text=report;
            var files=new FileHit[]{
                new($@"D:\Demo\Atlas\Final\{report}.pdf","回复链接",when,true),
                new($@"D:\Demo\Atlas\Charts\{report}.png","文件变动",when.AddMinutes(-4),true),
                new($@"D:\Demo\Atlas\Draft\{report}.pdf","回复路径",when.AddMinutes(-12),true),
                new(@"D:\Demo\Atlas\Data\Inputs.csv","文件变动",when.AddMinutes(-18),true)
            };
            picker.Results.ItemsSource=files.Where(f=>FileQuery.Matches(f.FullPath,picker.Search.Text)).ToArray();
            picker.Results.Columns[0].Width=new DataGridLength(489);
            picker.Results.SelectedIndex=0;
            picker.Empty.Visibility=Visibility.Collapsed;
            picker.Count.Text=Ui.Pick("3 个文件  ·  1 组重名","Files: 3  ·  Duplicate names: 1");
            picker.Hint.Text=Ui.T("多条同名记录请先核对目录，双击可打开。");
            check(picker.Results.Items.Count==3 && picker.SelectedPath.Text==files[0].FullPath,"demo filters by filename");
            Capture(picker,990,566,"files"+suffix);

            var book=new UsageBook();
            for(int i=0;i<2;i++){
                var owner=new Identity("fixture",i==0?"demo-001":"demo-002",i==0?"Atlas":"Orion","主任务","桌面");
                var entry=new Evidence(owner,"example",when.AddMinutes(-i),Signal.Usage,"token_usage_record","model-A",Response:"resp_demo"+i);
                book.Add(entry,i==0?new Tokens(1600,400,800,120,2000):new Tokens(800,200,500,40,1000));
                string model=i==0?"model-A":"model-B";
                ModelHeader[] headers=i==0?[]:[new("response.completed","headers","openai-model",model)];
                book.Add(entry with{Kind=Signal.Wire,Server=model,Source=i==0?"WS":"SSE",
                    Wire=new(model,model,headers,i==0?"标识一致":"标识不同")});
            }
            var usage=new UsageWindow(profile);
            usage.Range.SelectedIndex=3;
            usage.UpdateData(book.Snapshot(),null);
            usage.Tabs.SelectedIndex=1;
            usage.Stamp.Text=badge+"    /    "+Ui.Pick("仅示例，不代表真实路由","Example identifiers only");
            check(usage.Timeline.Items.Count==2 && usage.SumVal.Text=="3,000","demo shows two synthetic responses");
            Capture(usage,1070,470,"evidence"+suffix);
        }
        LanguagePack.Apply(false,false);
    }
}
