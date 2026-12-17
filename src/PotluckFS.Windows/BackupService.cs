using System.Text.Json;
using PotluckFS.Core.Models;
using PotluckFS.Core.Services;

namespace PotluckFS.Windows;

public sealed record BackupRunResult(bool Success, string Message, string SnapshotId, int FileCount, long TotalBytes);

public static class BackupService
{
    private sealed class SnapshotMarker
    {
        public string SnapshotId { get; set; } = string.Empty;
        public bool Completed { get; set; }
        public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.Now;
        public List<string> UnitIds { get; set; } = new();
        public List<string> Failures { get; set; } = new();
    }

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
        if (manifest.Units.Count == 0)
        {
            manifest.Backup.LastRunStatus = "失败（没有可备份的文件夹）";
            manifest.Backup.LastError = "当前共享没有登记任何文件夹，未创建空备份。";
            store.Save(manifest);
            return new BackupRunResult(false, "备份失败：当前共享没有登记任何文件夹。", string.Empty, 0, 0);
        }

        var backupRoot = GetBackupRoot(manifest);
        foreach (var unit in manifest.Units)
        {
            string sourceFull;
            try { sourceFull = Path.GetFullPath(AppPaths.ResolveUnitPath(manifest, unit)); }
            catch { continue; } // 远端尚未发布共享等情况会在逐单元备份时如实记为失败
            var backupFull = Path.GetFullPath(backupRoot);
            if (IsSameOrUnder(backupFull, sourceFull) || IsSameOrUnder(sourceFull, backupFull))
            {
                const string message = "备份目标不能位于被备份的文件夹内，也不能包含被备份的文件夹。";
                manifest.Backup.LastRunStatus = "失败";
                manifest.Backup.LastError = message;
                store.Save(manifest);
                return new BackupRunResult(false, "备份失败：" + message, string.Empty, 0, 0);
            }
        }

