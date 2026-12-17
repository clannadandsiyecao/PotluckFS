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
                File.AppendAllText(logPath, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] task {taskName}: 尚未初始化，跳过。{Environment.NewLine}");
                return 2;
            }
            var master = ManifestService.GetMaster(manifest);
            switch (taskName.ToLowerInvariant())
            {
                case "sync":
                {
                    var links = SymbolicLinkService.ApplyAll(manifest);
                    foreach (var node in manifest.Nodes.Where(n => n.IsOnline)) node.PendingMappings = 0;
                    if (master is not null)
                        ManifestService.AddLog(manifest, master, "同步目录映射", manifest.ShareName, "成功", $"{links.Count(l => l.Success)}/{links.Count}");
                    store.Save(manifest);
                    break;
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