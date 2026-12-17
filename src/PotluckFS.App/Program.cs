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
        var logPath = Path.Combine(AppPaths.LogsRoot, "task.log");
        try
        {
            Directory.CreateDirectory(AppPaths.LogsRoot);
            var store = new ClusterStore();
            var manifest = store.Load();
            if (manifest is null)
            {
                var reason = File.Exists(store.ManifestPath) ? "配置文件无法解析，已保留原文件，跳过本次任务" : "尚未初始化，跳过";
                File.AppendAllText(logPath, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] task {taskName}: {reason}。{Environment.NewLine}");
                return 2;
            }
            if (manifest.IsDemo)
            {
                File.AppendAllText(logPath, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] task {taskName}: 演示配置不执行后台任务。{Environment.NewLine}");
                return 2;
            }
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
                        ManifestService.AddLog(manifest, master, "同步目录映射", localNode?.DisplayName ?? manifest.ShareName,
                            failed == 0 ? "成功" : (links.Count > 0 && failed < links.Count ? "部分成功" : "失败"),
                            $"{links.Count(l => l.Success)}/{links.Count}" + (failed > 0 ? "；本机部分入口未更新，请查看检查与修复" : string.Empty));
                    store.Save(manifest);
                    return failed == 0 ? 0 : 1;
                }
                case "backup":
                {
                    var result = BackupService.RunBackupAsync(manifest, store, master).GetAwaiter().GetResult();
                    File.AppendAllText(logPath, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] backup: {result.Message}{Environment.NewLine}");
                    return result.Success ? 0 : 1;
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
                    File.AppendAllText(logPath, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] check: " + string.Join("；", checks.Select(c => $"{c.Title}:{c.Severity}")) + Environment.NewLine);
                    return checks.Any(c => c.Severity == CheckSeverity.Error) ? 1 : 0;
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
            return 0;
        }
        catch (Exception ex)
        {
            try { File.AppendAllText(logPath, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] task {taskName} error: {ex.Message}{Environment.NewLine}"); } catch { }
            return 1;
        }
    }
}