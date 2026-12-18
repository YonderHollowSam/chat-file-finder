// SPDX-License-Identifier: MPL-2.0
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Windows.Automation;
using Watch;

static class StockChecks
{
    public static void Unit(Action<bool,string> ok)
    {
        string run=Guid.NewGuid().ToString("N");
        byte[] Line(string wire,string type,string model,string header,string rid="resp_1") {
            var data=JsonSerializer.Serialize(new{type,response=new{id=rid,model,headers=new Dictionary<string,string>{{"OpenAI-Model",header}}}});
            return JsonSerializer.SerializeToUtf8Bytes(new{level="TRACE",target=wire=="WS"?"log":"codex_api::sse::responses",
                fields=new Dictionary<string,string>{{"log.target",wire=="WS"?"tungstenite::protocol":"codex_api::sse::responses"},
                 {"message",(wire=="WS"?"Received message ":"SSE event: ")+data}}});
        }
        var s=Sample.Decode(Line("WS","response.created","m1","hdr"),run)!;
        var t=Sample.Decode(Line("WS","response.completed","m2","hdr"),run)!;
        ok(s.Body=="m1" && t.Headers!.Single().Value=="hdr" && t.Event=="response.completed","WS target and event header");
        ok(Sample.Decode(Line("SSE","response.created","m",""),run)?.Body=="m","SSE diagnostic");
        ok(Sample.Decode(Line("WS","response.output_text.delta","m",""),run)==null,"nested output cannot create evidence");
        ok(Sample.Decode(Line("SSE","response.completed","sk-private",""),run)?.Body=="","exclude sensitive model field");
        var q=new TraceJoin();
        List<Evidence> results=[];
        q.Add(s);q.Add(t);q.Add(t);q.Flush(results.Add);
        ok(results.Count==0 && q.Pending==1,"no time-based assignment");
        var a=new Evidence(new Identity("a","ta","A","主任务","桌面"),"turn",DateTimeOffset.UtcNow,Signal.Usage,"token_usage_record","requested",Response:"resp_1");
        var b=a with{Owner=a.Owner with{Instance="b",Thread="tb"},Response="resp_2"};
        q.Add(b);q.Flush(results.Add);
        ok(results.Count==0,"unrelated project cannot claim result");
        q.Add(a);q.Flush(results.Add);
        ok(results.Single() is {Owner.Thread:"ta",Wire.Created:"m1", Wire.Completed:"m2",Confirmed:false},"conflicting phases retained without notice");
        q.Add(s with{Response="resp_2",Body="",Headers=[]});q.Add(t with{Response="resp_2",Body="",Headers=[]});q.Flush(results.Add);
        ok(results.Last() is {Owner.Thread:"tb",Server:""},"empty body not backfilled");
        q.Add(s with{Response="resp_warm"});q.Add(t with{Response="resp_warm"});q.Flush(results.Add);
        ok(q.Pending==1 && results.Count==2,"unbound warmup excluded");
        var dup=new TraceJoin();dup.Add(a);dup.Add(b with{Response="resp_1"});dup.Add(s);dup.Add(t);dup.Flush(results.Add);
        ok(results.Count==2,"ambiguous id blocked");
        var lines=new LineBuffer(10);
        int received=0;
        lines.Feed("oversize-123456"u8,_=>received++);
        lines.Feed("7\nok\n"u8,_=>received++);
        ok(received==1 && lines.Dropped==1,"oversize line resync");
        Sample? Frame(object payload,bool ws=true) {
            var json=JsonSerializer.Serialize(payload);
            var line=JsonSerializer.SerializeToUtf8Bytes(new{level="TRACE",
                target=ws?"tungstenite::protocol":"codex_api::sse::responses",
                fields=new{message=(ws?"Received message ":"SSE event: ")+json}});
            return Sample.Decode(line,run);
        }
        var top=new Dictionary<string,object>{{"OpenAI-MoDeL",new[]{"m1"}},{"Authorization","sk-dummy"}};
        var nested=new Dictionary<string,object>{{"X-OpenAI-Model","m2"},{"Set-Cookie","sk-dummy"}};
        var meta=Frame(new{type="codex.response.metadata",response_id="resp_1",headers=top})!;
        ok(meta.Headers is [{Name:"openai-model",Value:"m1",Path:"headers"}] &&
            !JsonSerializer.Serialize(meta).Contains("sk-dummy"),"WS metadata, array value and header allowlist");
        var mid=Frame(new{type="response.in_progress",response=new{id="resp_1",headers=nested}},false)!;
        ok(mid.Headers is [{Name:"x-openai-model",Path:"response.headers",Value:"m2"}],"SSE progress nested alias");
        var different=Frame(new{type="response.metadata",headers=top,response=new{id="resp_1",headers=nested}})!;
        ok(different.Headers!.Length==2,"preserve both header paths");
        ok(Frame(new{type="response.output_text.delta",delta=JsonSerializer.Serialize(new{headers=top})})==null &&
            Frame(new{type="response.output_item.done",item=new{headers=top}})==null,"never scan nested output text or tools");
        var extra=new TraceJoin();
        extra.Add(Frame(new{type="codex.response.metadata",headers=top})!);
        extra.Add(Frame(new{type="response.metadata",response_id="resp_2",response=new{id="resp_1",headers=nested}})!);
        extra.Add(a);extra.Add(b);extra.Flush(results.Add);
        ok(extra.NoId==2 && extra.Linked==0 && extra.Readings().All(x=>x.Assignment=="缺少可靠 ID"),"missing and inconsistent id not attributed");
        var timeline=new Ledger();
        extra.Add(s with{Headers=[]});extra.Add(t with{Body="m1",Headers=[]});extra.Flush(timeline.Add);
        extra.Add(meta);extra.Add(meta);extra.Flush(timeline.Add);
        var snap=timeline.Snapshot([],"test");
        ok(extra.Linked==1 && snap.Lanes.Single().Best.Wire!.HeaderText=="m1" && snap.Reports==1,"late header updates single response without double counting");
        extra.Add(different);extra.Flush(timeline.Add);
        snap=timeline.Snapshot([],"test");
        ok(snap.Lanes.Single().Best.Wire!.Status=="标识冲突" && snap.Routes==0,"late conflicting fields do not imply rerouting");
        ok(Ledger.Export(snap).Contains("x-openai-model") && !Ledger.Export(snap).Contains("sk-dummy"),"export header metadata only");
        var unmatched=Frame(new{type="codex.response.metadata",headers=new{other="private"}})!;
        ok(unmatched.Headers!.Length==0,"count metadata without model");
        var tail=new TraceJoin();
        tail.Add(Frame(new{type="response.future_event",response_id="resp_1",headers=top})!);
        tail.Add(a);tail.Flush(results.Add);
        ok(results.Last().Server=="m1" && results.Last().Wire!.Status.Contains("事件不完整"),"header only with verified usage ID");
    }

