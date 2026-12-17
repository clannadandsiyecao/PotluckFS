using PotluckFS.Core.Models;

namespace PotluckFS.Core.Services;

public static class HealthCheckService
{
    public static List<CheckResult> Evaluate(ClusterManifest manifest)
    {
        var now = DateTimeOffset.Now;
        var checks = new List<CheckResult>();

        // 1. 网络与共享
        var offlineNodes = manifest.Nodes.Where(n => !n.IsOnline).ToList();
        var onlineNodes = manifest.Nodes.Where(n => n.IsOnline).ToList();
        var localNode = manifest.Nodes.FirstOrDefault(n => AppPaths.IsLocalNode(n));
        var unpublished = localNode is null
            ? new List<StorageUnit>()
            : manifest.Units.Where(u => u.OwnerNodeId == localNode.Id && string.IsNullOrWhiteSpace(u.ShareName)).ToList();
        var shareMissing = unpublished.Count > 0;
        checks.Add(new CheckResult
        {
            Key = "network",
            Category = "网络与共享",
            Severity = shareMissing ? CheckSeverity.Error : (offlineNodes.Count == 0 ? CheckSeverity.Ok : CheckSeverity.Warning),
            Title = "网络与共享",
            Detail = shareMissing
                ? $"本机文件夹尚未发布 SMB 共享：{string.Join("、", unpublished.Select(u => u.LogicalPath))}；其他电脑暂时无法访问"
                : offlineNodes.Count == 0
                    ? $"{onlineNodes.Count} 台电脑在线（状态来自最近同步记录，未实时探测网络位置），共享“{manifest.ShareName}”计划正常"
                    : $"{onlineNodes.Count} 台电脑在线（状态来自最近同步记录）；{string.Join("、", offlineNodes.Select(n => n.Id))} 离线，相关目录暂不可用",
            Fixable = shareMissing,
            FixAction = shareMissing ? "fix-share" : string.Empty,
            Suggestion = shareMissing
                ? "修复会在本机发布实际存储文件夹的 SMB 共享（需要管理员权限），不会共享整个磁盘或修改业务文件。"
                : (offlineNodes.Count == 0 ? string.Empty : "确认离线电脑是否开机并连接局域网；离线期间其存放的目录会显示暂不可用。"),
            CheckedAt = now
        });

        // 2. 目录映射
        var pending = manifest.Nodes.Where(n => n.PendingMappings > 0).ToList();
        checks.Add(new CheckResult
        {
            Key = "mapping",
            Category = "目录映射",
            Severity = pending.Count == 0 ? CheckSeverity.Ok : CheckSeverity.Warning,
            Title = "目录映射",
            Detail = pending.Count == 0
                ? "所有在线电脑的统一访问入口映射与权威清单一致"
                : $"{string.Join("、", pending.Select(n => $"{n.Id} 有 {n.PendingMappings} 个映射待同步"))}",
            Fixable = pending.Count > 0,
            FixAction = "fix-mapping",
            Suggestion = "映射同步只更新统一访问入口的目录映射，不移动或修改业务文件。",
            CheckedAt = now
        });

        // 3. 审计配置
        var auditBad = manifest.Nodes.Where(n => n.IsOnline && !n.AuditConfigured).ToList();
        var auditSeverity = !manifest.Settings.AuditConfigured || auditBad.Count > 0 ? CheckSeverity.Error : CheckSeverity.Ok;
        checks.Add(new CheckResult
        {
            Key = "audit",
            Category = "审计配置",
            Severity = auditSeverity,
            Title = "审计配置",
            Detail = auditSeverity == CheckSeverity.Ok
                ? "高级审核策略与文件夹 SACL 已启用；可记录新建、修改、删除、改权限"
                : auditBad.Count > 0
                    ? $"{string.Join("、", auditBad.Select(n => n.Id))} 文件夹审核规则缺失，期间操作可能无法追溯"
                    : "集群审计策略未启用",
            Fixable = auditSeverity != CheckSeverity.Ok,
            FixAction = "fix-audit",
            Suggestion = "修复会启用审核策略并在存放目录上重建 SACL，不修改业务文件。",
            CheckedAt = now
        });

        // 4. 备份与恢复状态
        var last = manifest.Backup.LastSuccessAt;
        var backupSeverity = CheckSeverity.Ok;
        var backupDetail = $"最近成功备份：{Formatting.FullTime(last)}（每 {manifest.Backup.FrequencyHours} 小时，保留 {manifest.Backup.RetentionDays} 天）";
        if (!manifest.Backup.Enabled)
        {
            backupSeverity = CheckSeverity.Error;
            backupDetail = "未配置备份 —— 误删或文件损坏将无法恢复";
        }
        else if (last is null)
        {
            backupSeverity = CheckSeverity.Error;
            backupDetail = "备份已启用但尚未成功运行过一次";
        }
        else if (now - last.Value > TimeSpan.FromHours(Math.Max(36, manifest.Backup.FrequencyHours + 12)))
        {
            backupSeverity = CheckSeverity.Warning;
            backupDetail = $"最近成功备份为 {Formatting.FullTime(last)}，已超过计划间隔";
        }
        else if (manifest.Backup.LastRunStatus.StartsWith("部分") || manifest.Backup.LastRunStatus.StartsWith("失败"))
        {
            backupSeverity = CheckSeverity.Warning;
            backupDetail = $"最近一次备份未完整成功：{manifest.Backup.LastRunStatus}" + (string.IsNullOrWhiteSpace(manifest.Backup.LastError) ? string.Empty : $"（{manifest.Backup.LastError}）");
        }
        else if (manifest.Units.Any(u => u.Protection != ProtectionStatus.Protected))
        {
            backupSeverity = CheckSeverity.Warning;
            backupDetail += $"，但仍有 {manifest.Units.Count(u => u.Protection != ProtectionStatus.Protected)} 个目录存在未备份修改";
        }
        checks.Add(new CheckResult
        {
            Key = "backup",
            Category = "备份与计划任务",
            Severity = backupSeverity,
            Title = "备份与恢复",
            Detail = backupDetail,
            Fixable = manifest.Backup.Enabled,
            FixAction = manifest.Backup.Enabled ? "backup-now" : "open-backup-settings",
            Suggestion = backupSeverity == CheckSeverity.Ok ? string.Empty : "配置备份目标并执行一次成功备份后，才能保证误删或误改可恢复。",
            CheckedAt = now
        });

        // 5. 计划任务
        var taskBad = manifest.Nodes.Where(n => n.IsOnline && (!n.SyncTaskOk || (manifest.Backup.Enabled && !n.BackupTaskOk))).ToList();
        checks.Add(new CheckResult
        {
            Key = "tasks",
            Category = "计划任务",
            Severity = taskBad.Count == 0 ? CheckSeverity.Ok : CheckSeverity.Warning,
            Title = "计划任务",
            Detail = taskBad.Count == 0
                ? "目录映射同步、备份任务状态正常"
                : taskBad.All(n => !n.SyncTaskOk && !n.BackupTaskOk)
                    ? $"{string.Join("、", taskBad.Select(n => n.Id))} 尚未注册计划任务（同步/备份不会自动运行）"
                    : $"{string.Join("、", taskBad.Select(n => n.Id))} 计划任务未完整注册或状态异常",
            Fixable = taskBad.Count > 0,
            FixAction = "fix-tasks",
            Suggestion = "重新注册只包含同步/备份/归档子命令的 Windows 计划任务，不常驻后台。",
            CheckedAt = now
        });

        // 6. 成员账号与凭据
        var membersWithIssues = manifest.Members.Where(m => m.IsActive && !m.CredentialsComplete).Select(m => m.DisplayName).ToList();
        var nodesWithIssues = manifest.Nodes.Where(n => n.IsOnline && !n.CredentialsComplete).Select(n => n.Id).ToList();
        var credIssue = membersWithIssues.Count > 0 || nodesWithIssues.Count > 0;
        checks.Add(new CheckResult
        {
            Key = "credentials",
            Category = "成员账号与凭据",
            Severity = credIssue ? CheckSeverity.Warning : CheckSeverity.Ok,
            Title = "成员账号与凭据",
            Detail = credIssue
                ? $"待补齐：{string.Join("、", membersWithIssues.Concat(nodesWithIssues))}；可能无法访问部分存放电脑"
                : "所有成员的 Windows 账号映射与凭据管理器配置完整",
            // 凭据需在各成员电脑凭据管理器中由本人实际输入，软件不能验证或代填，因此不提供“一键修复”。
            Fixable = false,
            Suggestion = "在对应成员电脑上用 Windows 凭据管理器输入存放节点的账号密码后，由该成员本人确认完成；软件不保存明文密码，也不会自动把该项标为正常。",
            CheckedAt = now
        });

        // 7. 离线节点上的目录
        var affectedUnits = manifest.Units.Where(u => manifest.Nodes.Any(n => n.Id == u.OwnerNodeId && !n.IsOnline)).ToList();
        if (affectedUnits.Count > 0)
        {
            checks.Add(new CheckResult
            {
                Key = "offline-units",
                Category = "目录可用性",
                Severity = CheckSeverity.Warning,
                Title = "部分目录暂不可用",
                Detail = string.Join("；", affectedUnits.Select(u => $"{u.LogicalPath}（{u.OwnerNodeId} 离线）")),
                Fixable = false,
                Suggestion = "等待存放电脑上线；不要通过手工删除映射目录来“修复”。"
            });
        }

        manifest.LastChecks = checks;
        return checks;
    }
}