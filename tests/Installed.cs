// SPDX-License-Identifier: MPL-2.0
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Automation;

static class Installed
{
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
    delegate bool WindowVisitor(IntPtr hwnd,IntPtr state);
    [DllImport("user32.dll")] static extern bool EnumWindows(WindowVisitor visit,IntPtr state);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd,out int processId);
    internal static AutomationElement? OwnedWindow(int pid,string title){
        AutomationElement? result=null;
        EnumWindows((hwnd,_)=>{
            if(!IsWindowVisible(hwnd) || GetWindowThreadProcessId(hwnd,out var owner)==0 || owner!=pid)return true;
            var item=AutomationElement.FromHandle(hwnd);
            if(item.Current.Name!=title)return true;
            result=item;
            return false;
        },IntPtr.Zero);
        return result;
    }
    static void Wait(Func<bool> check,string stage)
    {
        var sw=Stopwatch.StartNew();
        while(sw.Elapsed.TotalSeconds<20) {
            if(check()){Console.WriteLine("PASS "+stage);return;}
            Thread.Sleep(150);
        }
        throw new TimeoutException(stage);
    }
    public static int Run(string path)
    {
        var temp=Directory.CreateTempSubdirectory("launch-qa-");
        var info=new ProcessStartInfo(Path.GetFullPath(path)){UseShellExecute=false};
        // Retain OS essentials only. Do not inherit provider keys or a running
        // helper's relay settings in the disposable account probe.
        info.Environment.Clear();
        foreach(var name in new[]{"SystemRoot","WINDIR","COMSPEC","PATH","PATHEXT","ProgramFiles","ProgramFiles(x86)","ProgramData","PROCESSOR_ARCHITECTURE"})
            if(Environment.GetEnvironmentVariable(name) is {} value)info.Environment[name]=value;
        info.Environment["TEMP"]=info.Environment["TMP"]=temp.FullName;
        info.Environment["APPDATA"]=Directory.CreateDirectory(Path.Combine(temp.FullName,"AppData","Roaming")).FullName;
        info.WorkingDirectory=temp.FullName;
        info.Environment["CODEX_HOME"]=Path.Combine(temp.FullName,"home");
        info.Environment.Remove("CODEX_SQLITE_HOME");
        Directory.CreateDirectory(info.Environment["CODEX_HOME"]!);
        File.WriteAllText(Path.Combine(info.Environment["CODEX_HOME"]!,"config.toml"),
            "cli_auth_credentials_store = \"file\"\ncheck_for_update_on_startup = false\n[analytics]\nenabled = false\n");
        info.Environment["USERPROFILE"]=info.Environment["HOME"]=temp.FullName;
        info.Environment["LOCALAPPDATA"]=Directory.CreateDirectory(Path.Combine(temp.FullName,"AppData","Local")).FullName;
        // No prewritten preference. A first run must default to monitoring off.
        info.Environment["NO_PROXY"]="localhost,127.0.0.1";
        info.Environment["ALL_PROXY"]=info.Environment["HTTPS_PROXY"]=info.Environment["HTTP_PROXY"]="http://127.0.0.1:1";
        // Start twice before either window is ready. Do not assume process start order.
        using var first=Process.Start(info)!;
        using var second=Process.Start(info)!;
        var app=first;
        AutomationElement? top=null;
        AutomationElement Element(string id)=>top!.FindFirst(TreeScope.Descendants,new PropertyCondition(AutomationElement.AutomationIdProperty,id));
        void Click(string id)=>((InvokePattern)Element(id).GetCurrentPattern(InvokePattern.Pattern)).Invoke();
        try {
            Wait(()=>first.HasExited!=second.HasExited,"concurrent starts leave one launcher");
            app=first.HasExited?second:first;
            Wait(()=>{app.Refresh();return app.MainWindowHandle!=IntPtr.Zero;},"production launcher visible");
            var h=app.MainWindowHandle;
            top=AutomationElement.FromHandle(h);
            Thread.Sleep(1200);
            Wait(()=>Element("MainAction").Current.Name=="检查账户" && Element("Value1").Current.Name=="未检查","manual idle");
            Wait(()=>Element("MonitorToggle")!=null,"monitor switch");
            Wait(()=>Element("OpenStep").Current.Name=="打开 Codex" && !Element("ViewMonitor").Current.IsEnabled &&
                Element("ViewUsage").Current.IsEnabled,"first run names Codex and leaves monitoring off");
            Wait(()=>Element("Locate").Current.Name=="打开所在目录" && Element("Locate").Current.IsEnabled &&
                !Element("Locate").Current.IsOffscreen,"folder action available with no input");
            Wait(()=>Element("Keyword").Current.IsEnabled && !Element("RecentFiles").Current.IsOffscreen &&
                Element("FromChat").Current.BoundingRectangle.Top<Element("ViewUsage").Current.BoundingRectangle.Top,
                "file search and chat shortcuts above usage");
            Click("UpdatesButton");
            AutomationElement? update=null;
            Wait(()=>{
                var owned=AutomationElement.RootElement.FindAll(TreeScope.Children,
                    new PropertyCondition(AutomationElement.ProcessIdProperty,app.Id));
                update=owned.Cast<AutomationElement>().FirstOrDefault(w=>w.Current.Name=="对话文件助手 · 版本与更新");
                return update!=null;
            },"updates window");
            AutomationElement Get(string id)=>update!.FindFirst(TreeScope.Descendants,
                new PropertyCondition(AutomationElement.AutomationIdProperty,id));
            Wait(()=>Get("Refresh").Current.IsEnabled && Get("Compatible").Current.Name.Contains("诊断可用"),"installed package signature and compatibility");
            if(File.Exists(Path.Combine(Path.GetDirectoryName(info.FileName)!,"updates","catalog.json")))
                Wait(()=>Get("CatalogInfo").Current.Name.Contains("已验签清单"),"automatic signed local catalog");
            Wait(()=>((TogglePattern)Get("Online").GetCurrentPattern(TogglePattern.Pattern)).Current.ToggleState==ToggleState.Off &&
                !Get("Apply").Current.IsEnabled && Get("Origin").Current.Name.Contains("本机") &&
                Get("NextCheck").Current.Name.Contains("下次自动检查"),"defaults to local source, scheduled and no spurious update");
            ((InvokePattern)Get("LicenseButton").GetCurrentPattern(InvokePattern.Pattern)).Invoke();
            AutomationElement? license=null;
            Wait(()=> (license=OwnedWindow(app.Id,"许可与源码"))!=null,
                "license and source window in published build");
            AutomationElement LicenseField(string id)=>license!.FindFirst(TreeScope.Descendants,
                new PropertyCondition(AutomationElement.AutomationIdProperty,id));
            Wait(()=>LicenseField("SaveSource").Current.IsEnabled &&
                ((ValuePattern)LicenseField("Terms").GetCurrentPattern(ValuePattern.Pattern)).Current.Value.StartsWith("Mozilla Public License Version 2.0"),
                "license readable and offline source export enabled");
            ((InvokePattern)LicenseField("Dismiss").GetCurrentPattern(InvokePattern.Pattern)).Invoke();
            Wait(()=>update!.Current.IsEnabled,"return from license window");
            ((WindowPattern)update!.GetCurrentPattern(WindowPattern.Pattern)).Close();
            bool disabled=!Element("ViewMonitor").Current.IsEnabled;
            Wait(()=>disabled && Element("ViewUsage").Current.IsEnabled,"independent usage action with monitor initially off");
            Click("ViewUsage");
            AutomationElement? usage=null;
            Wait(()=>{
                var windows=AutomationElement.RootElement.FindAll(TreeScope.Children,new PropertyCondition(AutomationElement.ProcessIdProperty,app.Id));
                usage=windows.Cast<AutomationElement>().FirstOrDefault(w=>w.Current.Name=="用量分析");
                return usage!=null;
            },"production usage panel");
            AutomationElement Field(string id)=>usage!.FindFirst(TreeScope.Descendants,new PropertyCondition(AutomationElement.AutomationIdProperty,id));
            Wait(()=>Field("Refresh").Current.IsEnabled && Field("SumVal").Current.Name=="—" &&
                Field("FiveVal").Current.Name=="未提供" && Field("WeekVal").Current.Name=="未提供","empty home has no synthetic totals or quota");
            ((InvokePattern)Field("Refresh").GetCurrentPattern(InvokePattern.Pattern)).Invoke();
            Wait(()=>Field("Status").Current.Name.Contains("未获取新额度") && !Field("Refresh").Current.IsEnabled,
                "isolated empty account query fails closed and cools down");
            string sessions=Directory.CreateDirectory(Path.Combine(info.Environment["CODEX_HOME"]!,"sessions")).FullName;
            string Log(string type,object payload)=>System.Text.Json.JsonSerializer.Serialize(new{timestamp=DateTimeOffset.Now,type,payload});
            string id="qa-thread";
            File.WriteAllLines(Path.Combine(sessions,"rollout-"+id+".jsonl"),new[]{
                Log("session_meta",new{id,cwd="Z:/sample"}),
                Log("token_usage_record",new{turn_id="turn-example",response_id="resp_example",usage=new{input_tokens=10,output_tokens=5}}),
                Log("event_msg",new{type="token_count",rate_limits=new{limit_id="codex",primary=new{window_minutes=10080,used_percent=25}}})
            });
            Wait(()=>Field("SumVal").Current.Name=="15" && Field("WeekVal").Current.Name=="75%" &&
                Field("FiveVal").Current.Name=="未提供","production refresh for synthetic usage and 7d-only limits");
            ((InvokePattern)Field("Scan").GetCurrentPattern(InvokePattern.Pattern)).Invoke();
            Wait(()=>Field("Coverage").Current.Name.Contains("补扫 1 文件") && Field("SumVal").Current.Name=="15","production backfill avoids duplicates");
            Wait(()=>Element("ViewMonitor").Current.IsEnabled==!disabled &&
                Field("HistoryTab").Current.Name=="用量明细" && Field("Scan").Current.IsEnabled,
                "usage stays independent without changing monitor preference");
            ((WindowPattern)usage!.GetCurrentPattern(WindowPattern.Pattern)).Close();
            Click("MainAction");
            Wait(()=>Element("Heading").Current.Name=="请在客户端内登录","temporary empty account, stock account/read");
            Wait(()=>Element("MainAction").Current.Name=="打开 Codex" && !app.HasExited,"waits for manual open");
            Click("TrayButton");
            Wait(()=>!IsWindowVisible(h)&&!app.HasExited,"tray");
            using var other=Process.Start(info)!;
            Wait(()=>other.HasExited && IsWindowVisible(h),"single-instance restore");
            Click("ExitButton");
            Wait(()=>app.HasExited&&app.ExitCode==0,"manual exit");
            return 0;
        } catch(Exception e){
            Console.WriteLine("FAIL "+e.GetType().Name+" "+(e is TimeoutException?e.Message:""));
            if(top!=null && !app.HasExited)try{Click("ExitButton");}catch{}
            return 1;
        }finally{
            if(first.WaitForExit(4000) && second.WaitForExit(4000))try{temp.Delete(true);}catch(IOException){}
        }
    }
}
