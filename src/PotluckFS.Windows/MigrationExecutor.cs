using PotluckFS.Core.Models;
using PotluckFS.Core.Services;

namespace PotluckFS.Windows;

public sealed record MigrationProgress(string Step, int Percent, string Message);

public sealed record MigrationResult(bool Success, string Message, MigrationRecord? Record, bool MappingWarning = false);

public static class MigrationExecutor
{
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
        NodeInfo? sourceNode = manifest.Nodes.FirstOrDefault(n => n.Id == unit.OwnerNodeId);
        string? targetDir = null;
        bool targetCreatedByUs = false;
        try
        {
            record = ManifestService.BeginMigration(manifest, unit.Id, targetNode.Id, fullVerify, retainHours, actor);
            progress?.Report(new MigrationProgress("预检", 5, "检查源目录、目标空间与占用情况…"));
            record.State = MigrationState.Preflight;
            store.Save(manifest);

            sourceNode ??= manifest.Nodes.FirstOrDefault(n => n.Id == unit.OwnerNodeId);
            if (sourceNode is null) throw new InvalidOperationException("源存放电脑不存在。");
            if (!sourceNode.IsOnline) throw new InvalidOperationException($"源电脑 {sourceNode.Id} 当前离线。");
            if (!targetNode.IsOnline) throw new InvalidOperationException($"目标电脑 {targetNode.Id} 当前离线。");

            var sourceRoot = AppPaths.ResolveNodeRoot(sourceNode.Id, sourceNode.StorageRoot);
            var targetRoot = AppPaths.ResolveNodeRoot(targetNode.Id, targetNode.StorageRoot);
            var sourceDir = Path.Combine(sourceRoot, unit.Id);
            targetDir = Path.Combine(targetRoot, unit.Id);

            if (!Directory.Exists(sourceDir)) throw new InvalidOperationException("源文件夹不存在，未做任何修改。");
            if (Directory.Exists(targetDir) && Directory.EnumerateFileSystemEntries(targetDir).Any())
                throw new InvalidOperationException("目标电脑已存在同名数据目录，未做任何修改。");

            Directory.CreateDirectory(targetRoot);
            try
            {
                var drive = new DriveInfo(Path.GetPathRoot(Path.GetFullPath(targetDir))!);
                if (drive.IsReady && drive.AvailableFreeSpace > 0 && drive.AvailableFreeSpace < 64L * 1024 * 1024)
                    throw new InvalidOperationException("目标电脑磁盘剩余空间不足。");
            }
            catch (ArgumentException) { }

            progress?.Report(new MigrationProgress("只读锁定", 15, "锁定源存储单元，准备复制…"));
            record.State = MigrationState.Locking;
            store.Save(manifest);
            var aclWarnings = new List<string>();
            if (!WindowsProcess.IsAdministrator())
            {
                aclWarnings.Add("未以管理员身份运行：未重建远端 ACL/SACL 与共享权限");
            }
            else
            {
                var audit = SecurityService.ApplyFolderAudit(sourceDir);
                if (!audit.Success) aclWarnings.Add("源目录审计锁定未生效：" + audit.Detail);
            }

            ct.ThrowIfCancellationRequested();
            progress?.Report(new MigrationProgress("复制", 30, "正在复制文件（Robocopy，多线程）…"));
            record.State = MigrationState.Copying;
            store.Save(manifest);

            var logPath = Path.Combine(AppPaths.LogsRoot, $"migration-{record.Id}.log");
            Directory.CreateDirectory(AppPaths.LogsRoot);
            if (!Directory.Exists(targetDir)) targetCreatedByUs = true;
            var copy = RobocopyService.CopyDirectory(sourceDir, targetDir, logPath, ct);
            record.LogPath = logPath;
            if (!copy.Success) throw new InvalidOperationException($"复制失败（Robocopy 退出码 {copy.ExitCode}），已保留源数据。");

            var stats = FileOps.GetStats(targetDir);
            record.CopiedFiles = stats.FileCount;
            record.CopiedBytes = stats.TotalBytes;

            ct.ThrowIfCancellationRequested();
            progress?.Report(new MigrationProgress("校验", 60, fullVerify ? "正在进行 SHA-256 完整校验…" : "正在进行快速校验…"));
            record.State = MigrationState.Verifying;
            store.Save(manifest);
            var verification = FileOps.VerifyDirectories(sourceDir, targetDir, fullVerify);
            if (!verification.Equal) throw new InvalidOperationException(verification.Message + " 已保留源数据，未切换映射。");

            progress?.Report(new MigrationProgress("配置目标", 75, "配置目标目录权限与审计，按成员身份重建…"));
            record.State = MigrationState.Configuring;
            store.Save(manifest);
            if (WindowsProcess.IsAdministrator())
            {
                var permission = SecurityService.ApplyFolderAcl(targetDir, manifest, unit.Id);
                if (!permission.Success) aclWarnings.Add("目标目录 ACL：" + permission.Detail);
                var targetAudit = SecurityService.ApplyFolderAudit(targetDir);
                if (!targetAudit.Success) aclWarnings.Add("目标目录 SACL：" + targetAudit.Detail);
            }

            progress?.Report(new MigrationProgress("切换映射", 86, "更新权威清单并切换本地入口映射…"));
            record.State = MigrationState.Switching;
            store.Save(manifest);
            ManifestService.CommitUnitOwner(manifest, unit, targetNode, sourceNode);
            record.State = MigrationState.VerifyingAccess;

            progress?.Report(new MigrationProgress("验证访问", 92, "验证目标目录可读并刷新本地符号链接…"));
            if (!Directory.Exists(targetDir)) throw new InvalidOperationException("切换后目标目录不可访问，已中止。");

            if (retainHours == 0)
            {
                FileOps.TryDeleteDirectory(sourceDir);
                record.State = MigrationState.Completed;
                record.CompletedAt = DateTimeOffset.Now;
                record.Message = "完整校验通过，已释放原电脑空间。" + (aclWarnings.Count > 0 ? " 注意：" + string.Join("；", aclWarnings) : string.Empty);
                ManifestService.AddLog(manifest, actor, "完成迁移", record.LogicalPath, "成功", $"{record.FromNodeId} → {record.ToNodeId}，立即释放源空间");
            }
            else
            {
                ManifestService.MarkAwaitingRelease(manifest, record, DateTimeOffset.Now.AddHours(24));
                if (aclWarnings.Count > 0) record.Message += " 注意：" + string.Join("；", aclWarnings);
                ManifestService.AddLog(manifest, actor, "完成迁移", record.LogicalPath, "成功", $"{record.FromNodeId} → {record.ToNodeId}，保留源数据 24 小时");
            }

            var links = SymbolicLinkService.ApplyAll(manifest);
            var linkFailed = links.Where(l => !l.Success).ToList();
            if (linkFailed.Count > 0)
            {
                record.Message += " 映射提示：" + linkFailed[0].Message;
                ManifestService.AddLog(manifest, actor, "更新目录映射", manifest.ShareName, "部分完成", $"{linkFailed.Count} 个符号链接未更新：{linkFailed[0].Message}");
            }

            store.Save(manifest);
            progress?.Report(new MigrationProgress("完成", 100, record.Message));
            return new MigrationResult(true, record.Message, record, linkFailed.Count > 0);
        }
        catch (OperationCanceledException)
        {
            if (record is not null)
            {
                record.State = MigrationState.Failed;
                record.Message = "用户取消迁移，已保留源数据与原映射。";
                record.CompletedAt = DateTimeOffset.Now;
                store.Save(manifest);
            }
            return new MigrationResult(false, "已取消迁移，源数据保持不变。", record);
        }
        catch (Exception ex)
        {
            if (targetCreatedByUs && targetDir is not null)
            {
                try { FileOps.TryDeleteDirectory(targetDir); } catch { }
            }
            if (record is not null)
            {
                record.State = MigrationState.Failed;
                record.Message = ex.Message;
                record.CompletedAt = DateTimeOffset.Now;
                ManifestService.AddLog(manifest, ActorOrSystem(manifest, actor), "迁移失败", record.LogicalPath, "失败", ex.Message);
                store.Save(manifest);
            }
            return new MigrationResult(false, ex.Message, record);
        }
    }

    private static Member ActorOrSystem(ClusterManifest manifest, Member actor) => actor;

    public static async Task<(bool Success, string Message)> ReleaseNowAsync(ClusterManifest manifest, ClusterStore store, MigrationRecord record, Member actor)
    {
        await Task.Yield();
        try
        {
            var unit = manifest.Units.FirstOrDefault(u => u.Id == record.UnitId);
            var sourceNode = manifest.Nodes.FirstOrDefault(n => n.Id == record.FromNodeId);
            if (unit is null || sourceNode is null) return (false, "找不到迁移记录对应的源目录。");
            if (record.State != MigrationState.AwaitingRelease) return (false, "当前状态不需要释放。");
            var sourceDir = Path.Combine(AppPaths.ResolveNodeRoot(sourceNode.Id, sourceNode.StorageRoot), unit.Id);
            if (Directory.Exists(sourceDir)) FileOps.TryDeleteDirectory(sourceDir);
            ManifestService.FinishRelease(manifest, record, actor, manual: true);
            store.Save(manifest);
            return (true, "原电脑空间已释放。");
        }
        catch (Exception ex)
        {
            return (false, ex.Message);
        }
    }

    public static async Task<int> ReleaseExpiredAsync(ClusterManifest manifest, ClusterStore store)
    {
        int released = 0;
        var master = ManifestService.GetMaster(manifest);
        if (master is null) return 0;
        foreach (var record in manifest.Migrations.Where(m => m.State == MigrationState.AwaitingRelease && m.ReleaseAt <= DateTimeOffset.Now).ToList())
        {
            var result = await ReleaseNowAsync(manifest, store, record, master);
            if (result.Success)
            {
                record.Message = "保留期结束，已自动释放原电脑空间。";
                released++;
            }
        }
        if (released > 0) store.Save(manifest);
        return released;
    }
}