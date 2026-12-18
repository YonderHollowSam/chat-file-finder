// SPDX-License-Identifier: MPL-2.0
using System;
using System.IO;

namespace WatchDesktop;

// The official desktop child invokes the same file as the protocol relay.
// Dispatch before WPF initialization and before taking the UI mutex.
public static class Entry
{
    [STAThread]
    public static int Main(string[] args)
    {
        if(args is ["--export-source"]){
            try{CodexLaunch.SourceBundle.Save(CodexLaunch.SourceBundle.Filename);return 0;}
            catch{return 1;}
        }
        if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("MODELWATCH_STOCK_ROOT")) &&
            (Environment.GetEnvironmentVariable("MODELWATCH_INTEGRATED")=="1" ||
             string.Equals(Environment.GetEnvironmentVariable("CODEX_CLI_PATH"),Environment.ProcessPath,StringComparison.OrdinalIgnoreCase))) {
            return Relay.Program.Main(args).GetAwaiter().GetResult();
        }
        if(args is ["--apply-signed-update",var id] && int.TryParse(id,out int pid))
            return UpdateInstall.Finish(pid);
        if(args is ["--after-update",var code] && Guid.TryParseExact(code,"N",out _)){
            var updated=new App();
            updated.InitializeComponent();
            return updated.Run();
        }
        if (args.Length>0 && args[0]=="--check")
            return args.Length==2 && CodexLaunch.DirectOpen.Resolve(args[1]).Ready ? 0 : 1;
        if (args.Length>0 && args[0]!="--watch-only")return CodexLaunch.QuickFiles.Run(args);
        if (args.Length>1)return 2;
        var app=new App();
        app.InitializeComponent();
        return app.Run();
    }
}
