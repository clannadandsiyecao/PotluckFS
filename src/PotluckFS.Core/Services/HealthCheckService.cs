using PotluckFS.Core.Models;

namespace PotluckFS.Core.Services;

public static class HealthCheckService
{
    /// <summary>
    /// 影响共享能否正常使用或会让共享无法发布/访问的必要项。其余（审计、备份、计划任务、安全提醒、
    /// 网络位置提醒等）属于可选优化，默认收在“全部检查项”里，不打扰日常使用。
    /// </summary>
    public static bool IsEssential(CheckResult check)
    {
        if (check.Severity == CheckSeverity.Ok || check.Ignored) return false;
        return check.Key switch
        {
            "network" or "mapping" or "credentials" or "offline-units" => true,
            "win-server" or "win-workstation" => check.Severity == CheckSeverity.Error,
            "win-smb" => check.Severity == CheckSeverity.Error,
            "win-firewall" => check.Severity == CheckSeverity.Error,
            "win-profile" => check.Severity == CheckSeverity.Error,
            _ => false
        };
    }

    public static List<CheckResult> Evaluate(ClusterManifest manifest, bool forceRefreshEnvironment = false)
    {
        var now = DateTimeOffset.Now;
        var checks = new List<CheckResult>();

        // 1. 网络与共享
        var localNode = manifest.Nodes.FirstOrDefault(AppPaths.IsLocalNode);
        if (localNode is not null) localNode.IsOnline = true;
        var offlineNodes = manifest.Nodes.Where(n => !n.IsOnline).ToList();
        var onlineNodes = manifest.Nodes.Where(n => n.IsOnline).ToList();
        var localUnits = localNode is null
            ? new List<StorageUnit>()
            : manifest.Units.Where(u => u.OwnerNodeId == localNode.Id).ToList();
        // 不只相信清单里的 ShareName：必须核对 Windows 实际 SMB 共享表以及共享指向的真实路径。
        var unpublished = localUnits
            .Where(u => string.IsNullOrWhiteSpace(u.ShareName)
                || !LocalSmbShareInspector.ShareMatchesPath(u.ShareName, u.PhysicalPath))
            .ToList();
        var shareMissing = unpublished.Count > 0;
        var permissionsPending = localUnits.Count > 0 && manifest.Settings.SharePermissionsDirty;
        var networkIssue = shareMissing || permissionsPending;
        var offlineWithUnits = offlineNodes.Where(n => manifest.Units.Any(u => u.OwnerNodeId == n.Id)).ToList();
        checks.Add(new CheckResult
        {
            Key = "network",
            Category = "网络与共享",
            Severity = shareMissing ? CheckSeverity.Error : (permissionsPending ? CheckSeverity.Warning : (offlineWithUnits.Count == 0 ? CheckSeverity.Ok : CheckSeverity.Warning)),
            Title = "网络与共享",
            Detail = shareMissing
                ? $"本机文件夹未实际发布为 SMB 共享（或共享被删除/指向了错误路径）：{string.Join("、", unpublished.Select(u => u.LogicalPath))}；其他电脑无法访问"
                : permissionsPending
                    ? "成员权限已修改，但尚未成功应用到本机 Windows SMB 共享与文件夹 NTFS 权限；其他成员电脑可能仍无法访问"
                    : offlineWithUnits.Count == 0
                        ? $"{onlineNodes.Count}/{manifest.Nodes.Count} 台电脑在线（局域网心跳或最近上线状态）；共享“{manifest.ShareName}”计划正常" +
                          (offlineNodes.Count > 0 ? "；离线电脑当前没有登记存放目录" : string.Empty)
                        : $"{onlineNodes.Count}/{manifest.Nodes.Count} 台电脑在线；{string.Join("、", offlineWithUnits.Select(n => n.DisplayName))} 离线，其存放的目录暂不可用",
            Fixable = networkIssue,
            FixAction = networkIssue ? "fix-share" : string.Empty,
            Suggestion = shareMissing
                ? "修复会在本机发布实际存储文件夹的 SMB 共享（需要管理员权限），不会共享整个磁盘或修改业务文件。"
                : permissionsPending
                    ? "修复会按当前成员权限重建本机 SMB 共享并应用文件夹 NTFS 权限（需要管理员权限），不会改动业务文件。"
                    : (offlineWithUnits.Count == 0 ? string.Empty : "确认离线电脑是否开机并连接局域网；离线期间其存放的目录会显示暂不可用。"),
            CheckedAt = now
        });

        // 2. 目录映射：只检查本机节点。每台电脑只能刷新自己的统一访问入口，不能替远端电脑修复映射。
        IEnumerable<NodeInfo> mappingNodes = localNode is not null ? new[] { localNode } : manifest.Nodes;
        var pending = mappingNodes.Where(n => n.PendingMappings > 0).ToList();
        checks.Add(new CheckResult
        {
            Key = "mapping",
            Category = "目录映射",
            Severity = pending.Count == 0 ? CheckSeverity.Ok : CheckSeverity.Warning,
            Title = "目录映射",
            Detail = pending.Count == 0
                ? (localNode is not null ? "本机统一访问入口映射与权威清单一致（其他电脑的映射由各自本机维护）" : "统一访问入口映射与权威清单一致")
                : $"{string.Join("、", pending.Select(n => $"{n.DisplayName} 有 {n.PendingMappings} 个映射待同步"))}",
            Fixable = pending.Count > 0,
            FixAction = "fix-mapping",
            Suggestion = "映射同步只更新本机统一访问入口的目录映射，不移动或修改业务文件。",
            CheckedAt = now
        });

        // 3. 审计配置（高级可选功能，不影响日常共享；作为可选提醒）
        var auditBad = manifest.Nodes.Where(n => n.IsOnline && !n.AuditConfigured).ToList();
        var auditSeverity = !manifest.Settings.AuditConfigured || auditBad.Count > 0 ? CheckSeverity.Warning : CheckSeverity.Ok;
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
            backupSeverity = CheckSeverity.Warning;
            backupDetail = "未配置备份 —— 不影响日常共享；如希望误删或损坏后可恢复，请配置备份目标";
        }
        else if (last is null)
        {
            backupSeverity = CheckSeverity.Warning;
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

        // 5. 计划任务：只检查本机节点的任务，其他电脑的任务由各自电脑维护。
        IEnumerable<NodeInfo> taskNodes = localNode is not null ? new[] { localNode } : manifest.Nodes.Where(n => n.IsOnline).ToList();
        var taskBad = taskNodes.Where(n => !n.SyncTaskOk || (manifest.Backup.Enabled && !n.BackupTaskOk)).ToList();
        checks.Add(new CheckResult
        {
            Key = "tasks",
            Category = "计划任务",
            Severity = taskBad.Count == 0 ? CheckSeverity.Ok : CheckSeverity.Warning,
            Title = "计划任务",
            Detail = taskBad.Count == 0
                ? "目录映射同步、备份任务状态正常"
                : taskBad.All(n => !n.SyncTaskOk && !n.BackupTaskOk)
                    ? $"{string.Join("、", taskBad.Select(n => n.DisplayName))} 尚未注册计划任务（同步/备份不会自动运行）"
                    : $"{string.Join("、", taskBad.Select(n => n.DisplayName))} 计划任务未完整注册或状态异常",
            Fixable = taskBad.Count > 0,
            FixAction = "fix-tasks",
            Suggestion = "重新注册只包含同步/备份/归档子命令的 Windows 计划任务，不常驻后台。",
            CheckedAt = now
        });

        // 6. 成员账号与凭据：Windows 账号已登记即可用；密码由 Windows 凭据管理器保管，软件不验证也不保存。
        var masterMember = ManifestService.GetMaster(manifest);
        var masterNode = manifest.Nodes.FirstOrDefault(n => string.Equals(n.Id, manifest.MasterNodeId, StringComparison.OrdinalIgnoreCase))
                         ?? manifest.Nodes.FirstOrDefault(n => masterMember is not null && masterMember.NodeIds.Contains(n.Id, StringComparer.OrdinalIgnoreCase));
        var membersWithoutAccount = manifest.Members.Where(m => m.IsActive && string.IsNullOrWhiteSpace(m.WindowsAccount)).Select(m => m.DisplayName).ToList();
        var localIsMember = localNode is not null && masterNode is not null && !string.Equals(localNode.Id, masterNode.Id, StringComparison.OrdinalIgnoreCase);
        var masterMissingAccount = localIsMember && string.IsNullOrWhiteSpace(masterMember?.WindowsAccount);
        var credIssue = membersWithoutAccount.Count > 0 || masterMissingAccount;
        var memberHint = localIsMember && masterNode is not null && masterMember is not null && !string.IsNullOrWhiteSpace(masterMember.WindowsAccount)
            ? $"本机访问主电脑 \\\\{masterNode.HostName}\\共享 时若弹出账号密码，请输入主电脑账号 {masterNode.HostName}\\{masterMember.WindowsAccount}，并勾选记住（只保存在本机 Windows 凭据管理器，软件不保存密码）"
            : "成员 Windows 账号已登记；跨电脑访问若弹出账号密码提示，请按其电脑的 Windows 账号保存（软件不保存密码）";
        checks.Add(new CheckResult
        {
            Key = "credentials",
            Category = "成员账号与凭据",
            Severity = credIssue ? CheckSeverity.Warning : CheckSeverity.Ok,
            Title = "成员账号与凭据",
            Detail = membersWithoutAccount.Count > 0
                ? $"未登记 Windows 账号：{string.Join("、", membersWithoutAccount)}；可能无法访问存放电脑"
                : masterMissingAccount
                    ? "主电脑节点未登记 Windows 账号；其他电脑首次访问时不知道应使用哪个账号"
                    : memberHint,
            // 凭据需在各成员电脑凭据管理器中由本人实际输入，软件不能验证或代填，因此不提供“一键修复”。
            Fixable = false,
            Suggestion = credIssue ? "请先在“成员与权限”为该成员补充 Windows 账号。" : string.Empty,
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

        // 8. Windows 原生共享环境（网络位置、SMB 服务、防火墙、SMB 协议、Guest/密码保护）
        checks.AddRange(WindowsShareEnvironmentInspector.Inspect(manifest, now, forceRefreshEnvironment));

        var ignored = new HashSet<string>(manifest.Settings.IgnoredCheckKeys ?? new List<string>(), StringComparer.OrdinalIgnoreCase);
        foreach (var check in checks)
            check.Ignored = check.Severity != CheckSeverity.Ok && ignored.Contains(check.Key);
        manifest.LastChecks = checks;
        return checks;
    }
}