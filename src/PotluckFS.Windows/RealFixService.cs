using System.Diagnostics;
using PotluckFS.Core.Models;
using PotluckFS.Core.Services;

namespace PotluckFS.Windows;

/// <summary>
/// 检查与修复的真实执行入口：只做真实的映射重建/审核配置/计划任务注册，并在结束后重新探测；
/// 任何一步失败都如实返回失败，不会在配置里直接把状态改成正常。
/// </summary>
public static class RealFixService
{
    public static CheckResult? Apply(ClusterManifest manifest, string checkKey, Member actor)
    {
        if (!ManifestService.CanPerform(actor, ManagementAction.Repair))
            throw new InvalidOperationException("当前角色无权执行修复。");
        var localNode = manifest.Nodes.FirstOrDefault(n => !string.IsNullOrWhiteSpace(n.HostName)
            && n.HostName.Equals(Environment.MachineName, StringComparison.OrdinalIgnoreCase));

        switch (checkKey)
        {
            case "network":
            {
                var localUnits = localNode is null
                    ? new List<StorageUnit>()
                    : manifest.Units.Where(u => u.OwnerNodeId == localNode.Id && string.IsNullOrWhiteSpace(u.ShareName)).ToList();
                if (!WindowsProcess.IsAdministrator())
                {
                    ManifestService.AddLog(manifest, actor, "发布文件夹共享", "本机", "失败", "需要管理员权限发布 SMB 共享");
                    break;
                }
                if (localUnits.Count == 0)
                {
                    ManifestService.AddLog(manifest, actor, "发布文件夹共享", localNode?.DisplayName ?? Environment.MachineName, "成功", "本机已登记的文件夹都已有共享名，无需重复发布");
                    break;
                }
                var master = ManifestService.GetMaster(manifest);
                var account = string.IsNullOrWhiteSpace(master?.WindowsAccount) ? WindowsProcess.CurrentUserAccount() : master!.WindowsAccount;
                var details = new List<string>();
                bool allPublished = true;
                foreach (var unit in localUnits)
                {
                    var publishName = $"PotluckFS-{unit.Id}";
                    var dir = AppPaths.ResolveUnitPath(manifest, unit);
                    var acl = SecurityService.ApplyFolderAcl(dir, manifest, unit.Id);
                    if (!acl.Success)
                    {
                        allPublished = false;
                        details.Add($"{unit.LogicalPath}：NTFS 权限未完全配置（{acl.Detail}）");
                    }
                    var share = SecurityService.ConfigureSmbShare(publishName, dir, account);
                    if (share.Success)
                    {
                        unit.ShareName = publishName;
                        details.Add($"{unit.LogicalPath}：已发布为 \\\\{Environment.MachineName}\\{publishName}");
                    }
                    else
                    {
                        allPublished = false;
                        details.Add($"{unit.LogicalPath}：{share.Detail}");
                    }
                }
                ManifestService.AddLog(manifest, actor, "发布文件夹共享", localNode?.DisplayName ?? Environment.MachineName,
                    allPublished ? "成功" : "失败",
                    allPublished ? string.Join("；", details) : $"仅完成本机可验证部分：{string.Join("；", details)}");
                break;
            }
            case "mapping":
            {
                var links = SymbolicLinkService.ApplyAll(manifest);
                int failed = links.Count(l => !l.Success);
                if (localNode is not null) localNode.PendingMappings = failed;
                var errors = string.Join("；", links.Where(l => !l.Success).Select(l => $"{Path.GetFileName(l.LinkPath)}：{l.Message}"));
                ManifestService.AddLog(manifest, actor, "修复目录映射", localNode?.DisplayName ?? Environment.MachineName,
                    failed == 0 ? "成功" : "失败",
                    failed == 0 ? $"本机 {links.Count} 个入口已重新核对并更新" : $"{failed}/{links.Count} 个入口未更新：{errors}");
                break;
            }
            case "audit":
            {
                if (!WindowsProcess.IsAdministrator())
                {
                    ManifestService.AddLog(manifest, actor, "修复审计配置", "本机", "失败", "需要管理员权限执行审核策略与 SACL 配置");
                    var failed = HealthCheckService.Evaluate(manifest);
                    return failed.FirstOrDefault(c => c.Key == checkKey);
                }
                var policy = SecurityService.EnableAuditPolicy(manifest.Settings.EnableReadAudit);
                if (!policy.Success)
                {
                    ManifestService.AddLog(manifest, actor, "修复审计配置", "本机", "失败", "审核策略未生效：" + policy.Detail);
                    break;
                }
                var localUnits = manifest.Units.Where(u => u.OwnerNodeId == (localNode?.Id ?? string.Empty)).ToList();
                var messages = new List<string>();
                bool allOk = localUnits.Count > 0;
                foreach (var unit in localUnits)
                {
                    var dir = AppPaths.ResolveUnitPath(manifest, unit);
                    var audit = SecurityService.ApplyFolderAudit(dir);
                    if (!audit.Success) allOk = false;
                    messages.Add($"{unit.LogicalPath}：{(audit.Success ? "SACL 已重建" : audit.Detail)}");
                }
                if (localNode is not null) localNode.AuditConfigured = allOk;
                manifest.Settings.AuditConfigured = allOk && manifest.Nodes.Where(n => n.IsOnline).All(n => n.AuditConfigured);
                ManifestService.AddLog(manifest, actor, "修复审计配置", localNode?.DisplayName ?? Environment.MachineName,
                    allOk ? "成功" : "失败",
                    allOk ? "审核策略已启用；" + string.Join("；", messages) : $"仅完成本机可验证部分：{string.Join("；", messages)}（其他电脑需在各节点管理员身份下分别修复）");
                break;
            }
            case "tasks":
            {
                var exe = Environment.ProcessPath ?? Process.GetCurrentProcess().MainModule?.FileName ?? string.Empty;
                if (string.IsNullOrWhiteSpace(exe) || !File.Exists(exe))
                {
                    ManifestService.AddLog(manifest, actor, "修复计划任务", "本机", "失败", "找不到当前程序路径，无法注册计划任务");
                    break;
                }
                var results = ScheduledTaskService.RegisterCoreTasks(
                    exe,
                    manifest.Backup.BackupTimeHour,
                    manifest.Settings.AuditArchiveHour,
                    includeSync: true,
                    includeBackup: manifest.Backup.Enabled,
                    includeArchive: manifest.Settings.AuditArchiveEnabled,
                    includeCleanup: false);
                bool syncOk = results.FirstOrDefault(r => r.TaskName.EndsWith("\\Sync", StringComparison.OrdinalIgnoreCase))?.Success == true;
                bool backupOk = !manifest.Backup.Enabled || results.FirstOrDefault(r => r.TaskName.EndsWith("\\Backup", StringComparison.OrdinalIgnoreCase))?.Success == true;
                if (localNode is not null)
                {
                    localNode.SyncTaskOk = syncOk;
                    localNode.BackupTaskOk = backupOk;
                }
                bool ok = results.All(r => r.Success);
                var detail = string.Join("；", results.Select(r => $"{r.TaskName.Split('\\').Last()}：{(r.Success ? "成功" : r.Detail)}"));
                ManifestService.AddLog(manifest, actor, "修复计划任务", localNode?.DisplayName ?? Environment.MachineName, ok ? "成功" : "失败", detail);
                break;
            }
            default:
                return null;
        }

        var checks = HealthCheckService.Evaluate(manifest);
        manifest.LastChecks = checks;
        return checks.FirstOrDefault(c => c.Key == checkKey);
    }
}