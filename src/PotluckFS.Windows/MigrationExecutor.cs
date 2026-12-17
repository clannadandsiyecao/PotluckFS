using PotluckFS.Core.Models;
using PotluckFS.Core.Services;

namespace PotluckFS.Windows;

public sealed record MigrationProgress(string Step, int Percent, string Message);

public sealed record MigrationResult(bool Success, string Message, MigrationRecord? Record, bool MappingWarning = false);

public static class MigrationExecutor
{
    /// <summary>
    /// 安全版迁移：只做预检、复制到目标位置并校验；绝不切换映射、不删除源文件、不删除目标。
    /// 自动切换与源空间释放需通过独立安全设计并经过实机验收后再开放。
    /// </summary>
    public static async Task<MigrationResult> ExecuteAsync(
        ClusterManifest manifest,
        ClusterStore store,
        StorageUnit unit,
        NodeInfo targetNode,
        Member actor,
        bool fullVerify,
        int retainHours,
        IProgress<MigrationProgress>? progress = null,
        CancellationToken ct = default)
    {
        await Task.Yield();
        MigrationRecord? record = null;
        string? targetDir = null;
        try
        {
            record = ManifestService.BeginMigration(manifest, unit.Id, targetNode.Id, fullVerify, retainHours, actor);
            progress?.Report(new MigrationProgress("预检", 5, "检查源目录、目标空间与占用情况…"));
            record.State = MigrationState.Preflight;
            store.Save(manifest);

            var sourceNode = manifest.Nodes.FirstOrDefault(n => n.Id == unit.OwnerNodeId);
            if (sourceNode is null) throw new InvalidOperationException("源存放电脑不存在。");
            if (!sourceNode.IsOnline) throw new InvalidOperationException($"源电脑 {sourceNode.Id} 当前离线。");
            if (!targetNode.IsOnline) throw new InvalidOperationException($"目标电脑 {targetNode.Id} 当前离线。");
            if (unit.OwnerNodeId == targetNode.Id) throw new InvalidOperationException("目标电脑就是当前存放电脑。");

            var targetRoot = AppPaths.ResolveNodeRoot(manifest, targetNode);
            var sourceDir = AppPaths.ResolveUnitPath(manifest, unit);
            targetDir = Path.Combine(targetRoot, unit.Id);
            record.SourcePath = sourceDir;
            record.TargetPath = targetDir;

            if (!Directory.Exists(sourceDir)) throw new InvalidOperationException("源文件夹不存在，未做任何修改。");
            if (Directory.Exists(targetDir) && Directory.EnumerateFileSystemEntries(targetDir).Any())
                throw new InvalidOperationException("目标位置已存在同名且非空的目录，未做任何修改。请先人工核对目标目录。");

            Directory.CreateDirectory(targetRoot);
            try
            {
                var drive = new DriveInfo(Path.GetPathRoot(Path.GetFullPath(targetDir))!);
                if (drive.IsReady && drive.AvailableFreeSpace > 0 && drive.AvailableFreeSpace < 64L * 1024 * 1024)
                    throw new InvalidOperationException("目标磁盘剩余空间不足。");
            }
            catch (ArgumentException) { }

            ct.ThrowIfCancellationRequested();
            progress?.Report(new MigrationProgress("复制", 30, "正在复制到目标位置（仅复制，不切换、不删除源）…"));
            record.State = MigrationState.Copying;
            store.Save(manifest);

            var logPath = Path.Combine(AppPaths.LogsRoot, $"migration-{record.Id}.log");
            Directory.CreateDirectory(AppPaths.LogsRoot);
            var copy = RobocopyService.CopyDirectory(sourceDir, targetDir, logPath, ct);
            record.LogPath = logPath;
            if (!copy.Success) throw new InvalidOperationException($"复制失败（Robocopy 退出码 {copy.ExitCode}），源数据保持不变。");

            var stats = FileOps.GetStats(targetDir);
            record.CopiedFiles = stats.FileCount;
            record.CopiedBytes = stats.TotalBytes;

            ct.ThrowIfCancellationRequested();
            progress?.Report(new MigrationProgress("校验", 65, fullVerify ? "正在逐文件完整校验（SHA-256）…" : "正在进行快速校验（文件清单与大小）…"));
            record.State = MigrationState.Verifying;
            store.Save(manifest);
            var verification = FileOps.VerifyDirectories(sourceDir, targetDir, fullVerify);
            if (!verification.Equal)
                throw new InvalidOperationException(verification.Message + " 源数据和已复制内容均已保留，未做切换。");

            record.State = MigrationState.Copied;
            record.CompletedAt = DateTimeOffset.Now;
            record.Message = $"复制并校验完成（{record.CopiedFiles:N0} 个文件，{Formatting.Bytes(record.CopiedBytes)}）。已保留源文件与目标副本；本版本不切换映射、不自动释放源空间。";
            ManifestService.AddLog(manifest, actor, "复制校验完成", record.LogicalPath, "成功（未切换）", $"{record.FromNodeId} → {record.ToNodeId}，目标：{targetDir}");
            store.Save(manifest);
            progress?.Report(new MigrationProgress("完成", 100, record.Message));
            return new MigrationResult(true, record.Message, record);
        }
        catch (OperationCanceledException)
        {
            if (record is not null)
            {
                record.State = MigrationState.Failed;
                record.Message = "用户取消：源数据保持原样；已复制的部分保留在目标位置供人工检查，未切换映射。";
                record.CompletedAt = DateTimeOffset.Now;
                store.Save(manifest);
            }
            return new MigrationResult(false, "已取消复制，源数据保持不变，未切换映射。", record);
        }
        catch (Exception ex)
        {
            // 不再删除目标副本：目标可能是用户数据或中断后唯一可用副本，保留并交由人工核对。
            if (record is not null)
            {
                record.State = MigrationState.Failed;
                record.Message = ex.Message + (string.IsNullOrWhiteSpace(targetDir) ? string.Empty : $"（目标副本已保留：{targetDir}）");
                record.CompletedAt = DateTimeOffset.Now;
                ManifestService.AddLog(manifest, actor, "复制校验失败", record.LogicalPath, "失败", ex.Message);
                store.Save(manifest);
            }
            return new MigrationResult(false, ex.Message, record);
        }
    }

    public static Task<(bool Success, string Message)> ReleaseNowAsync(ClusterManifest manifest, ClusterStore store, MigrationRecord record, Member actor)
    {
        return Task.FromResult((false, "当前版本已停用“释放源空间/自动删除”功能，避免误删唯一数据；源文件保持不变，请人工核对后处理。"));
    }

    public static Task<int> ReleaseExpiredAsync(ClusterManifest manifest, ClusterStore store)
    {
        // 自动释放已停用：后台任务即使被旧版计划任务唤起，也不会删除任何目录。
        return Task.FromResult(0);
    }
}