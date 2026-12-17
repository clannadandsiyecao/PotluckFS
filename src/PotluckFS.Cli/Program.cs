using PotluckFS.Core.Services;
using PotluckFS.Core.Models;
using PotluckFS.Windows;

namespace PotluckFS.Cli;

public static class Program
{
    public static async Task<int> Main(string[] args)
    {
        Console.OutputEncoding = System.Text.Encoding.UTF8;
        var command = args.Length == 0 ? "help" : args[0].ToLowerInvariant();
        var store = new ClusterStore();
        try
        {
            switch (command)
            {
                case "status":
                {
                    var m = store.Load();
                    if (m is null) { Console.WriteLine("尚未初始化或没有 manifest。运行 `demo` 可在本地数据目录创建演示数据。"); return 2; }
                    Console.WriteLine($"PotluckFS 集群：{m.ShareName}（revision {m.Revision}）");
                    Console.WriteLine($"主节点：{m.MasterNodeId}；成员 {m.Members.Count(x => x.IsActive)}（副管理员 {ManifestService.CountActiveDeputies(m)}）；存储单元 {m.Units.Count}");
                    foreach (var node in m.Nodes)
                        Console.WriteLine($"  {(node.IsOnline ? "●" : "○")} {node.Id} 已用 {Formatting.Bytes(node.UsedBytes)} / {Formatting.Bytes(node.TotalBytes)}");
                    Console.WriteLine($"备份：{(m.Backup.Enabled ? "已启用" : "未配置")}，最近成功 {Formatting.FullTime(m.Backup.LastSuccessAt)}");
                    return 0;
                }
                case "demo":
                {
                    var demo = DemoData.Create(AppPaths.DataRoot);
                    store.Save(demo, bumpRevision: false);
                    var links = SymbolicLinkService.ApplyAll(demo);
                    Console.WriteLine($"演示数据已创建：{store.ManifestPath}");
                    Console.WriteLine($"本地入口：{demo.LocalEntryPath}");
                    Console.WriteLine($"符号链接成功 {links.Count(l => l.Success)} / {links.Count}；失败示例：{links.FirstOrDefault(l => !l.Success)?.Message ?? "无"}");
                    return 0;
                }
                case "sync":
                {
                    var m = Require(store);
                    var member = ManifestService.GetMaster(m);
                    var links = SymbolicLinkService.ApplyAll(m);
                    int failed = links.Count(l => !l.Success);
                    var localNode = m.Nodes.FirstOrDefault(n => !string.IsNullOrWhiteSpace(n.HostName)
                        && n.HostName.Equals(Environment.MachineName, StringComparison.OrdinalIgnoreCase));
                    if (localNode is not null) localNode.PendingMappings = failed;
                    ManifestService.AddLog(m, member, "同步目录映射", localNode?.DisplayName ?? m.ShareName,
                        failed == 0 ? "成功" : (links.Count > 0 && failed < links.Count ? "部分成功" : "失败"),
                        $"{links.Count(l => l.Success)}/{links.Count}");
                    store.Save(m);
                    Console.WriteLine($"同步完成：符号链接 {links.Count(l => l.Success)}/{links.Count}。");
                    foreach (var fail in links.Where(l => !l.Success))
                        Console.WriteLine($"  未更新：{fail.LinkPath} — {fail.Message}");
                    return failed == 0 ? 0 : 1;
                }
                case "check":
                {
                    var m = Require(store);
                    var checks = HealthCheckService.Evaluate(m);
                    store.Save(m);
                    foreach (var c in checks)
                        Console.WriteLine($"{SeverityIcon(c.Severity)} {c.Title}：{c.Detail}");
                    return checks.Any(c => c.Severity == CheckSeverity.Error) ? 1 : 0;
                }
                case "backup":
                {
                    var m = Require(store);
                    var actor = ManifestService.GetMaster(m);
                    var result = await BackupService.RunBackupAsync(m, store, actor, new Progress<string>(Console.WriteLine));
                    Console.WriteLine(result.Message);
                    return result.Success ? 0 : 1;
                }
                case "audit-archive":
                {
                    var m = Require(store);
                    var archiveRoot = string.IsNullOrWhiteSpace(m.Settings.AuditArchivePath) ? AppPaths.AuditArchiveRoot : m.Settings.AuditArchivePath;
                    Directory.CreateDirectory(archiveRoot);
                    var path = Path.Combine(archiveRoot, $"audit-{DateTime.Now:yyyyMMdd-HHmmss}.csv");
                    AuditQueryService.ExportCsvToFile(m.AuditEvents, path);
                    Console.WriteLine($"已归档 {m.AuditEvents.Count} 条操作记录：{path}");
                    return 0;
                }
                case "cleanup":
                {
                    var m = Require(store);
                    int released = await MigrationExecutor.ReleaseExpiredAsync(m, store);
                    Console.WriteLine($"当前版本已停用源空间自动释放，本次删除 0 项（返回 {released}），源文件保持不变。");
                    return 0;
                }
                case "export-config":
                {
                    var m = Require(store);
                    var path = args.Length > 1 ? args[1] : Path.Combine(AppPaths.ConfigExportsRoot, $"potluckfs-config-{DateTime.Now:yyyyMMdd-HHmmss}.json");
                    ManifestService.ExportConfig(m, path);
                    Console.WriteLine("配置已导出：" + path);
                    return 0;
                }
                case "import-config":
                {
                    if (args.Length < 2) { Console.WriteLine("用法：import-config <配置文件路径>"); return 2; }
                    var imported = ManifestService.ImportConfig(args[1]);
                    store.Save(imported, bumpRevision: false);
                    Console.WriteLine($"配置已导入：{imported.Members.Count} 名成员、{imported.Units.Count} 个存储单元。不覆盖任何现有文件。");
                    return 0;
                }
                default:
                    PrintHelp();
                    return 0;
            }
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine("错误：" + ex.Message);
            return 1;
        }
    }

    private static ClusterManifest Require(ClusterStore store) =>
        store.Load() ?? throw new InvalidOperationException("尚未初始化。请先运行 `demo` 或从图形界面创建共享。");

    private static string SeverityIcon(CheckSeverity s) => s switch
    {
        CheckSeverity.Ok => "✓",
        CheckSeverity.Warning => "!",
        _ => "✕"
    };

    private static void PrintHelp()
    {
        Console.WriteLine("PotluckFS 命令行工具");
        Console.WriteLine("  status                    查看集群概况");
        Console.WriteLine("  demo                      创建本地演示数据");
        Console.WriteLine("  sync                      同步本地目录符号链接");
        Console.WriteLine("  check                     执行检查");
        Console.WriteLine("  backup                    立即执行备份");
        Console.WriteLine("  audit-archive             导出操作记录 CSV 归档");
        Console.WriteLine("  cleanup                   检查到期释放（当前版本已停用自动删除，不会删除任何源文件）");
        Console.WriteLine("  export-config [path]      导出配置");
        Console.WriteLine("  import-config <path>      导入配置（不覆盖现有文件）");
    }
}