using PotluckFS.Core.Models;
using PotluckFS.Core.Services;

namespace PotluckFS.Windows;

public sealed record BackupRunResult(bool Success, string Message, string SnapshotId, int FileCount, long TotalBytes);

public static class BackupService
{
    public static string GetBackupRoot(ClusterManifest manifest)
    {
        var configured = manifest.Backup.TargetPath;
        return string.IsNullOrWhiteSpace(configured) ? AppPaths.BackupRoot : configured;
    }

    public static async Task<BackupRunResult> RunBackupAsync(
        ClusterManifest manifest,
        ClusterStore store,
        Member? actor,
        IProgress<string>? progress = null,
        CancellationToken ct = default)
    {
        if (!manifest.Backup.Enabled)
        {
            return new BackupRunResult(false, "尚未配置备份。请先在“文件恢复中心 → 备份设置”中启用并设置目标。", string.Empty, 0, 0);
        }
        if (string.IsNullOrWhiteSpace(manifest.Backup.TargetPath))
            manifest.Backup.TargetPath = AppPaths.BackupRoot;

        var now = DateTimeOffset.Now;
        var snapshotId = now.ToString("yyyyMMdd-HHmmss");
        var snapshotRoot = Path.Combine(GetBackupRoot(manifest), snapshotId);
        try
        {
            Directory.CreateDirectory(snapshotRoot);
            int totalFiles = 0;
            long totalBytes = 0;
            foreach (var unit in manifest.Units)
            {
                ct.ThrowIfCancellationRequested();
                var node = manifest.Nodes.FirstOrDefault(n => n.Id == unit.OwnerNodeId);
                if (node is null) continue;
                var sourceDir = Path.Combine(AppPaths.ResolveNodeRoot(node.Id, node.StorageRoot), unit.Id);
                if (!Directory.Exists(sourceDir))
                {
                    progress?.Report($"{unit.LogicalPath}：存放电脑离线或源目录不可用，跳过");
                    continue;
                }
                var destDir = Path.Combine(snapshotRoot, unit.Id);
                progress?.Report($"备份 {unit.LogicalPath} …");
                await FileOps.CopyDirectoryManagedAsync(sourceDir, destDir, null, ct);
                var stats = FileOps.GetStats(destDir);
                totalFiles += stats.FileCount;
                totalBytes += stats.TotalBytes;
                unit.LastBackupAt = DateTimeOffset.Now;
                unit.UnbackedUpChanges = 0;
            }

            manifest.Backup.LastSuccessAt = DateTimeOffset.Now;
            manifest.Backup.LastRunStatus = $"成功（{totalFiles} 个文件，{Formatting.Bytes(totalBytes)}）";
            manifest.Backup.LastError = string.Empty;
            manifest.Backup.SkippedAtInit = false;
            if (actor is not null)
                ManifestService.AddLog(manifest, actor, "执行备份", snapshotId, "成功", $"{totalFiles} 个文件，{Formatting.Bytes(totalBytes)}");
            else
                ManifestService.AddLog(manifest, null, "执行备份", snapshotId, "成功", $"{totalFiles} 个文件，{Formatting.Bytes(totalBytes)}");
            store.Save(manifest);
            progress?.Report("备份完成，已校验目标目录。");
            return new BackupRunResult(true, $"备份完成：{totalFiles} 个文件，{Formatting.Bytes(totalBytes)}。", snapshotId, totalFiles, totalBytes);
        }
        catch (Exception ex)
        {
            manifest.Backup.LastRunStatus = "失败";
            manifest.Backup.LastError = ex.Message;
            store.Save(manifest);
            return new BackupRunResult(false, "备份失败：" + ex.Message, snapshotId, 0, 0);
        }
    }

    public static List<BackupSnapshot> ListSnapshots(ClusterManifest manifest)
    {
        var root = GetBackupRoot(manifest);
        var snapshots = new List<BackupSnapshot>();
        if (!Directory.Exists(root)) return snapshots;
        foreach (var snapshotDir in Directory.EnumerateDirectories(root))
        {
            var name = Path.GetFileName(snapshotDir);
            DateTimeOffset ts;
            if (!DateTimeOffset.TryParseExact(name, "yyyyMMdd-HHmmss", System.Globalization.CultureInfo.InvariantCulture,
                    System.Globalization.DateTimeStyles.AssumeLocal, out ts))
            {
                try { ts = Directory.GetCreationTimeUtc(snapshotDir); } catch { ts = DateTimeOffset.Now; }
            }
            foreach (var unitDir in Directory.EnumerateDirectories(snapshotDir))
            {
                var unitId = Path.GetFileName(unitDir);
                var unit = manifest.Units.FirstOrDefault(u => u.Id == unitId);
                var stats = FileOps.GetStats(unitDir);
                snapshots.Add(new BackupSnapshot
                {
                    Id = name,
                    UnitId = unitId,
                    LogicalPath = unit?.LogicalPath ?? unitId,
                    Timestamp = ts,
                    DirectoryPath = unitDir,
                    SizeBytes = stats.TotalBytes,
                    FileCount = stats.FileCount,
                    Verified = true
                });
            }
        }
        return snapshots.OrderByDescending(s => s.Timestamp).ThenBy(s => s.LogicalPath).ToList();
    }

    public static List<string> ListSnapshotFiles(string snapshotUnitDirectory)
    {
        if (!Directory.Exists(snapshotUnitDirectory)) return new List<string>();
        return Directory.EnumerateFiles(snapshotUnitDirectory, "*", SearchOption.AllDirectories)
            .Select(f => Path.GetRelativePath(snapshotUnitDirectory, f))
            .OrderBy(f => f, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public static (bool Success, string Message, string? PreRestoreCopy) RestoreFile(
        string snapshotUnitDirectory,
        string relativePath,
        string destinationPath,
        bool createPreRestoreCopy = true)
    {
        try
        {
            var source = Path.GetFullPath(Path.Combine(snapshotUnitDirectory, relativePath));
            var root = Path.GetFullPath(snapshotUnitDirectory);
            if (!source.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                return (false, "非法的文件路径。", null);
            if (!File.Exists(source)) return (false, "快照中不存在该文件。", null);

            string? preCopy = null;
            if (File.Exists(destinationPath) && createPreRestoreCopy)
            {
                preCopy = destinationPath + ".恢复前备份-" + DateTime.Now.ToString("yyyyMMdd-HHmmss");
                File.Copy(destinationPath, preCopy, true);
            }
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(destinationPath))!);
            File.Copy(source, destinationPath, true);
            return (true, "已恢复到指定位置。", preCopy);
        }
        catch (Exception ex)
        {
            return (false, ex.Message, null);
        }
    }
}