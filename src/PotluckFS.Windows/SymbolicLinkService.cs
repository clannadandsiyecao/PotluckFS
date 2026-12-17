using System.Runtime.InteropServices;
using System.Text;
using PotluckFS.Core.Models;
using PotluckFS.Core.Services;

namespace PotluckFS.Windows;

public sealed record LinkResult(string UnitId, string LinkPath, string TargetPath, bool Success, string Message);

public static class SymbolicLinkService
{
    public static List<LinkResult> ApplyAll(ClusterManifest manifest)
    {
        var results = new List<LinkResult>();
        if (string.IsNullOrWhiteSpace(manifest.LocalEntryPath))
            manifest.LocalEntryPath = Path.Combine(AppPaths.EntryRoot, manifest.ShareName);
        Directory.CreateDirectory(manifest.LocalEntryPath);

        foreach (var unit in manifest.Units)
        {
            var node = manifest.Nodes.FirstOrDefault(n => n.Id == unit.OwnerNodeId);
            if (node is null)
            {
                results.Add(new LinkResult(unit.Id, unit.LogicalPath, string.Empty, false, "找不到该文件夹的存放电脑。"));
                continue;
            }
            var linkPath = Path.Combine(manifest.LocalEntryPath, unit.LogicalPath.Replace('/', Path.DirectorySeparatorChar));
            try
            {
                var target = AppPaths.ResolveUnitPath(node, unit);
                if (AppPaths.IsLocalNode(node))
                {
                    // 本机单元首次登记时实际目录可能尚未建立；远端共享目录不能由本机擅自创建。
                    if (!Directory.Exists(target))
                    {
                        results.Add(new LinkResult(unit.Id, linkPath, target, false, "存放目录不存在，请检查是否已被移动或删除。"));
                        continue;
                    }
                }
                results.Add(ApplyOne(linkPath, target, unit.Id));
            }
            catch (Exception ex)
            {
                results.Add(new LinkResult(unit.Id, linkPath, string.Empty, false, ex.Message));
            }
        }
        return results;
    }

    public static LinkResult ApplyOne(string linkPath, string targetPath, string unitId)
    {
        try
        {
            var parent = Path.GetDirectoryName(linkPath)!;
            Directory.CreateDirectory(parent);

            if (Directory.Exists(linkPath) || File.Exists(linkPath))
            {
                var attrs = File.GetAttributes(linkPath);
                if ((attrs & FileAttributes.ReparsePoint) != 0)
                {
                    Directory.Delete(linkPath);
                }
                else if (Directory.EnumerateFileSystemEntries(linkPath).Any())
                {
                    return new LinkResult(unitId, linkPath, targetPath, false, "入口路径已存在真实目录且有内容，未覆盖。");
                }
                else
                {
                    Directory.Delete(linkPath);
                }
            }

            Directory.CreateSymbolicLink(linkPath, targetPath);
            return new LinkResult(unitId, linkPath, targetPath, true, "符号链接已更新。");
        }
        catch (Exception ex)
        {
            // 无管理员权限时 Directory.CreateSymbolicLink 可能抛出 IOException/UnauthorizedAccessException；
            // 普通用户在本机卷内可用目录联接（Junction）作为等效入口，不需要开发者模式或提权。
            if (TryCreateJunction(linkPath, targetPath, out var junctionError))
                return new LinkResult(unitId, linkPath, targetPath, true, "目录联接（Junction）已更新。");
            if (ex is UnauthorizedAccessException)
                return new LinkResult(unitId, linkPath, targetPath, false, "创建符号链接需要管理员权限或 Windows 开发者模式；目录联接也未成功：" + junctionError);
            return new LinkResult(unitId, linkPath, targetPath, false, ex.Message + "；目录联接也未成功：" + junctionError);
        }
    }

