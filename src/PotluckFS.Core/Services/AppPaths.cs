using System.Runtime.InteropServices;
using PotluckFS.Core.Models;

namespace PotluckFS.Core.Services;

public static class AppPaths
{
    private static string? _dataRoot;
    private static string? _activeRoot;

    public static string DataRoot
    {
        get
        {
            if (_dataRoot is not null) return _dataRoot;
            _dataRoot = ResolveDataRoot();
            return _dataRoot;
        }
    }

    /// <summary>当前激活共享的独立数据目录；旧版单一共享时等于 DataRoot，新建的并存共享位于 DataRoot\shares\&lt;id&gt;。</summary>
    public static string ActiveRoot => _activeRoot ?? DataRoot;

    /// <summary>切换当前共享的数据根目录，让入口、日志、备份、配置导出等按共享隔离。</summary>
    public static void SetActiveRoot(string? root)
    {
        _activeRoot = string.IsNullOrWhiteSpace(root) ? null : Path.GetFullPath(root);
    }

    public static string WorkspaceRegistryPath => Path.Combine(DataRoot, "workspaces.json");
    public static string ManifestPath => Path.Combine(ActiveRoot, "cluster", "manifest.json");
    public static string LocalStatePath => Path.Combine(ActiveRoot, "local-state.json");
    public static string NodesRoot => Path.Combine(ActiveRoot, "nodes");
    public static string EntryRoot => Path.Combine(ActiveRoot, "entry");
    public static string LogsRoot => Path.Combine(ActiveRoot, "logs");
    public static string BackupRoot => Path.Combine(ActiveRoot, "backups");
    public static string AuditArchiveRoot => Path.Combine(ActiveRoot, "audit-archive");
    public static string ConfigExportsRoot => Path.Combine(ActiveRoot, "config-exports");

    public static bool IsLocalNode(NodeInfo node)
    {
        if (string.IsNullOrWhiteSpace(node.HostName)) return false;
        var machine = Environment.MachineName;
        return node.HostName.Equals(machine, StringComparison.OrdinalIgnoreCase)
               || node.Id.Equals(machine, StringComparison.OrdinalIgnoreCase);
    }

    public static string ResolveNodeRoot(string nodeId, string? configuredRoot = null)
    {
        if (!string.IsNullOrWhiteSpace(configuredRoot)) return configuredRoot;
        return Path.Combine(NodesRoot, nodeId);
    }

    /// <summary>解析节点存储根：本机用本地路径，远端用其发布的 SMB 共享（未发布则明确报错，不伪造本地路径）。</summary>
    public static string ResolveNodeRoot(ClusterManifest manifest, NodeInfo node)
    {
        if (IsLocalNode(node))
            return ResolveNodeRoot(node.Id, node.StorageRoot);
        if (string.IsNullOrWhiteSpace(node.StorageShareName) || string.IsNullOrWhiteSpace(node.HostName))
            throw new InvalidOperationException($"电脑“{node.DisplayName}”（{node.Id}）尚未发布存储共享，其他电脑无法直接读写其存储根目录。请在该电脑上创建/登记共享文件夹或以管理员身份完成共享发布。");
        return $@"\\{node.HostName}\{node.StorageShareName}";
    }

    public static string ResolveUnitPath(NodeInfo node, StorageUnit unit)
    {
        if (IsLocalNode(node))
        {
            if (!string.IsNullOrWhiteSpace(unit.PhysicalPath)) return unit.PhysicalPath;
            return Path.Combine(ResolveNodeRoot(node.Id, node.StorageRoot), unit.Id);
        }
        if (string.IsNullOrWhiteSpace(node.HostName))
            throw new InvalidOperationException($"存放电脑 {node.Id} 缺少主机名，无法跨机访问“{unit.LogicalPath}”。");
        if (string.IsNullOrWhiteSpace(unit.ShareName))
            throw new InvalidOperationException($"文件夹“{unit.LogicalPath}”在电脑 {node.DisplayName} 上尚未发布共享，请在该电脑重新登记/发布该文件夹并同步配置。");
        return $@"\\{node.HostName}\{unit.ShareName}";
    }

    public static string ResolveUnitPath(ClusterManifest manifest, StorageUnit unit, string? nodeId = null)
    {
        var ownerId = string.IsNullOrWhiteSpace(nodeId) ? unit.OwnerNodeId : nodeId;
        var node = manifest.Nodes.FirstOrDefault(n => n.Id == ownerId);
        if (node is null) throw new InvalidOperationException($"找不到文件夹“{unit.LogicalPath}”的存放电脑（{ownerId}）。");
        return ResolveUnitPath(node, unit);
    }

    public static void SetDataRootForTests(string root)
    {
        _dataRoot = root;
        _activeRoot = root;
    }

    public static void EnsureBaseDirectories()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(ManifestPath)!);
        Directory.CreateDirectory(DataRoot);
        Directory.CreateDirectory(NodesRoot);
        Directory.CreateDirectory(EntryRoot);
        Directory.CreateDirectory(LogsRoot);
        Directory.CreateDirectory(BackupRoot);
        Directory.CreateDirectory(AuditArchiveRoot);
        Directory.CreateDirectory(ConfigExportsRoot);
    }

    private static string ResolveDataRoot()
    {
        var env = Environment.GetEnvironmentVariable("POTLUCKFS_DATA_ROOT");
        if (!string.IsNullOrWhiteSpace(env)) return env;

        var candidates = new List<string>();
        var programData = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
        if (!string.IsNullOrWhiteSpace(programData)) candidates.Add(Path.Combine(programData, "PotluckFS"));
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (!string.IsNullOrWhiteSpace(local)) candidates.Add(Path.Combine(local, "PotluckFS"));

        foreach (var candidate in candidates)
        {
            try
            {
                Directory.CreateDirectory(candidate);
                var probe = Path.Combine(candidate, ".write-test");
                File.WriteAllText(probe, "ok");
                File.Delete(probe);
                return candidate;
            }
            catch
            {
                // try next candidate
            }
        }

        return Path.Combine(Path.GetTempPath(), "PotluckFS");
    }
}