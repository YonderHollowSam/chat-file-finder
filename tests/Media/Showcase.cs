// SPDX-License-Identifier: MPL-2.0
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CodexLaunch;
using Watch;
using WatchDesktop;

// Documentation-only storyboard. Never call Show(), enumerate chats, open a file,
// launch another app or read a user's preferences in this command.
internal sealed partial class Showcase
{
    const int Width=1104,Height=710,Inset=24,Top=119;
    const int PanelWidth=Width-2*Inset,PanelHeight=Height-Top-Inset;
    readonly string output,suffix;
    readonly bool en;
    readonly ChatPicker picker;
    readonly UsageWindow usage;
    readonly FileHit[] files;
    readonly string report;
    readonly List<(int delay,byte[] hash)> frames=new();
    readonly ImageSource icon=(ImageSource)Application.Current.Resources["AppIcon"];
    readonly Dictionary<int,Brush> shades=new();
    readonly string[] chapters;
    GifSequence? gif;
    int chapter;
    BitmapSource? panel;
    string title="";
    Point pointer;
    Rect highlight;
    string T(string zh,string english)=>en?english:zh;
    string PathFor(string name,string ext=".png")=>Path.Combine(output,name+suffix+ext);

    public static int Run()
    {
        var app=new App();app.InitializeComponent();
        var temp=Directory.CreateTempSubdirectory("helper-art-");
        try{
            string folder=Path.GetFullPath("artifacts/showcase");
            Directory.CreateDirectory(folder);
            foreach(bool english in new[]{false,true}){
                LanguagePack.Apply(english,false);
                var show=new Showcase(folder,Profile.Open(temp.FullName),english);
                try{show.Animate();show.Promote();}
                finally{show.picker.Close();show.usage.Close();}
            }
            return 0;
        }finally{temp.Delete(true);}
    }

    Showcase(string folder,Profile source,bool english)
    {
        output=folder;en=english;suffix=en?"-en":"";
        chapters=[T("对话文件","Chat files"),T("用量分析","Token usage"),T("调用时间轴","Timeline")];
        var time=new DateTimeOffset(new DateTime(2026,10,15,14,32,10,DateTimeKind.Local));
        picker=new ChatPicker(source,null);
        picker.Projects.ItemsSource=new[]{new{ProjectCaption=@"Atlas  ·  D:\Demo\Atlas"}};
        picker.Projects.SelectedIndex=0;
        picker.Chats.ItemsSource=new[]{new{Caption=T("10-15 14:32  ·  月报与数据复核","10-15 14:32  ·  Monthly report review")}};
        picker.Chats.SelectedIndex=0;
        picker.Subtitle.Text=T("选择文件前，先核对所在目录。","Check the folder before choosing a file.");
        picker.Empty.Visibility=Visibility.Collapsed;
        picker.Results.Columns[0].Width=new DataGridLength(545);
        report=T("月报","Report");
        files=[
            new(@"D:\Demo\Atlas\Data\Inputs.csv","文件变动",time,true),
            new($@"D:\Demo\Atlas\Final\{report}.pdf","回复链接",time.AddMinutes(-1),true),
            new($@"D:\Demo\Atlas\Draft\{report}.pdf","回复路径",time.AddMinutes(-8),true)
        ];
        usage=new UsageWindow(source);
        var book=new UsageBook();
        string[] projects=["Atlas","Orion","Vega"];
        for(int i=0;i<3;i++){
            var owner=new Identity("fixture","demo-00"+(i+1),projects[i],"主任务","桌面");
            var e=new Evidence(owner,"demo",time.AddMinutes(-i),Signal.Usage,"token_usage_record","model-A",Response:"resp_demo"+i);
            book.Add(e,i switch{0=>new Tokens(1600,400,800,120,2000),1=>new Tokens(800,200,500,40,1000),_=>new Tokens(800,200,300,60,1000)});
            if(i==2)continue;
            string model=i==0?"model-A":"model-B";
            ModelHeader[] headers=i==0?[]:[new("response.completed","headers","openai-model",model)];
            book.Add(e with{Kind=Signal.Wire,Server=model,Source=i==0?"WS":"SSE",Wire=new(model,model,headers,i==0?"标识一致":"标识不同")});
        }
        int[] widths=[178,82,106,142,108,130,112,158];
        for(int j=0;j<widths.Length;j++)usage.Totals.Columns[j].Width=new DataGridLength(widths[j]);
        usage.StateColumn.Width=new DataGridLength(157);
        usage.HeaderColumn.Width=new DataGridLength(144);
        usage.Range.SelectedIndex=3;
        usage.UpdateData(book.Snapshot(),null);
        usage.Stamp.Text=T("本地记录示例","Sample local records");
        if(usage.SumVal.Text!="4,000" || usage.Timeline.Items.Count!=3)throw new InvalidDataException();
    }