    public static int Ui(string[] args)
    {
        using var app=Process.GetProcessById(int.Parse(args[1]));
        if(app.ProcessName!="ChatFileFinder" || Environment.GetEnvironmentVariable("STOCK_QA")!="isolated") return 3;
        string stage="monitor";
        try {
            // The launcher and the monitor have different handles. Check the owner PID
            // before reading a control, especially if a production instance is running.
            AutomationElement? window=null;
            for(int i=0;i<80 && !app.HasExited;i++) {
                window=Installed.OwnedWindow(app.Id,"对话文件助手 · 模型监测");
                if(window!=null)break;
                Thread.Sleep(125);
            }
            if(window==null)return 14;
            AutomationElement Find(string id)=>window.FindFirst(TreeScope.Descendants,new PropertyCondition(AutomationElement.AutomationIdProperty,id))
                ?? throw new InvalidOperationException("Missing "+id);
            if(args[2]=="close") {
                ((InvokePattern)Find("ExitApp").GetCurrentPattern(InvokePattern.Pattern)).Invoke();
                return 0;
            }
            if(args[2]=="ready")return 0;
            for(int i=0;i<50 && !Find("Diagnostic").Current.Name.Contains("已关联 2");i++) Thread.Sleep(200);
            string status=Find("Diagnostic").Current.Name;
            Console.WriteLine(status);
            if(!status.Contains("已关联 2"))return 4;
            for(int j=2;j<args.Length;j+=3) {
                stage="select "+j;
                bool selected=false;
                for(int attempt=0;attempt<12 && !selected;attempt++){
                    try {
                        var combo=Find("Threads");
                        var expand=(ExpandCollapsePattern)combo.GetCurrentPattern(ExpandCollapsePattern.Pattern);
                        if(expand.Current.ExpandCollapseState!=ExpandCollapseState.Expanded)expand.Expand();
                        Thread.Sleep(180);
                        var items=combo.FindAll(TreeScope.Descendants,new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.ListItem));
                        var matches=items.Cast<AutomationElement>().Where(i=>i.Current.Name.Contains(args[j]) && i.Current.Name.Contains(args[j+1])).ToArray();
                        if(matches.Length!=1){
                            Console.WriteLine($"Waiting for one project row, total={items.Count}, matches={matches.Length}");
                            continue;
                        }
                        ((SelectionItemPattern)matches.Single().GetCurrentPattern(SelectionItemPattern.Pattern)).Select();
                        if(expand.Current.ExpandCollapseState==ExpandCollapseState.Expanded)expand.Collapse();
                        selected=true;
                    }catch(Exception e)when(e is ElementNotAvailableException or InvalidOperationException){
                        Console.WriteLine("Retry transient UI selection "+e.GetType().Name);
                        Thread.Sleep(120);
                    }
                }
                if(!selected)return 15;
                Thread.Sleep(250);
                if(Find("Reported").Current.Name!=args[j+2] || Find("Requested").Current.Name!="gpt-5.3-codex" ||
                   !Find("WireInfo").Current.Name.Contains(args[j+2]))return 5;
                if(Environment.GetEnvironmentVariable("CHECK_MODEL_HEADERS")=="yes" &&
                   !Find("HeaderInfo").Current.Name.Contains(args[j+2]))return 9;
                Console.WriteLine("PASS project/thread/request/body "+j);
            }
            stage="timeline open";
            var button=window.FindFirst(TreeScope.Descendants,new AndCondition(new PropertyCondition(AutomationElement.NameProperty,"用量"),
                new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.Button)));
            ((InvokePattern)button.GetCurrentPattern(InvokePattern.Pattern)).Invoke();
            Thread.Sleep(850);
            var usage=AutomationElement.RootElement.FindFirst(TreeScope.Children,new AndCondition(
                new PropertyCondition(AutomationElement.ProcessIdProperty,app.Id),
                new PropertyCondition(AutomationElement.NameProperty,"用量与调用时间轴")));
            if(usage==null)return 16;
            var tab=usage.FindFirst(TreeScope.Descendants,new PropertyCondition(AutomationElement.NameProperty,"调用时间轴"));
            ((SelectionItemPattern)tab.GetCurrentPattern(SelectionItemPattern.Pattern)).Select();
            Thread.Sleep(400);
            var list=usage.FindFirst(TreeScope.Descendants,new PropertyCondition(AutomationElement.AutomationIdProperty,"Timeline"));
            var rows=(GridPattern)list.GetCurrentPattern(GridPattern.Pattern);
            int count=rows.Current.RowCount;
            string Cell(int row,int col){
                stage=$"timeline row {row} col {col}";
                var cell=rows.GetItem(row,col);
                return cell.FindFirst(TreeScope.Descendants,new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.Text))?.Current.Name??cell.Current.Name;
            }
            for(int j=2;j<args.Length;j+=3){
                int hits=0;
                for(int r=0;r<count;r++)
                    if(Cell(r,1)==args[j] && Cell(r,2)==args[j+1] && Cell(r,3)=="gpt-5.3-codex" &&
                        Cell(r,4)==args[j+2] && Cell(r,7)==args[j+2])hits++;
                Console.WriteLine($"Timeline project {j} verified associations={hits} rows={count}");
                if(hits!=1)return 17;
            }
            ((WindowPattern)usage.GetCurrentPattern(WindowPattern.Pattern)).Close();
            stage="header grid";
            if(Environment.GetEnvironmentVariable("CHECK_HEADER_GRID")=="yes") {
                if(!status.Contains("含模型头 3 条"))return 10;
                ((InvokePattern)Find("OpenDetails").GetCurrentPattern(InvokePattern.Pattern)).Invoke();
                Thread.Sleep(700);
                var win=Installed.OwnedWindow(app.Id,"对话文件助手 · 监测详情与数据源");
                if(win==null)return 11;
                AutomationElement Child(string id)=>win.FindFirst(TreeScope.Descendants,
                    new PropertyCondition(AutomationElement.AutomationIdProperty,id));
                ((SelectionItemPattern)Child("HeaderTab").GetCurrentPattern(SelectionItemPattern.Pattern)).Select();
                Thread.Sleep(400);
                var grid=(GridPattern)Child("HeaderRows").GetCurrentPattern(GridPattern.Pattern);
                if(grid.Current.RowCount!=3 || !Child("HeaderStatus").Current.Name.Contains("1 条无可靠响应 ID"))return 13;
                Console.WriteLine("PASS header grid: 3 records including 1 unassigned, 2 projects still correct");
            }
            return 0;
        } catch(Exception e) { Console.WriteLine("UI failure "+stage+" "+e.GetType().Name+" at "+new StackTrace(e,true).GetFrame(0)?.GetFileLineNumber());return 6; }
    }
}
