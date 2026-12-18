// SPDX-License-Identifier: MPL-2.0
using System.Runtime.InteropServices;
using System.Text;

namespace Watch;

// No network certificate downloads. The signed MSIX family and registered install
// location bind this identity to the current Windows user's actual installation.
internal static class OfficialPackage
{
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
    static extern int GetPackagePathByFullName(string full,ref uint length,StringBuilder? buffer);
    public static bool Registered(string directory){
        var full=Path.GetFileName(directory);
        uint size=0;
        if(GetPackagePathByFullName(full,ref size,null)!=122 || size is 0 or >32768)return false;
        var buffer=new StringBuilder((int)size);
        return GetPackagePathByFullName(full,ref size,buffer)==0 &&
            directory.Equals(buffer.ToString(),StringComparison.OrdinalIgnoreCase);
    }

    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
    struct FileInfo {
        public uint Size;
        public IntPtr Path,Handle,Subject;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct TrustData {
        public uint Size;
        public IntPtr Policy,Sip;
        public uint UI,Revocation,Choice;
        public IntPtr File;
        public uint StateAction;
        public IntPtr State,Url;
        public uint Flags,Context;
        public IntPtr Settings;
    }
    [DllImport("wintrust.dll",ExactSpelling=true)]
    static extern int WinVerifyTrust(IntPtr window,ref Guid action,ref TrustData data);
    public static bool Signed(string path){
        var guid=new Guid("00AAC56B-CD44-11d0-8CC2-00C04FC295EE");
        IntPtr file=Marshal.AllocHGlobal(Marshal.SizeOf<FileInfo>());
        IntPtr name=Marshal.StringToHGlobalUni(path);
        try {
            var info=new FileInfo{Size=(uint)Marshal.SizeOf<FileInfo>(),Path=name};
            Marshal.StructureToPtr(info,file,false);
            var trust=new TrustData{Size=(uint)Marshal.SizeOf<TrustData>(),UI=2,Choice=1,File=file,Flags=0x1000};
            return WinVerifyTrust(new IntPtr(-1),ref guid,ref trust)==0;
        } finally {Marshal.FreeHGlobal(file);Marshal.FreeHGlobal(name);}
    }
}