    public static bool IsSymbolicLink(string path)
    {
        try
        {
            return (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0;
        }
        catch
        {
            return false;
        }
    }

    private const uint GenericWrite = 0x40000000;
    private const uint FileShareAll = 0x00000007;
    private const uint OpenExisting = 3;
    private const uint FileFlagBackupSemantics = 0x02000000;
    private const uint FileFlagOpenReparsePoint = 0x00200000;
    private const uint FsctlSetReparsePoint = 0x000900A4;
    private const uint IOReparseTagMountPoint = 0xA0000003;

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateFile(string lpFileName, uint dwDesiredAccess, uint dwShareMode, IntPtr lpSecurityAttributes,
        uint dwCreationDisposition, uint dwFlagsAndAttributes, IntPtr hTemplateFile);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool DeviceIoControl(IntPtr hDevice, uint dwIoControlCode, byte[] lpInBuffer, int nInBufferSize,
        IntPtr lpOutBuffer, int nOutBufferSize, out int lpBytesReturned, IntPtr lpOverlapped);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr hObject);

    private static bool TryCreateJunction(string linkPath, string targetPath, out string error)
    {
        error = string.Empty;
        try
        {
            var targetFull = Path.GetFullPath(targetPath).TrimEnd('\\');
            var targetRoot = Path.GetPathRoot(targetFull) ?? string.Empty;
            if (!Path.IsPathFullyQualified(targetFull) || targetRoot.Length != 3 || targetRoot[1] != ':')
            {
                error = "目录联接只适用于本机磁盘路径（不支持网络路径）。";
                return false;
            }
            Directory.CreateDirectory(targetFull);
            Directory.CreateDirectory(linkPath);

            var substitute = @"\??\" + targetFull;
            var print = targetFull;
            var substituteBytes = Encoding.Unicode.GetBytes(substitute);
            var printBytes = Encoding.Unicode.GetBytes(print);
            var pathBufferLength = substituteBytes.Length + 2 + printBytes.Length + 2;
            var dataLength = 8 + pathBufferLength;
            var totalLength = 8 + dataLength;
            var buffer = new byte[totalLength];
            BitConverter.GetBytes(IOReparseTagMountPoint).CopyTo(buffer, 0);
            BitConverter.GetBytes((ushort)dataLength).CopyTo(buffer, 4);
            BitConverter.GetBytes((ushort)0).CopyTo(buffer, 6);
            BitConverter.GetBytes((ushort)0).CopyTo(buffer, 8);
            BitConverter.GetBytes((ushort)substituteBytes.Length).CopyTo(buffer, 10);
            BitConverter.GetBytes((ushort)(substituteBytes.Length + 2)).CopyTo(buffer, 12);
            BitConverter.GetBytes((ushort)printBytes.Length).CopyTo(buffer, 14);
            substituteBytes.CopyTo(buffer, 16);
            printBytes.CopyTo(buffer, 16 + substituteBytes.Length + 2);

            var handle = CreateFile(linkPath, GenericWrite, FileShareAll, IntPtr.Zero, OpenExisting,
                FileFlagBackupSemantics | FileFlagOpenReparsePoint, IntPtr.Zero);
            if (handle == new IntPtr(-1))
            {
                error = "无法打开入口目录：" + Marshal.GetLastWin32Error();
                TryDeleteEmptyDirectory(linkPath);
                return false;
            }
            try
            {
                if (!DeviceIoControl(handle, FsctlSetReparsePoint, buffer, buffer.Length, IntPtr.Zero, 0, out _, IntPtr.Zero))
                {
                    error = "写入目录联接失败（错误码 " + Marshal.GetLastWin32Error() + "）。";
                    TryDeleteEmptyDirectory(linkPath);
                    return false;
                }
            }
            finally
            {
                CloseHandle(handle);
            }
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            TryDeleteEmptyDirectory(linkPath);
            return false;
        }
    }

    private static void TryDeleteEmptyDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path) && !Directory.EnumerateFileSystemEntries(path).Any()) Directory.Delete(path);
        }
        catch { }
    }
}