using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using PotluckFS.Core.Models;
using PotluckFS.Core.Services;

namespace PotluckFS.Windows;

/// <summary>为共享统一访问入口创建桌面快捷方式（只创建 .lnk，不复制或移动任何业务文件）。</summary>
public static class DesktopShortcutService
{
    [ComImport]
    [Guid("00021401-0000-0000-C000-000000000046")]
    private class ShellLinkComObject { }

    [ComImport]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    [Guid("000214F9-0000-0000-C000-000000000046")]
    private interface IShellLinkW
    {
        void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszFile, int cch, IntPtr pfd, uint fFlags);
        void GetIDList(out IntPtr ppidl);
        void SetIDList(IntPtr pidl);
        void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszName, int cch);
        void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string pszName);
        void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszDir, int cch);
        void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string pszDir);
        void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszArgs, int cch);
        void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string pszArgs);
        void GetHotkey(out short pwHotkey);
        void SetHotkey(short wHotkey);
        void GetShowCmd(out int piShowCmd);
        void SetShowCmd(int iShowCmd);
        void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszIconPath, int cch, out int piIcon);
        void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string pszIconPath, int iIcon);
        void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string pszPathRel, uint dwReserved);
        void Resolve(IntPtr hwnd, uint fFlags);
        void SetPath([MarshalAs(UnmanagedType.LPWStr)] string pszFile);
    }

    [ComImport]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    [Guid("0000010b-0000-0000-C000-000000000046")]
    private interface IPersistFile
    {
        void GetClassID(out Guid pClassID);
        [PreserveSig] int IsDirty();
        void Load([MarshalAs(UnmanagedType.LPWStr)] string pszFileName, uint dwMode);
        void Save([MarshalAs(UnmanagedType.LPWStr)] string pszFileName, [MarshalAs(UnmanagedType.Bool)] bool fRemember);
        void SaveCompleted([MarshalAs(UnmanagedType.LPWStr)] string pszFileName);
        void GetCurFile([MarshalAs(UnmanagedType.LPWStr)] out string ppszFileName);
    }
    public static string CreateForShare(string shareName, string targetPath)
        => Create(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), shareName, targetPath);

    /// <summary>
    /// 加入的共享只有一个远端目录时，桌面快捷方式直接指向 \\主机名\共享名；
    /// 多目录或本机目录仍指向本机统一访问入口文件夹。
    /// </summary>
    /// <summary>
    /// 桌面快捷方式名称与主用户共享的文件夹名保持一致：只有一个共享文件夹时使用该文件夹名（unit.Name）；
    /// 有多个文件夹时快捷方式指向统一入口文件夹，名称沿用共享名称。
    /// </summary>
    public static string ResolveShortcutName(ClusterManifest manifest)
    {
        if (manifest.Units.Count == 1)
        {
            var folderName = manifest.Units[0].Name?.Trim();
            if (!string.IsNullOrWhiteSpace(folderName)) return folderName;
        }
        return manifest.ShareName;
    }

    public static string ResolveShareTarget(ClusterManifest manifest, string entryPath)
    {
        if (manifest.Units.Count == 1)
        {
            var unit = manifest.Units[0];
            var node = manifest.Nodes.FirstOrDefault(n => n.Id == unit.OwnerNodeId);
            if (node is not null && !AppPaths.IsLocalNode(node)
                && !string.IsNullOrWhiteSpace(node.HostName) && !string.IsNullOrWhiteSpace(unit.ShareName))
                return $@"\\{node.HostName}\{unit.ShareName}";
        }
        return entryPath;
    }

    public static string Create(string desktopDirectory, string shareName, string targetPath)
    {
        if (string.IsNullOrWhiteSpace(desktopDirectory))
            throw new InvalidOperationException("找不到当前用户的桌面目录。");
        if (string.IsNullOrWhiteSpace(targetPath))
            throw new InvalidOperationException("统一访问入口路径为空，无法创建桌面快捷方式。");
        Directory.CreateDirectory(desktopDirectory);
        // 网络共享路径由主机提供，不能在本机擅自创建目录；只有本机路径才预创建。
        if (!IsNetworkPath(targetPath)) Directory.CreateDirectory(targetPath);

        var baseName = SanitizeFileName(shareName);
        if (string.IsNullOrWhiteSpace(baseName)) baseName = "PotluckFS共享";
        var fileName = baseName + ".lnk";
        if (Directory.Exists(Path.Combine(desktopDirectory, baseName)))
            fileName = baseName + " - PotluckFS.lnk";
        var shortcutPath = Path.Combine(desktopDirectory, fileName);
        CreateShortcutFile(shortcutPath, targetPath, "PotluckFS 共享入口：" + shareName);
        return shortcutPath;
    }

    /// <summary>在指定路径创建 .lnk 快捷方式；支持本机目录和 \\主机\共享 网络路径，无需管理员权限。</summary>
    public static string CreateShortcutFile(string shortcutPath, string targetPath, string description)
    {
        if (string.IsNullOrWhiteSpace(shortcutPath)) throw new InvalidOperationException("快捷方式路径为空。");
        if (string.IsNullOrWhiteSpace(targetPath)) throw new InvalidOperationException("快捷方式目标为空。");
        var parent = Path.GetDirectoryName(shortcutPath);
        if (!string.IsNullOrWhiteSpace(parent)) Directory.CreateDirectory(parent);

        var shellType = Type.GetTypeFromProgID("WScript.Shell")
                        ?? throw new InvalidOperationException("当前系统不支持创建快捷方式（WScript.Shell 不可用）。");
        // 优先使用原生 Shell Link COM 接口：它不会解析或验证网络目标是否在线，
        // 对 \\主机名\共享名 以及中文桌面路径更稳定；WScript.Shell 作为兼容回退。
        try
        {
            var link = (IShellLinkW)new ShellLinkComObject();
            link.SetPath(targetPath);
            link.SetDescription(description);
            if (!IsNetworkPath(targetPath))
                link.SetWorkingDirectory(targetPath);
            var iconPath = Path.Combine(Environment.SystemDirectory, "shell32.dll");
            link.SetIconLocation(iconPath, 3);
            ((IPersistFile)link).Save(shortcutPath, true);
            if (File.Exists(shortcutPath)) return shortcutPath;
        }
        catch
        {
            // 回退到 WScript.Shell 再尝试一次。
        }

        object? shell = null;
        object? shortcut = null;
        try
        {
            shell = Activator.CreateInstance(shellType)
                    ?? throw new InvalidOperationException("无法创建快捷方式生成器。");
            shortcut = shellType.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { shortcutPath });
            if (shortcut is null) throw new InvalidOperationException("无法创建快捷方式对象。");
            var shortcutType = shortcut.GetType();
            shortcutType.InvokeMember("TargetPath", BindingFlags.SetProperty, null, shortcut, new object[] { targetPath });
            if (!IsNetworkPath(targetPath))
                shortcutType.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, shortcut, new object[] { targetPath });
            shortcutType.InvokeMember("Description", BindingFlags.SetProperty, null, shortcut, new object[] { description });
            shortcutType.InvokeMember("IconLocation", BindingFlags.SetProperty, null, shortcut, new object[] { @"%SystemRoot%\System32\shell32.dll,3" });
            shortcutType.InvokeMember("Save", BindingFlags.InvokeMethod, null, shortcut, null);
            return shortcutPath;
        }
        finally
        {
            if (shortcut is not null) { try { Marshal.FinalReleaseComObject(shortcut); } catch { } }
            if (shell is not null) { try { Marshal.FinalReleaseComObject(shell); } catch { } }
        }
    }

    public static bool IsNetworkPath(string path)
        => path.StartsWith(@"\\", StringComparison.Ordinal) || path.StartsWith("//", StringComparison.Ordinal);

    public static string SanitizeFileName(string? name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var clean = new string((name ?? string.Empty).Trim().Select(ch => invalid.Contains(ch) ? '_' : ch).ToArray());
        return clean.TrimEnd('.', ' ');
    }
}