// SPDX-License-Identifier: MPL-2.0
using System;
using System.Threading;
using System.Windows;
using Watch;

namespace WatchDesktop;

public partial class App : Application
{
    private Mutex? mutex;
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        if(MainWindow!=null)return;
        try {
            var profile=Profile.Open();
            string name=@"Local\"+Bridge.Name(profile);
            // Create the shared event before taking the mutex. A simultaneous second
            // start can signal us even while WPF is constructing the launcher.
            using var signal=new EventWaitHandle(false,EventResetMode.AutoReset,name+"-open");
            mutex=new Mutex(true,name,out var created);
            if(!created){
                signal.Set();
                Shutdown();return;
            }
            var launcher=new CodexLaunch.Launcher(profile);
            MainWindow=launcher;
            if(e.Args is ["--after-update",var nonce] && Guid.TryParseExact(nonce,"N",out _))
                launcher.ContentRendered+=(_,_)=>{
                    try{using var ready=EventWaitHandle.OpenExisting(UpdateInstall.EventName(nonce));ready.Set();}
                    catch(WaitHandleCannotBeOpenedException){}
                };
            if(Array.IndexOf(e.Args,"--watch-only")>=0)launcher.ShowMonitor();
            else launcher.Show();
        } catch {
            MessageBox.Show(Ui.T("无法启动，请检查目录配置或是否已有窗口。"),Ui.T("对话文件助手"));
            Shutdown(1);
        }
    }
    protected override void OnExit(ExitEventArgs e) {mutex?.Dispose();base.OnExit(e);}
}