        var now = DateTimeOffset.Now;
        var snapshotId = now.ToString("yyyyMMdd-HHmmss");
        var snapshotRoot = Path.Combine(backupRoot, snapshotId);
        int suffix = 1;
        while (Directory.Exists(snapshotRoot))
            snapshotRoot = Path.Combine(backupRoot, snapshotId + "-" + (suffix++));
        try
        {
            Directory.CreateDirectory(snapshotRoot);
            int totalFiles = 0;
            long totalBytes = 0;
            int expectedUnits = manifest.Units.Count;
            int successUnits = 0;
            var copiedUnitIds = new List<string>();
            var failures = new List<string>();

            foreach (var unit in manifest.Units)
            {
                ct.ThrowIfCancellationRequested();
                var node = manifest.Nodes.FirstOrDefault(n => n.Id == unit.OwnerNodeId);
                if (node is null)
                {
                    failures.Add($"{unit.LogicalPath}：找不到存放电脑 {unit.OwnerNodeId}");
                    continue;
                }
                try
                {
                    var sourceDir = AppPaths.ResolveUnitPath(manifest, unit);
                    if (!Directory.Exists(sourceDir))
                    {
                        progress?.Report($"{unit.LogicalPath}：源目录不可用，未完成");
                        failures.Add($"{unit.LogicalPath}：存放电脑离线或源目录不可用");
                        continue;
                    }
                    var destDir = Path.Combine(snapshotRoot, unit.Id);
                    progress?.Report($"备份并校验 {unit.LogicalPath} …");
                    await FileOps.CopyDirectoryManagedAsync(sourceDir, destDir, null, ct);
                    var verify = FileOps.VerifyDirectories(sourceDir, destDir, fullHash: true);
                    if (!verify.Equal)
                    {
                        failures.Add($"{unit.LogicalPath}：{verify.Message}");
                        continue;
                    }
                    var stats = FileOps.GetStats(destDir);
                    totalFiles += stats.FileCount;
                    totalBytes += stats.TotalBytes;
                    successUnits++;
                    copiedUnitIds.Add(unit.Id);
                    unit.LastBackupAt = DateTimeOffset.Now;
                    unit.UnbackedUpChanges = 0;
                }
                catch (OperationCanceledException) { throw; }
                catch (Exception ex)
                {
                    failures.Add($"{unit.LogicalPath}：{ex.Message}");
                }
            }

            bool completed = failures.Count == 0 && successUnits == expectedUnits && expectedUnits > 0;
            WriteMarker(snapshotRoot, new SnapshotMarker
            {
                SnapshotId = Path.GetFileName(snapshotRoot),
                Completed = completed,
                CreatedAt = now,
                UnitIds = copiedUnitIds,
                Failures = failures
            });

            if (!completed)
            {
                var status = successUnits > 0 ? $"部分成功（{successUnits}/{expectedUnits} 个文件夹）" : "失败";
                manifest.Backup.LastRunStatus = status;
                manifest.Backup.LastError = failures.Count > 0 ? string.Join("；", failures) : "备份未完整完成。";
                // 只有全部文件夹都成功才推进“最近完整成功时间”，部分成功不会伪装成完整保护。
                ManifestService.AddLog(manifest, actor, "执行备份", Path.GetFileName(snapshotRoot), successUnits > 0 ? "部分成功" : "失败", manifest.Backup.LastError);
                store.Save(manifest);
                progress?.Report("备份未完整完成。");
                return new BackupRunResult(false, $"备份未完整完成：{status}。{manifest.Backup.LastError}", Path.GetFileName(snapshotRoot), totalFiles, totalBytes);
            }

            manifest.Backup.LastSuccessAt = DateTimeOffset.Now;
            manifest.Backup.LastRunStatus = $"成功（{totalFiles} 个文件，{Formatting.Bytes(totalBytes)}）";
            manifest.Backup.LastError = string.Empty;
            manifest.Backup.SkippedAtInit = false;
            ManifestService.AddLog(manifest, actor, "执行备份", Path.GetFileName(snapshotRoot), "成功", $"{totalFiles} 个文件，{Formatting.Bytes(totalBytes)}，已逐文件校验");
            store.Save(manifest);
            progress?.Report("备份完成，已逐文件校验。");
            return new BackupRunResult(true, $"备份完成：{totalFiles} 个文件，{Formatting.Bytes(totalBytes)}。", Path.GetFileName(snapshotRoot), totalFiles, totalBytes);
        }
        catch (Exception ex)
        {
            try
            {
                if (Directory.Exists(snapshotRoot))
                {
                    WriteMarker(snapshotRoot, new SnapshotMarker
                    {
                        SnapshotId = Path.GetFileName(snapshotRoot),
                        Completed = false,
                        CreatedAt = DateTimeOffset.Now,
                        Failures = new List<string> { ex.Message }
                    });
                }
                manifest.Backup.LastRunStatus = "失败";
                manifest.Backup.LastError = ex.Message;
                store.Save(manifest);
            }
            catch { }
            return new BackupRunResult(false, "备份失败：" + ex.Message, Path.GetFileName(snapshotRoot), 0, 0);
        }
    }

    private static void WriteMarker(string snapshotRoot, SnapshotMarker marker)
    {
        var json = JsonSerializer.Serialize(marker, new JsonSerializerOptions { WriteIndented = true });
        File.WriteAllText(Path.Combine(snapshotRoot, "snapshot.json"), json);
    }

    private static bool IsSameOrUnder(string path, string parent)
    {
        var p = Path.GetFullPath(path).TrimEnd('\\', '/');
        var q = Path.GetFullPath(parent).TrimEnd('\\', '/');
        if (p.Equals(q, StringComparison.OrdinalIgnoreCase)) return true;
        return p.StartsWith(q + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    }

    public static List<BackupSnapshot> ListSnapshots(ClusterManifest manifest)
    {
        var root = GetBackupRoot(manifest);
        var snapshots = new List<BackupSnapshot>();
        if (!Directory.Exists(root)) return snapshots;
        foreach (var snapshotDir in Directory.EnumerateDirectories(root))
        {
            var name = Path.GetFileName(snapshotDir);
            var markerPath = Path.Combine(snapshotDir, "snapshot.json");
            SnapshotMarker? marker = null;
            if (File.Exists(markerPath))
            {
                try { marker = JsonSerializer.Deserialize<SnapshotMarker>(File.ReadAllText(markerPath)); } catch { marker = null; }
                // 新格式明确标记为未完成（部分/失败）的快照不进入正常恢复列表。
                if (marker is not null && !marker.Completed) continue;
            }
            DateTimeOffset ts;
            if (!DateTimeOffset.TryParseExact(name, "yyyyMMdd-HHmmss", System.Globalization.CultureInfo.InvariantCulture,
                    System.Globalization.DateTimeStyles.AssumeLocal, out ts))
            {
                if (!DateTimeOffset.TryParseExact(name.Length > 15 ? name[..15] : name, "yyyyMMdd-HHmmss", System.Globalization.CultureInfo.InvariantCulture,
                        System.Globalization.DateTimeStyles.AssumeLocal, out ts))
                {
                    try { ts = Directory.GetCreationTimeUtc(snapshotDir); } catch { ts = DateTimeOffset.Now; }
                }
            }
            foreach (var unitDir in Directory.EnumerateDirectories(snapshotDir))
            {
                if (Path.GetFileName(unitDir).Equals("snapshot.json", StringComparison.OrdinalIgnoreCase)) continue;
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
                    // 只有带有完整标记的新快照才是已核验；旧格式/无标记快照只供浏览，标为未核验。
                    Verified = marker is not null && marker.Completed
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
        string? tempPath = null;
        try
        {
            var source = Path.GetFullPath(Path.Combine(snapshotUnitDirectory, relativePath));
            var root = Path.GetFullPath(snapshotUnitDirectory);
            if (!source.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                return (false, "非法的文件路径。", null);
            if (!File.Exists(source)) return (false, "快照中不存在该文件。", null);

            var destFull = Path.GetFullPath(destinationPath);
            if (destFull.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                return (false, "不能恢复到备份快照目录内部。", null);
            var destDir = Path.GetDirectoryName(destFull)!;
            Directory.CreateDirectory(destDir);

            // 先在同一目录写入临时文件并核对长度，成功后再替换目标，失败不破坏原文件。
            tempPath = Path.Combine(destDir, "." + Path.GetFileName(destFull) + ".pfs-restore-" + Guid.NewGuid().ToString("N")[..6]);
            File.Copy(source, tempPath, false);
            if (new FileInfo(tempPath).Length != new FileInfo(source).Length)
                throw new IOException("恢复临时文件大小不一致。");

            string? preCopy = null;
            if (File.Exists(destFull) && createPreRestoreCopy)
            {
                var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss");
                preCopy = destFull + ".恢复前备份-" + stamp;
                int n = 1;
                while (File.Exists(preCopy)) preCopy = destFull + ".恢复前备份-" + stamp + "-" + (n++);
                File.Copy(destFull, preCopy, false);
            }
            File.Move(tempPath, destFull, true);
            tempPath = null;
            return (true, "已恢复到指定位置。", preCopy);
        }
        catch (Exception ex)
        {
            return (false, ex.Message, null);
        }
        finally
        {
            if (tempPath is not null)
            {
                try { if (File.Exists(tempPath)) File.Delete(tempPath); } catch { }
            }
        }
    }
}