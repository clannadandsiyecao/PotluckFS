using PotluckFS.Core.Models;
using PotluckFS.Core.Services;

namespace PotluckFS.Windows;

/// <summary>
/// 创建共享时的系统级配置（目录映射、ACL、SMB 共享、审核策略/SACL、计划任务）。
/// 可由管理员主进程直接调用，也可由提权子进程在 UAC 授权后调用。
/// </summary>
public static class PrivilegedSetupService
{
    public static List<string> ApplyInit(ClusterManifest manifest, Member master, bool auditSelected, bool registerTasks)
    {
        var notes = new List<string>();
        if (!WindowsProcess.IsAdministrator())
        {
            notes.Add("! 需要管理员权限：未能发布共享、配置 NTFS 权限/审核与计划任务");
            return notes;
        }

        var localNode = manifest.Nodes.FirstOrDefault(AppPaths.IsLocalNode) ?? manifest.Nodes.FirstOrDefault();
        if (localNode is null)
        {
            notes.Add("! 找不到本机节点，无法完成系统配置");
            return notes;
        }

        try
        {
            var links = SymbolicLinkService.ApplyAll(manifest);
            var failed = links.Count(l => !l.Success);
            notes.Add(failed == 0 ? "✓ 本地目录映射已建立" : $"! 目录映射 {links.Count - failed}/{links.Count} 成功：{links.First(l => !l.Success).Message}");
            localNode.PendingMappings = failed;
        }
        catch (Exception ex)
        {
            localNode.PendingMappings = manifest.Units.Count;
            notes.Add("! 目录映射未完成：" + ex.Message);
        }

        var masterAccount = string.IsNullOrWhiteSpace(master.WindowsAccount) ? WindowsProcess.CurrentUserAccount() : master.WindowsAccount;
        var localUnits = manifest.Units.Where(u => u.OwnerNodeId == localNode.Id).ToList();
        foreach (var unit in localUnits)
        {
            var dir = AppPaths.ResolveUnitPath(manifest, unit);
            var acl = SecurityService.ApplyFolderAcl(dir, manifest, unit.Id);
            notes.Add(acl.Success ? "✓ 共享文件夹 NTFS 权限已按成员配置" : "! NTFS 权限配置失败：" + acl.Detail);

            if (string.IsNullOrWhiteSpace(unit.ShareName) || !LocalSmbShareInspector.ShareMatchesPath(unit.ShareName, dir))
            {
                var publishName = string.IsNullOrWhiteSpace(unit.ShareName) ? $"PotluckFS-{unit.Id}" : unit.ShareName;
                var share = SecurityService.ConfigureSmbShareForUnit(manifest, publishName, dir, unit.Id, masterAccount);
                if (share.Success)
                {
                    unit.ShareName = publishName;
                    notes.Add($"✓ 已发布文件夹共享：\\\\{Environment.MachineName}\\{publishName}");
                }
                else
                {
                    notes.Add("! 文件夹共享发布失败（其他电脑暂时无法访问该文件夹）：" + share.Detail);
                }
            }
        }

        if (auditSelected)
        {
            var audit = SecurityService.EnableAuditPolicy(manifest.Settings.EnableReadAudit);
            bool auditOk = audit.Success;
            if (!audit.Success)
            {
                notes.Add("! 审核配置未完全生效：" + audit.Detail);
            }
            else
            {
                foreach (var unit in localUnits)
                {
                    var dir = AppPaths.ResolveUnitPath(manifest, unit);
                    var sacl = SecurityService.ApplyFolderAudit(dir);
                    if (!sacl.Success)
                    {
                        auditOk = false;
                        notes.Add("! 审核配置未完全生效：" + sacl.Detail);
                    }
                }
                if (auditOk) notes.Add("✓ 文件系统审核策略与文件夹 SACL 已启用");
            }
            manifest.Settings.AuditConfigured = auditOk;
            localNode.AuditConfigured = auditOk;
        }
        else
        {
            notes.Add("! 未勾选任何审核事件：未启用审核策略与文件夹 SACL");
        }

        if (registerTasks)
        {
            var exe = Environment.ProcessPath ?? System.Diagnostics.Process.GetCurrentProcess().MainModule?.FileName ?? string.Empty;
            var includeArchive = manifest.Settings.AuditArchiveEnabled;
            var tasks = ScheduledTaskService.RegisterCoreTasks(exe, manifest.Backup.BackupTimeHour, manifest.Settings.AuditArchiveHour,
                includeSync: true,
                includeBackup: manifest.Backup.Enabled,
                includeArchive: includeArchive,
                includeCleanup: false);
            var syncOk = tasks.FirstOrDefault(r => r.TaskName.EndsWith("\\Sync", StringComparison.OrdinalIgnoreCase))?.Success == true;
            var backupOk = !manifest.Backup.Enabled || tasks.FirstOrDefault(r => r.TaskName.EndsWith("\\Backup", StringComparison.OrdinalIgnoreCase))?.Success == true;
            localNode.SyncTaskOk = syncOk;
            localNode.BackupTaskOk = backupOk;
            var taskOk = tasks.Count(t => t.Success);
            var names = string.Join("/", tasks.Select(t => t.TaskName.Split('\\').Last()));
            notes.Add(taskOk == tasks.Count
                ? $"✓ 已按勾选注册计划任务：{names}"
                : $"! 计划任务 {taskOk}/{tasks.Count} 成功（{names}）：{tasks.First(t => !t.Success).Detail.Split('\n')[0]}");
        }
        else
        {
            notes.Add("! 未勾选注册计划任务：本机同步/备份/归档任务未安装，可在设置中按需开启");
        }

        manifest.LastChecks = HealthCheckService.Evaluate(manifest);
        return notes;
    }
}