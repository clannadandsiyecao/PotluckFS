using System.Text;
using PotluckFS.App.Dialogs;
using PotluckFS.Core.Models;
using PotluckFS.Core.Services;
using PotluckFS.Windows;

namespace PotluckFS.App;

internal static class Program
{
    private const string MutexName = "PotluckFS.App.SingleInstance";

    [STAThread]
    private static int Main(string[] args)
    {
        if (ElevatedHelper.TryRunFromArgs(args, out var elevatedExit)) return elevatedExit;
        var taskArgIndex = Array.FindIndex(args, a => a.Equals("--task", StringComparison.OrdinalIgnoreCase));
        if (taskArgIndex >= 0)
        {
            var taskName = taskArgIndex + 1 < args.Length ? args[taskArgIndex + 1] : string.Empty;
            return RunHeadlessTask(taskName);
        }

        using var mutex = new Mutex(true, MutexName, out bool createdNew);
        if (!createdNew) return 0;

        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);

        var session = new AppSession();
        if (args.Any(a => a.Equals("--demo", StringComparison.OrdinalIgnoreCase)) && session.Manifest is null)
        {
            session.LoadDemo();
        }

        bool startMinimized = args.Any(a => a.Equals("--tray", StringComparison.OrdinalIgnoreCase));
        using var mainForm = new MainForm(session, startMinimized);
        Application.Run(mainForm);
        return 0;
    }

    private static int RunHeadlessTask(string taskName)
    {
        var baseRoot = AppPaths.DataRoot;
        var logPath = Path.Combine(baseRoot, "logs", "task.log");
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(logPath)!);
            var registryStore = new WorkspaceRegistryStore(baseRoot);
            var registry = registryStore.Load();
            if (registry.Items.Count == 0 && File.Exists(Path.Combine(baseRoot, "cluster", "manifest.json")))
            {
                registry.Items.Add(new WorkspaceInfo { Id = "legacy", Folder = string.Empty });
                registry.ActiveId = "legacy";
            }
            if (registry.Items.Count == 0)
            {
                File.AppendAllText(logPath, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] task {taskName}: 尚未初始化，跳过。{Environment.NewLine}");
                return 2;
            }

            int worst = 0;
            int processed = 0;
            foreach (var info in registry.Items)
            {
                var root = WorkspaceRegistryStore.ResolveRoot(baseRoot, info);
                var store = new ClusterStore(root);
                if (!store.Exists) continue;
                AppPaths.SetActiveRoot(root);
                var manifest = store.Load();
                if (manifest is null)
                {
                    File.AppendAllText(logPath, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] task {taskName} [{info.Id}]: 配置文件无法解析，已保留原文件，跳过本次任务。{Environment.NewLine}");
                    worst = Math.Max(worst, 2);
                    continue;
                }
                if (manifest.IsDemo)
                {
                    File.AppendAllText(logPath, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] task {taskName} [{manifest.ShareName}]: 演示配置不执行后台任务。{Environment.NewLine}");
                    continue;
                }
                processed++;
                var master = ManifestService.GetMaster(manifest);
                switch (taskName.ToLowerInvariant())
                {
                    case "sync":
                    {
                        var links = SymbolicLinkService.ApplyAll(manifest);
                        // 只更新本机节点的映射状态；其他电脑的状态不能由本机凭清单伪报为已同步。
                        var localNode = manifest.Nodes.FirstOrDefault(n => !string.IsNullOrWhiteSpace(n.HostName)
                            && n.HostName.Equals(Environment.MachineName, StringComparison.OrdinalIgnoreCase));
                        int failed = links.Count(l => !l.Success);
                        if (localNode is not null) localNode.PendingMappings = failed;
                        if (master is not null)
                            ManifestService.AddLog(manifest, master, "刷新入口映射", localNode?.DisplayName ?? manifest.ShareName,
                                failed == 0 ? "成功" : (links.Count > 0 && failed < links.Count ? "部分成功" : "失败"),
                                $"{links.Count(l => l.Success)}/{links.Count}" + (failed > 0 ? "；本机部分入口未更新，请查看检查与修复" : string.Empty));
                        store.Save(manifest);
                        if (failed != 0) worst = Math.Max(worst, 1);
                        break;
                    }
                    case "backup":
                    {
                        var result = BackupService.RunBackupAsync(manifest, store, master).GetAwaiter().GetResult();
                        File.AppendAllText(logPath, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] backup [{manifest.ShareName}]: {result.Message}{Environment.NewLine}");
                        if (!result.Success) worst = Math.Max(worst, 1);
                        break;
                    }
                    case "audit-archive":
                    {
                        var archiveRoot = string.IsNullOrWhiteSpace(manifest.Settings.AuditArchivePath) ? AppPaths.AuditArchiveRoot : manifest.Settings.AuditArchivePath;
                        Directory.CreateDirectory(archiveRoot);
                        var path = Path.Combine(archiveRoot, $"audit-{DateTime.Now:yyyyMMdd-HHmmss}.csv");
                        AuditQueryService.ExportCsvToFile(manifest.AuditEvents, path);
                        break;
                    }
                    case "check":
                    {
                        var checks = HealthCheckService.Evaluate(manifest);
                        store.Save(manifest);
                        File.AppendAllText(logPath, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] check [{manifest.ShareName}]: " + string.Join("；", checks.Select(c => $"{c.Title}:{c.Severity}")) + Environment.NewLine);
                        if (checks.Any(c => c.Severity == CheckSeverity.Error)) worst = Math.Max(worst, 1);
                        break;
                    }
                    case "cleanup":
                    {
                        MigrationExecutor.ReleaseExpiredAsync(manifest, store).GetAwaiter().GetResult();
                        break;
                    }
                    default:
                        File.AppendAllText(logPath, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] unknown task: {taskName}{Environment.NewLine}");
                        return 2;
                }
            }
            if (processed == 0)
            {
                File.AppendAllText(logPath, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] task {taskName}: 没有可处理的有效共享。{Environment.NewLine}");
                return worst == 0 ? 2 : worst;
            }
            return worst;
        }
        catch (Exception ex)
        {
            try { File.AppendAllText(logPath, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] task {taskName} error: {ex.Message}{Environment.NewLine}"); } catch { }
            return 1;
        }
        finally
        {
            AppPaths.SetActiveRoot(null);
        }
    }
}