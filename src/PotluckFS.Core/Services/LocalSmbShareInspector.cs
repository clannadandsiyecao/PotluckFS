using System.Runtime.InteropServices;

namespace PotluckFS.Core.Services;

/// <summary>读取本机 Windows SMB 共享表，确认真实共享是否存在且指向登记的物理目录。</summary>
public static class LocalSmbShareInspector
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ShareInfo2
    {
        [MarshalAs(UnmanagedType.LPWStr)] public string NetName;
        public uint Type;
        [MarshalAs(UnmanagedType.LPWStr)] public string Remark;
        public uint Permissions;
        public uint MaxUses;
        public uint CurrentUses;
        [MarshalAs(UnmanagedType.LPWStr)] public string Path;
        [MarshalAs(UnmanagedType.LPWStr)] public string Password;
    }

    [DllImport("netapi32.dll", CharSet = CharSet.Unicode)]
    private static extern int NetShareGetInfo(string? servername, string netname, int level, out IntPtr bufptr);

    [DllImport("netapi32.dll")]
    private static extern int NetApiBufferFree(IntPtr buffer);

    public static bool TryGetLocalSharePath(string shareName, out string? path)
    {
        path = null;
        if (!OperatingSystem.IsWindows() || string.IsNullOrWhiteSpace(shareName)) return false;
        IntPtr buf = IntPtr.Zero;
        try
        {
            var rc = NetShareGetInfo(null, shareName, 2, out buf);
            if (rc != 0 || buf == IntPtr.Zero) return false;
            var info = Marshal.PtrToStructure<ShareInfo2>(buf);
            path = info.Path;
            return !string.IsNullOrWhiteSpace(path);
        }
        catch
        {
            return false;
        }
        finally
        {
            if (buf != IntPtr.Zero) NetApiBufferFree(buf);
        }
    }

    public static bool ShareMatchesPath(string? shareName, string? expectedPath)
    {
        if (string.IsNullOrWhiteSpace(shareName) || string.IsNullOrWhiteSpace(expectedPath)) return false;
        if (!TryGetLocalSharePath(shareName, out var actual) || string.IsNullOrWhiteSpace(actual)) return false;
        try
        {
            var a = Path.GetFullPath(actual).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var e = Path.GetFullPath(expectedPath).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            return string.Equals(a, e, StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }
}