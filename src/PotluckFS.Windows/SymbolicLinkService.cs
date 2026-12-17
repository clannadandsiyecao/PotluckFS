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
            if (node is null) continue;
            var target = Path.Combine(AppPaths.ResolveNodeRoot(node.Id, node.StorageRoot), unit.Id);
            Directory.CreateDirectory(target);
            var linkPath = Path.Combine(manifest.LocalEntryPath, unit.LogicalPath.Replace('/', Path.DirectorySeparatorChar));
            results.Add(ApplyOne(linkPath, target, unit.Id));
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
        catch (UnauthorizedAccessException)
        {
            return new LinkResult(unitId, linkPath, targetPath, false, "创建符号链接需要管理员权限或 Windows 开发者模式。");
        }
        catch (Exception ex)
        {
            return new LinkResult(unitId, linkPath, targetPath, false, ex.Message);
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
}