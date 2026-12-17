using PotluckFS.Core.Models;

namespace PotluckFS.Core.Services;

/// <summary>
/// 加入配置包：由主用户端导出，包含成员、节点、存储单元与共享名等加入所需信息，
/// 不包含操作日志、审核事件、迁移历史，也不包含任何密码。
/// </summary>
public static class JoinPackageService
{
    public static string Export(ClusterManifest manifest)
    {
        var clone = ClusterStore.Deserialize(ClusterStore.Serialize(manifest))
                    ?? throw new InvalidOperationException("无法生成加入配置包。");
        clone.AuditEvents.Clear();
        clone.ManagementLog.Clear();
        clone.Migrations.Clear();
        clone.JoinRequests.Clear();
        clone.LastChecks.Clear();
        clone.LocalEntryPath = string.Empty;
        clone.Settings.AuditArchivePath = string.Empty;
        clone.Settings.DiscoveryEnabled = false;
        clone.Settings.JoinCode = string.Empty;
        clone.IsDemo = false;
        clone.Backup.TargetPath = string.Empty;
        clone.Backup.LastSuccessAt = null;
        clone.Backup.LastRunStatus = string.Empty;
        clone.Backup.LastError = string.Empty;
        foreach (var node in clone.Nodes)
        {
            // 本机路径对其他电脑无意义；跨机只使用 HostName + 共享名。
            node.StorageRoot = string.Empty;
            node.IsOnline = false;
            node.LastSeenAt = default;
            node.LastPresenceAt = null;
        }
        return ClusterStore.Serialize(clone);
    }

    public static List<string> DescribeMissingShares(ClusterManifest manifest)
    {
        var missing = new List<string>();
        foreach (var unit in manifest.Units)
        {
            var node = manifest.Nodes.FirstOrDefault(n => n.Id == unit.OwnerNodeId);
            if (node is null)
                missing.Add($"{unit.LogicalPath}：找不到存放电脑 {unit.OwnerNodeId}");
            else if (!AppPaths.IsLocalNode(node) && string.IsNullOrWhiteSpace(unit.ShareName))
                missing.Add($"{unit.LogicalPath}：{node.DisplayName} 尚未发布共享");
        }
        return missing;
    }
}