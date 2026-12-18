// SPDX-License-Identifier: MPL-2.0
using System.Diagnostics;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text.Json;
using Microsoft.Win32.SafeHandles;

namespace Watch;

// Only metadata from this same executable crosses the per-user local pipe.
public static class Bridge
{
    public static bool StockClient(NamedPipeServerStream p) =>
        GetNamedPipeClientProcessId(p.SafePipeHandle,out var pid) && Peer(pid);
    public static bool StockServer(NamedPipeClientStream p) =>
        GetNamedPipeServerProcessId(p.SafePipeHandle,out var pid) && Peer(pid);
    [DllImport("kernel32.dll")] static extern bool GetNamedPipeClientProcessId(SafePipeHandle pipe,out int pid);
    [DllImport("kernel32.dll")] static extern bool GetNamedPipeServerProcessId(SafePipeHandle pipe,out int pid);
    private static bool Peer(int pid)
    {
        try {
            using var process=Process.GetProcessById(pid);
            return string.Equals(process.MainModule?.FileName,Environment.ProcessPath,
                StringComparison.OrdinalIgnoreCase);
        } catch { return false; }
    }
    public static string Name(Profile p)
    {
        using var user=WindowsIdentity.GetCurrent();
        return "ChatFileFinder-"+Safe.Token(p.Id+"|"+user.User?.Value+"|"+AppContext.BaseDirectory);
    }
}
