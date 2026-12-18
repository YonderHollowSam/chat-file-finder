// SPDX-License-Identifier: MPL-2.0
using System.Windows;
using System.Windows.Media;

// Original vector compositions for social cards. No downloaded art or private screen captures.
internal sealed partial class Showcase
{
    void Box(DrawingContext d,double x,double y,double w,double h,double radius,int fill,int border=-1){
        d.DrawRoundedRectangle(fill<0?null:Gray(fill),border<0?null:Stroke(border,1.5),new Rect(x,y,w,h),radius,radius);
    }
    void Line(DrawingContext d,double x,double y,double x2,double y2,int color=64,double thick=1){
        d.DrawLine(Stroke(color,thick),new Point(x,y),new Point(x2,y2));
    }
    void Background(DrawingContext d,int width,int height)
    {
        d.DrawRectangle(Gray(12),null,new Rect(0,0,width,height));
        var glow=new RadialGradientBrush(Color.FromRgb(64,64,64),Color.FromRgb(12,12,12)){
            Center=new Point(.811,.45),GradientOrigin=new Point(.811,.45),RadiusX=.46,RadiusY=.82};
        d.DrawRectangle(glow,null,new Rect(0,0,width,height));
        for(int row=0;row<height;row+=22)
            for(int col=0;col<width;col+=22){
                int shade=(int)(17+62*Math.Clamp((col/(double)width-.31)*2,0,1));
                d.DrawEllipse(Gray(shade),null,new Point(col+11,row+11),1,1);
            }
    }
    void SearchMark(DrawingContext d,double x,double y,int color){
        d.DrawEllipse(null,Stroke(color,2.7),new Point(x,y),10,10);
        Line(d,x+7,y+7,x+16,y+16,color,3);
    }
    void Document(DrawingContext d,double x,double y,int color){
        d.PushTransform(new TranslateTransform(x,y));
        d.DrawGeometry(null,Stroke(color,2.5),Geometry.Parse("M1,1 H23 L34,12 V44 H1 Z M23,1 V13 H34 M8,23 H27 M8,31 H22"));
        d.Pop();
    }
    void Folder(DrawingContext d){
        d.PushTransform(new RotateTransform(-9,884,326));
        d.DrawGeometry(Gray(45),Stroke(120,2),Geometry.Parse("M710 127 Q690 127 690 147 V451 Q690 467 706 467 H1120 Q1140 467 1140 447 V192 Q1140 172 1120 172 H898 L853 127 Z"));
        Line(d,720,150,804,150,210,3);
        d.Pop();
        d.PushTransform(new RotateTransform(5,990,300));
        Box(d,746,149,426,341,18,100,161);
        Box(d,778,174,240,8,4,170);
        Box(d,1119,174,24,8,4,165);
        d.Pop();
        // Front card and the two matches.
        Box(d,657,211,540,332,24,6);
        Box(d,657,201,540,332,24,24,125);
        SearchMark(d,700,244,212);
        Text(d,report,736,224,27,244,true);
        Text(d,T("2 个结果","2 results"),1162,232,19,178,false,false,true);
        Line(d,682,283,1172,283,67);
        string file=report+".pdf";
        for(int i=0;i<2;i++){
            double y=302+i*108;
            bool top=i==0;
            int ink=top?18:226;
            Box(d,678,y,498,98,13,top?240:32);
            Document(d,703,y+26,ink);
            Text(d,file,764,y+12,27,ink,true);
            Text(d,@"D:\Demo\Atlas\"+(top?"Final":"Draft"),764,y+53,20,top?63:171,false,true);
            if(top){
                Line(d,1119,y+49,1144,y+49,19,3);
                Line(d,1133,y+38,1144,y+49,19,3);
                Line(d,1133,y+60,1144,y+49,19,3);
            }
        }
        d.PushTransform(new TranslateTransform(1020,361));
        d.PushTransform(new ScaleTransform(1.6,1.6));
        d.DrawGeometry(Gray(15),Stroke(250,1.8),Arrow);d.Pop();d.Pop();
    }
    void Cover(DrawingContext d)
    {
        Background(d,1280,640);
        Brand(d,69,63,60);
        Text(d,T("只记得文件名，","Where did you"),68,188,en?54:66,250,true);
        Text(d,T("忘了存在哪？","save that file?"),68,275,en?55:66,250,true);
        Text(d,T("从对话里找到本地文件。","Find local files from your chats."),73,389,en?26:31,198);
        Line(d,74,506,567,506,77);
        Text(d,"WINDOWS x64    /    MPL-2.0",74,532,21,182,true,true);
        Folder(d);
        Text(d,T("示意图  ·  演示数据","ILLUSTRATION  /  SAMPLE DATA"),1196,555,16,168,false,true,true);
    }
    void Number(DrawingContext d,int i,string heading,double y)
    {
        Text(d,$"0{i}",73,y+9,26,166,true,true);
        Text(d,heading,144,y,35,248,true);
    }
    void Portrait(DrawingContext d)
    {
        Background(d,1080,1440);
        Brand(d,69,60,60);
        Text(d,"WINDOWS x64  /  MPL-2.0",1006,77,22,212,true,true,true);
        Text(d,T("一个助手，三件日常小事","Find files. Check usage."),69,170,en?64:68,247,true);
        Text(d,T("在 Windows 上找文件、查用量、核对模型标识。","Find files, check token usage and compare model labels."),73,277,en?29:31,195);
        Line(d,72,354,1008,354,81);
        Number(d,1,T("从对话定位文件","Locate a file from a chat"),388);
        Box(d,73,466,934,138,19,239);
        Document(d,110,510,22);
        Text(d,report+".pdf",179,482,38,19,true);
        Text(d,@"D:\Demo\Atlas\Final",181,543,27,67,false,true);
        Text(d,T("打开所在目录","Open folder"),959,515,25,25,true,false,true);
        Number(d,2,T("查看各项目的 Token 用量","Compare tokens by project"),655);
        Box(d,73,735,934,215,19,26,78);
        for(int i=0;i<3;i++){
            double y=757+i*60;
            Text(d,new[]{"Atlas","Orion","Vega"}[i],110,y,27,222,true);
            Box(d,264,y+12,402,13,6,57);
            Box(d,264,y+12,i==0?201:100,13,6,i==0?239:156);
            Text(d,i==0?"2,000":"1,000",830,y,27,238,true,true,true);
            Text(d,i==0?"50%":"25%",960,y,27,179,false,true,true);
        }
        Number(d,3,T("核对请求与响应标识","Compare request and response labels"),1001);
        Box(d,73,1081,934,156,19,26,78);
        Text(d,T("请求模型","Requested"),110,1106,24,176);
        Text(d,T("响应标识","Response label"),414,1106,24,176);
        Text(d,"model-A",110,1155,34,245,true,true);
        Text(d,"→",318,1145,39,186);
        Text(d,"model-B",414,1155,34,245,true,true);
        Box(d,740,1128,218,57,28,48,120);
        Text(d,T("标识不同","Mismatch"),en?788:797,1138,26,238,true);
        Text(d,T("仅凭标识不同，无法确认服务端改道。","A label mismatch alone does not prove a reroute."),75,1260,25,199);
        Line(d,73,1331,1007,1331,90);
        Text(d,T("独立项目   /   简体中文与英文","INDEPENDENT PROJECT   /   EN + 简体中文"),74,1354,21,173,true,true);
        Text(d,T("示意图  ·  演示数据","ILLUSTRATION  /  SAMPLE DATA"),1007,1354,21,173,false,true,true);
    }
    void Promote(){
        Save(Draw(1280,640,Cover),"social");
        Save(Draw(1080,1440,Portrait),"poster");
    }
}