    Brush Gray(int value){
        if(!shades.TryGetValue(value,out var brush)){
            var n=(byte)value;
            brush=new SolidColorBrush(Color.FromRgb(n,n,n));brush.Freeze();shades[value]=brush;
        }
        return brush;
    }
    Pen Stroke(int shade,double width=1)=>new(Gray(shade),width);
    void Text(DrawingContext d,string text,double x,double y,double size,int color=245,bool bold=false,bool mono=false,bool right=false)
    {
        var family=new FontFamily(mono?"Consolas, Microsoft YaHei UI":"Segoe UI, Microsoft YaHei UI");
        var face=new Typeface(family,FontStyles.Normal,bold?FontWeights.SemiBold:FontWeights.Normal,FontStretches.Normal);
        var label=new FormattedText(text,CultureInfo.GetCultureInfo(en?"en-US":"zh-CN"),FlowDirection.LeftToRight,face,size,Gray(color),1.0);
        d.DrawText(label,new Point(right?x-label.Width:x,y));
    }
    static RenderTargetBitmap Draw(int w,int h,Action<DrawingContext> paint)
    {
        var visual=new DrawingVisual();
        TextOptions.SetTextRenderingMode(visual,TextRenderingMode.Grayscale);
        RenderOptions.SetBitmapScalingMode(visual,BitmapScalingMode.HighQuality);
        using(var d=visual.RenderOpen())paint(d);
        var frame=new RenderTargetBitmap(w,h,96,96,PixelFormats.Pbgra32);
        frame.Render(visual);
        return frame;
    }
    static byte[] Pixels(BitmapSource frame)
    {
        int length=frame.PixelWidth*frame.PixelHeight;
        var bgra=new byte[4*length];var pixels=new byte[length];
        frame.CopyPixels(bgra,4*frame.PixelWidth,0);
        for(int i=0;i<length;i++){
            int j=4*i;
            if(bgra[j+3]<250 || Math.Abs(bgra[j+1]-bgra[j])>1 || Math.Abs(bgra[j+2]-bgra[j])>1)
                throw new InvalidDataException($"Unexpected color or transparency at {i%frame.PixelWidth} {i/frame.PixelWidth} BGRA {bgra[j]} {bgra[j+1]} {bgra[j+2]} {bgra[j+3]}");
            pixels[i]=bgra[j];
        }
        return pixels;
    }
    void Save(BitmapSource image,string name)
    {
        var pixels=Pixels(image);
        var gray=BitmapSource.Create(image.PixelWidth,image.PixelHeight,96,96,PixelFormats.Gray8,null,pixels,image.PixelWidth);
        var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(gray));
        using var target=File.Create(PathFor(name));png.Save(target);
    }
    static BitmapSource Surface(Window window)
    {
        if(window.IsLoaded || window.IsVisible)throw new InvalidOperationException("Only unshown demo controls are allowed");
        var root=(FrameworkElement)window.Content;
        var size=new Size(PanelWidth,PanelHeight);
        var m=root.Margin;
        root.Width=size.Width-m.Left-m.Right;
        root.Height=size.Height-m.Top-m.Bottom;
        root.Measure(size);root.Arrange(new Rect(size));root.UpdateLayout();
        return Draw(PanelWidth,PanelHeight,d=>{
            var r=new Rect(size);
            d.DrawRectangle(new SolidColorBrush(Color.FromRgb(16,16,16)),null,r);
            d.DrawRectangle(new VisualBrush(root){AutoLayoutContent=false,ViewboxUnits=BrushMappingMode.Absolute,Viewbox=r},null,r);
        });
    }
    void Search(string term,int index=-1)
    {
        picker.Search.Text=term;
        var hits=FileQuery.Filter(files,term,null,null,0);
        picker.Results.ItemsSource=hits;
        picker.Results.SelectedIndex=index;
        picker.Count.Text=T($"{hits.Count} 个文件  ·  1 组重名",$"Files: {hits.Count}  ·  Duplicate names: 1");
        picker.Hint.Text=Ui.T("多条同名记录请先核对目录，双击可打开。");
        panel=Surface(picker);
    }
    static Rect Bounds(Window window,FrameworkElement field)
    {
        var p=field.TranslatePoint(new Point(0,0),(FrameworkElement)window.Content);
        var m=((FrameworkElement)window.Content).Margin;
        return new Rect(p.X+Inset+m.Left,p.Y+Top+m.Top,field.ActualWidth,field.ActualHeight);
    }
    void RowFocus(Window window,DataGrid grid,int index,int width)
    {
        if(grid.ItemContainerGenerator.ContainerFromIndex(index) is not DataGridRow row)throw new InvalidDataException("Sample row unavailable");
        var rect=Bounds(window,row);
        highlight=new Rect(rect.X+1,rect.Y+1,width,rect.Height-2);
    }

    void Brand(DrawingContext d,double x,double y,double iconSize){
        d.DrawImage(icon,new Rect(x,y,iconSize,iconSize));
        Text(d,T("对话文件助手","Chat File Finder"),x+iconSize+iconSize*.28,y+iconSize*.01,iconSize*.68,248,true);
    }
    static readonly Geometry Arrow=Geometry.Parse("M 0 0 L 2 24 L 8 18 L 13 28 L 18 25 L 13 16 L 22 15 Z");
    void Shot(int ticks,string? still=null,int pulse=0,bool cursor=true)
    {
        var frame=Draw(Width,Height,d=>{
            d.DrawRectangle(Gray(8),null,new Rect(0,0,Width,Height));
            Brand(d,28,20,30);
            for(int j=0;j<3;j++){
                double x=342+j*179;
                Text(d,$"0{j+1}",x,26,15,j==chapter?247:145,true,true);
                Text(d,chapters[j],x+30,22,17,j==chapter?255:158,j==chapter);
                if(chapter==j)d.DrawRoundedRectangle(Gray(239),null,new Rect(x,54,145,2),1,1);
            }
            Text(d,T("演示数据","SAMPLE DATA"),Width-29,25,15,178,true,true,true);
            Text(d,title,27,65,30,246,true);
            var screen=new Rect(Inset,Top,PanelWidth,PanelHeight);
            d.PushClip(new RectangleGeometry(screen,13,13));d.DrawImage(panel,screen);d.Pop();
            d.DrawRoundedRectangle(null,Stroke(72,1.5),screen,13,13);
            if(highlight.Width>0)d.DrawRoundedRectangle(null,Stroke(229,1.8),highlight,6,6);
            if(cursor){
                if(pulse>0)d.DrawEllipse(null,Stroke(211,2),pointer,pulse,pulse);
                d.PushTransform(new TranslateTransform(pointer.X,pointer.Y));
                d.DrawGeometry(Gray(248),new Pen(Gray(0),2){LineJoin=PenLineJoin.Round},Arrow);d.Pop();
            }
        });
        if(still!=null)Save(frame,still);
        var pixels=Pixels(frame);
        gif!.Append(pixels,ticks);
        frames.Add((ticks,SHA256.HashData(pixels)));
    }
    void Move(Point to,int steps=10)
    {
        Point from=pointer;
        for(int i=1;i<=steps;i++){
            double u=(double)i/steps;
            pointer=from+(to-from)*(u*u*(3-2*u));
            Shot(6);
        }
    }
    void Click(){
        Shot(7,pulse:8);Shot(8,pulse:16);Shot(7,pulse:21);
    }
    void Animate()
    {
        string path=PathFor("tour",".gif");
        using(gif=new GifSequence(path,Width,Height)){
            chapter=0;
            title=T("搜索「月报」，选中 Final 里的文件","Search for Report and pick the copy in Final.");
            Search("");
            pointer=new(682,235);
            Shot(115,"start",cursor:false);
            Rect search=Bounds(picker,picker.Search);
            Move(new(search.X+60,search.Y+15));
            Click();highlight=search;highlight.Inflate(9,1);
            for(int n=1;n<=report.Length;n++){
                Search(report[..n]);Shot(en?13:28);
            }
            if(picker.Results.Items.Count!=2)throw new InvalidDataException();
            Shot(63);highlight=default;
            RowFocus(picker,picker.Results,0,543);
            var first=new Point(highlight.X+203,highlight.Y+32);
            highlight=default;
            Move(first);
            Click();Search(report,0);
            if(picker.SelectedPath.Text!=files[1].FullPath)throw new InvalidDataException("Selection");
            RowFocus(picker,picker.Results,0,543);
            Shot(184,"found");

            chapter=1;highlight=default;
            title=T("比较各项目用量，再筛选 Atlas","Compare token totals, then filter to Atlas.");
            usage.Tabs.SelectedIndex=0;
            panel=Surface(usage);pointer=new(928,423);
            Shot(148,"totals",cursor:false);
            var q=Bounds(usage,usage.Query);
            Move(new(q.X+125,q.Y+16));
            Click();highlight=q;
            for(int i=1;i<=5;i++){
                usage.Query.Text="Atlas"[..i];panel=Surface(usage);Shot(13);
            }
            if(usage.SumVal.Text!="2,000" || usage.Totals.Items.Count!=1)throw new InvalidDataException("Totals");
            var total=Bounds(usage,usage.SumVal);
            highlight=new Rect(total.Left-9,total.Top-29,total.Width+18,90);
            Shot(143,"atlas");
            highlight=default;usage.Query.Text="";panel=Surface(usage);Shot(45);
            var tab=Bounds(usage,usage.HistoryTab);
            Move(new(tab.Left+tab.Width*.53,tab.Top+12),12);Click();

            chapter=2;
            title=T("筛出标识差异，核对请求与响应","Filter mismatches and compare the two labels.");
            usage.Tabs.SelectedIndex=1;
            panel=Surface(usage);Shot(155,"timeline",cursor:false);
            var diff=Bounds(usage,usage.Diff);
            Move(new(diff.Left+9,diff.Top+16),14);Click();
            usage.Diff.IsChecked=true;
            usage.Diff.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
            panel=Surface(usage);
            if(usage.Timeline.Items.Count!=1 || usage.SumVal.Text!="1,000")throw new InvalidDataException("Mismatch");
            RowFocus(usage,usage.Timeline,0,1020);
            var area=highlight;highlight=default;
            Move(new(area.X+562,area.Y+29));
            title=T("标识不同，不能单凭它确认改道","Different labels alone cannot confirm a reroute.");
            highlight=new Rect(area.X+333,area.Y-1,435,area.Height+2);
            Shot(242,"mismatch",cursor:false);
            Console.WriteLine($"tour{suffix} frames={gif.Count} ticks={gif.Duration}");
        }
        Verify(path);
    }

    void Verify(string path){
        using var input=File.OpenRead(path);
        var decoded=new GifBitmapDecoder(input,BitmapCreateOptions.PreservePixelFormat,BitmapCacheOption.OnDemand);
        if(decoded.Frames.Count!=frames.Count)throw new InvalidDataException("Frame count");
        var screen=new byte[Width*Height];
        for(int i=0;i<decoded.Frames.Count;i++){
            var patch=decoded.Frames[i];var meta=(BitmapMetadata)patch.Metadata;
            int Get(string key)=>Convert.ToInt32(meta.GetQuery(key));
            int x=Get("/imgdesc/Left"),y=Get("/imgdesc/Top");
            if(Get("/grctlext/Delay")!=frames[i].delay || Get("/grctlext/Disposal")!=1)
                throw new InvalidDataException("Frame timing at "+i);
            if(patch.Format!=PixelFormats.Indexed8 || patch.Palette?.Colors.Count!=256)
                throw new InvalidDataException("Palette "+patch.Format);
            patch.CopyPixels(new Int32Rect(0,0,patch.PixelWidth,patch.PixelHeight),screen,Width,y*Width+x);
            if(!SHA256.HashData(screen).SequenceEqual(frames[i].hash))throw new InvalidDataException("Frame mismatch "+i);
        }
        Console.WriteLine($"PASS {suffix} all decoded frames, timings and hashes, bytes={input.Length}");
    }
}
