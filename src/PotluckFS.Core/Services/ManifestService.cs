using System.Text.Json;
using PotluckFS.Core.Models;

namespace PotluckFS.Core.Services;

public enum ManagementAction
{
    RenameShare,
    ManageDeputies,
    InviteMember,
    EditPermissions,
    Migrate,
    ConfigureBackup,
    Restore,
    ViewAudit,
    ExportAudit,
    ConfigureAudit,
    Repair,
    ExportImportConfig,
    RemoveNode,
    ApproveJoin,
    BackupNow
}

public static class ManifestService
{
    public const int MaxDeputyAdmins = 2;

    public static bool CanPerform(Member? actor, ManagementAction action)
    {
        if (actor is null || !actor.IsActive) return false;
        if (actor.Role == MemberRole.Master) return true;
        if (actor.Role != MemberRole.DeputyAdmin) return false;

        return action is ManagementAction.InviteMember
            or ManagementAction.EditPermissions
            or ManagementAction.Migrate
            or ManagementAction.ConfigureBackup
            or ManagementAction.BackupNow
            or ManagementAction.Restore
            or ManagementAction.ViewAudit
            or ManagementAction.ExportAudit
            or ManagementAction.Repair
            or ManagementAction.ApproveJoin;
    }

    public static int CountActiveDeputies(ClusterManifest manifest) =>
        manifest.Members.Count(m => m.IsActive && m.Role == MemberRole.DeputyAdmin);

    public static Member? GetActiveMember(ClusterManifest manifest, string? memberId) =>
        manifest.Members.FirstOrDefault(m => m.Id == memberId && m.IsActive);

    public static Member AddMember(ClusterManifest manifest, string displayName, string windowsAccount, MemberRole role, Member actor,
        bool credentialsComplete = false)
    {
        if (!CanPerform(actor, role == MemberRole.DeputyAdmin ? ManagementAction.ManageDeputies : ManagementAction.InviteMember))
            throw new InvalidOperationException("当前角色无权添加该成员。");
        if (role == MemberRole.Master) throw new InvalidOperationException("不能通过添加成员创建第二个主用户。");
        if (string.IsNullOrWhiteSpace(displayName)) throw new InvalidOperationException("显示名不能为空。");
        displayName = displayName.Trim();
        if (manifest.Members.Any(m => m.IsActive && m.DisplayName.Equals(displayName, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException("已存在同名成员，请换一个显示名。");
        if (role == MemberRole.DeputyAdmin && CountActiveDeputies(manifest) >= MaxDeputyAdmins)
            throw new InvalidOperationException("副管理员最多 2 名，请先取消一名现有副管理员。");

        var id = "m-" + Guid.NewGuid().ToString("N")[..8];
        var member = new Member
        {
            Id = id,
            DisplayName = displayName,
            WindowsAccount = string.IsNullOrWhiteSpace(windowsAccount) ? $"pfs_{displayName.ToLowerInvariant()}" : windowsAccount.Trim(),
            Role = role,
            IsActive = true,
            JoinedAt = DateTimeOffset.Now,
            CredentialsComplete = credentialsComplete,
            NodeIds = new List<string>()
        };
        manifest.Members.Add(member);
        AddLog(manifest, actor, "添加成员", displayName, "成功", $"角色：{Formatting.Role(role)}");
        AddAuditForManagement(manifest, actor, $"添加成员 {displayName}");
        return member;
    }

    public static void SetRole(ClusterManifest manifest, string memberId, MemberRole role, Member actor)
    {
        if (actor.Role != MemberRole.Master || !actor.IsActive)
            throw new InvalidOperationException("只有主用户可以任命或取消副管理员。");
        if (role == MemberRole.Master) throw new InvalidOperationException("不能设置第二个主用户。");
        var member = manifest.Members.FirstOrDefault(m => m.Id == memberId)
                     ?? throw new InvalidOperationException("成员不存在。");
        if (member.Role == MemberRole.Master) throw new InvalidOperationException("不能更改主用户的角色。");
        if (member.Role == role) return;
        if (role == MemberRole.DeputyAdmin && member.IsActive && CountActiveDeputies(manifest) >= MaxDeputyAdmins)
            throw new InvalidOperationException("副管理员最多 2 名，请先取消一名现有副管理员。");

        var old = member.Role;
        member.Role = role;
        AddLog(manifest, actor, "调整角色", member.DisplayName, "成功", $"{Formatting.Role(old)} → {Formatting.Role(role)}");
        AddAuditForManagement(manifest, actor, $"调整 {member.DisplayName} 角色");
    }

    public static void SetMemberActive(ClusterManifest manifest, string memberId, bool active, Member actor)
    {
        if (!CanPerform(actor, ManagementAction.InviteMember)) throw new InvalidOperationException("当前角色无权管理成员。");
        var member = manifest.Members.FirstOrDefault(m => m.Id == memberId) ?? throw new InvalidOperationException("成员不存在。");
        if (member.Role == MemberRole.Master) throw new InvalidOperationException("不能停用主用户。");
        if (!active && member.IsActive && member.Role == MemberRole.DeputyAdmin)
        {
            // deactivating a deputy frees its slot; allowed for master only
            if (actor.Role != MemberRole.Master && actor.Id != member.Id)
                throw new InvalidOperationException("只有主用户可以停用副管理员。");
        }
        member.IsActive = active;
        AddLog(manifest, actor, active ? "启用成员" : "停用成员", member.DisplayName, "成功", string.Empty);
    }

    public static void RemoveMember(ClusterManifest manifest, string memberId, Member actor)
    {
        if (actor.Role != MemberRole.Master) throw new InvalidOperationException("只有主用户可以移除成员。");
        var member = manifest.Members.FirstOrDefault(m => m.Id == memberId) ?? throw new InvalidOperationException("成员不存在。");
        if (member.Role == MemberRole.Master) throw new InvalidOperationException("不能移除主用户。");
        member.IsActive = false;
        foreach (var permission in manifest.Permissions) permission.Entries.RemoveAll(e => e.MemberId == memberId);
        AddLog(manifest, actor, "移除成员", member.DisplayName, "成功", "已删除该成员的文件夹权限");
    }

    public static void SetPermission(ClusterManifest manifest, string unitId, string memberId, AccessLevel access, Member actor)
    {
        if (!CanPerform(actor, ManagementAction.EditPermissions)) throw new InvalidOperationException("当前角色无权修改文件夹权限。");
        var unit = manifest.Units.FirstOrDefault(u => u.Id == unitId) ?? throw new InvalidOperationException("文件夹不存在。");
        var contact = manifest.Members.FirstOrDefault(m => m.Id == memberId) ?? throw new InvalidOperationException("成员不存在。");
        var permission = manifest.Permissions.FirstOrDefault(p => p.UnitId == unitId);
        if (permission is null)
        {
            permission = new FolderPermission { UnitId = unitId };
            manifest.Permissions.Add(permission);
        }
        var old = permission.GetAccess(memberId);
        if (old == access) return;
        permission.SetAccess(memberId, access);
        AddLog(manifest, actor, "调整权限", $"{unit.LogicalPath} / {contact.DisplayName}", "成功", $"{Formatting.Access(old)} → {Formatting.Access(access)}");
    }

    public static List<PermissionChange> PreviewPermissions(ClusterManifest manifest, string unitId, IReadOnlyDictionary<string, AccessLevel> desired)
    {
        var unit = manifest.Units.FirstOrDefault(u => u.Id == unitId) ?? throw new InvalidOperationException("文件夹不存在。");
        var permission = manifest.Permissions.FirstOrDefault(p => p.UnitId == unitId);
        var result = new List<PermissionChange>();
        foreach (var member in manifest.Members.Where(m => m.IsActive))
        {
            if (!desired.TryGetValue(member.Id, out var newAccess)) continue;
            var oldAccess = permission?.GetAccess(member.Id) ?? AccessLevel.Deny;
            if (oldAccess == newAccess) continue;
            result.Add(new PermissionChange
            {
                UnitId = unitId,
                LogicalPath = unit.LogicalPath,
                MemberName = member.DisplayName,
                NodeId = unit.OwnerNodeId,
                OldAccess = oldAccess,
                NewAccess = newAccess
            });
        }
        return result;
    }

    public static void ApplyPermissionChanges(ClusterManifest manifest, string unitId, IReadOnlyDictionary<string, AccessLevel> desired, Member actor)
    {
        if (!CanPerform(actor, ManagementAction.EditPermissions)) throw new InvalidOperationException("当前角色无权修改文件夹权限。");
        var unit = manifest.Units.FirstOrDefault(u => u.Id == unitId) ?? throw new InvalidOperationException("文件夹不存在。");
        var permission = manifest.Permissions.FirstOrDefault(p => p.UnitId == unitId);
        if (permission is null)
        {
            permission = new FolderPermission { UnitId = unitId };
            manifest.Permissions.Add(permission);
        }
        var changes = PreviewPermissions(manifest, unitId, desired);
        foreach (var change in changes)
        {
            var member = manifest.Members.First(m => m.DisplayName == change.MemberName);
            permission.SetAccess(member.Id, change.NewAccess);
        }
        if (changes.Count > 0)
        {
            AddLog(manifest, actor, "应用权限变更", unit.LogicalPath, "成功", string.Join("；", changes.Select(c => $"{c.MemberName}: {Formatting.Access(c.OldAccess)}→{Formatting.Access(c.NewAccess)}")));
        }
    }

    public static MigrationRecord BeginMigration(ClusterManifest manifest, string unitId, string toNodeId, bool fullVerify, int retainHours, Member actor)
    {
        if (!CanPerform(actor, ManagementAction.Migrate)) throw new InvalidOperationException("当前角色无权迁移文件夹。");
        var unit = manifest.Units.FirstOrDefault(u => u.Id == unitId) ?? throw new InvalidOperationException("文件夹不存在。");
        if (unit.OwnerNodeId == toNodeId) throw new InvalidOperationException("目标电脑就是当前存放电脑。");
        var target = manifest.Nodes.FirstOrDefault(n => n.Id == toNodeId) ?? throw new InvalidOperationException("目标电脑不存在。");
        if (!target.IsOnline) throw new InvalidOperationException($"目标电脑 {target.Id} 当前离线，不能作为迁移目标。");
        if (retainHours is not (0 or 24)) throw new InvalidOperationException("保留时间只支持立即释放或 24 小时。");
        if (retainHours == 24 && !actor.IsActive) throw new InvalidOperationException("当前账号不可用。");

        var record = new MigrationRecord
        {
            Id = "mig-" + Guid.NewGuid().ToString("N")[..8],
            UnitId = unit.Id,
            LogicalPath = unit.LogicalPath,
            FromNodeId = unit.OwnerNodeId,
            ToNodeId = toNodeId,
            SizeBytes = unit.SizeBytes,
            FullVerify = fullVerify,
            RetainHours = retainHours,
            State = MigrationState.Draft,
            StartedAt = DateTimeOffset.Now,
            Actor = actor.DisplayName
        };
        manifest.Migrations.Add(record);
        AddLog(manifest, actor, "发起迁移", unit.LogicalPath, "进行中", $"{record.FromNodeId} → {record.ToNodeId}，{(retainHours == 0 ? "立即释放" : "保留 24 小时")}");
        return record;
    }

    public static void RollbackMigration(ClusterManifest manifest, string recordId, string reason, Member actor)
    {
        if (!CanPerform(actor, ManagementAction.Migrate)) throw new InvalidOperationException("当前角色无权执行回滚。");
        var record = manifest.Migrations.FirstOrDefault(m => m.Id == recordId) ?? throw new InvalidOperationException("迁移记录不存在。");
        if (record.State is MigrationState.Completed or MigrationState.RolledBack)
            throw new InvalidOperationException("该迁移已结束，不能回滚。");
        record.State = MigrationState.RolledBack;
        record.CompletedAt = DateTimeOffset.Now;
        record.Message = reason;
        AddLog(manifest, actor, "回滚迁移", record.LogicalPath, "成功", reason);
    }

    public static void MarkAwaitingRelease(ClusterManifest manifest, MigrationRecord record, DateTimeOffset releaseAt)
    {
        record.State = MigrationState.AwaitingRelease;
        record.ReleaseAt = releaseAt;
        record.Message = "数据已校验并切换访问路径；源数据保留 24 小时，可回滚或立即释放。";
    }

    public static void FinishRelease(ClusterManifest manifest, MigrationRecord record, Member actor, bool manual)
    {
        record.State = MigrationState.Completed;
        record.CompletedAt = DateTimeOffset.Now;
        record.Message = manual ? "已手动释放原电脑空间。" : "保留期结束，已自动释放原电脑空间。";
        AddLog(manifest, actor, "释放源空间", record.LogicalPath, "成功", manual ? "手动立即释放" : "到期自动释放");
    }

    public static void CommitUnitOwner(ClusterManifest manifest, StorageUnit unit, NodeInfo targetNode, NodeInfo? sourceNode)
    {
        var oldOwner = unit.OwnerNodeId;
        var oldUsed = unit.SizeBytes;
        unit.OwnerNodeId = targetNode.Id;
        unit.Generation++;
        if (sourceNode is not null) sourceNode.UsedBytes = Math.Max(0, sourceNode.UsedBytes - oldUsed);
        targetNode.UsedBytes += oldUsed;
        foreach (var node in manifest.Nodes.Where(n => n.IsOnline))
        {
            node.PendingMappings = Math.Max(node.PendingMappings, 1);
        }
        foreach (var record in manifest.Migrations.Where(m => m.UnitId == unit.Id && m.ToNodeId == targetNode.Id && m.State == MigrationState.Switching))
        {
            record.State = MigrationState.VerifyingAccess;
        }
        _ = oldOwner;
    }

    public static StorageUnit AddStorageUnit(ClusterManifest manifest, string logicalPath, string ownerNodeId, long sizeBytes, int fileCount, Member actor)
    {
        if (!CanPerform(actor, ManagementAction.Migrate)) throw new InvalidOperationException("当前角色无权新增存储单元。");
        logicalPath = logicalPath.Trim().Trim('/').Replace('\\', '/');
        if (string.IsNullOrWhiteSpace(logicalPath)) throw new InvalidOperationException("目录路径不能为空。");
        if (manifest.Units.Any(u => u.LogicalPath.Equals(logicalPath, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException("该目录已登记为存储单元。");
        if (manifest.Nodes.All(n => n.Id != ownerNodeId)) throw new InvalidOperationException("存放电脑不存在。");
        var unit = new StorageUnit
        {
            Id = "u-" + Guid.NewGuid().ToString("N")[..8],
            LogicalPath = logicalPath,
            OwnerNodeId = ownerNodeId,
            SizeBytes = sizeBytes,
            FileCount = fileCount,
            Generation = 1
        };
        manifest.Units.Add(unit);
        manifest.Permissions.Add(new FolderPermission
        {
            UnitId = unit.Id,
            Entries = manifest.Members.Where(m => m.IsActive).Select(m => new PermissionEntry
            {
                MemberId = m.Id,
                Access = m.Role == MemberRole.Master ? AccessLevel.Manage : AccessLevel.ReadOnly
            }).ToList()
        });
        AddLog(manifest, actor, "登记存储单元", logicalPath, "成功", $"存放于 {ownerNodeId}");
        return unit;
    }

    public static CheckResult? ApplyFix(ClusterManifest manifest, string checkKey, Member actor)
    {
        if (!CanPerform(actor, ManagementAction.Repair)) throw new InvalidOperationException("当前角色无权执行修复。");
        switch (checkKey)
        {
            case "mapping":
                foreach (var node in manifest.Nodes) node.PendingMappings = 0;
                AddLog(manifest, actor, "修复目录映射", "全部在线节点", "成功", "已重新同步符号链接");
                break;
            case "audit":
                foreach (var node in manifest.Nodes.Where(n => n.IsOnline)) node.AuditConfigured = true;
                manifest.Settings.AuditConfigured = true;
                AddLog(manifest, actor, "修复审计配置", "在线存放节点", "成功", "已重建 SACL 与审核策略");
                break;
            case "tasks":
                foreach (var node in manifest.Nodes.Where(n => n.IsOnline))
                {
                    node.SyncTaskOk = true;
                    node.BackupTaskOk = true;
                }
                AddLog(manifest, actor, "修复计划任务", "在线节点", "成功", "已重新注册同步与备份任务");
                break;
            case "credentials":
                foreach (var member in manifest.Members.Where(m => m.IsActive)) member.CredentialsComplete = true;
                foreach (var node in manifest.Nodes) node.CredentialsComplete = true;
                AddLog(manifest, actor, "补齐凭据配置", "成员账号", "成功", "标记凭据映射完成");
                break;
            default:
                return null;
        }
        var checks = HealthCheckService.Evaluate(manifest);
        manifest.LastChecks = checks;
        return checks.FirstOrDefault(c => c.Key == checkKey);
    }

    public static void AddAuditEvent(ClusterManifest manifest, AuditEvent evt)
    {
        if (evt.Id <= 0) evt.Id = manifest.NextAuditId++;
        else manifest.NextAuditId = Math.Max(manifest.NextAuditId, evt.Id + 1);
        manifest.AuditEvents.Add(evt);
    }

    private static void AddAuditForManagement(ClusterManifest manifest, Member actor, string operation)
    {
        AddAuditEvent(manifest, new AuditEvent
        {
            Timestamp = DateTimeOffset.Now,
            MemberId = actor.Id,
            MemberName = actor.DisplayName,
            Account = actor.WindowsAccount,
            NodeId = manifest.MasterNodeId,
            EventId = 4670,
            Operation = "管理操作",
            Path = operation,
            Confidence = "确定",
            ProcessName = "PotluckFS.exe",
            SourceIp = "-",
            AccessMask = "管理",
            Note = "由 PotluckFS 管理操作日志记录。"
        });
    }

    public static ManagementLogEntry AddLog(ClusterManifest manifest, Member? actor, string action, string target, string result, string detail)
    {
        var entry = new ManagementLogEntry
        {
            Id = manifest.NextManagementLogId++,
            Timestamp = DateTimeOffset.Now,
            ActorId = actor?.Id ?? "system",
            ActorName = actor?.DisplayName ?? "system",
            Action = action,
            Target = target,
            Result = result,
            Detail = detail
        };
        manifest.ManagementLog.Add(entry);
        return entry;
    }

    public static ClusterManifest CreateInitialManifest(string shareName, string localEntryPath, string nodeName, string masterDisplayName, string windowsAccount, string? storageRoot = null)
    {
        if (string.IsNullOrWhiteSpace(shareName)) throw new InvalidOperationException("共享名称不能为空。");
        if (string.IsNullOrWhiteSpace(nodeName)) throw new InvalidOperationException("电脑名称不能为空。");
        if (string.IsNullOrWhiteSpace(masterDisplayName)) throw new InvalidOperationException("主用户显示名不能为空。");
        shareName = shareName.Trim();
        if (shareName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || shareName.Contains('\\') || shareName.Contains('/'))
            throw new InvalidOperationException("共享名称不能包含 \\ / : * ? \" < > | 等字符。");

        var nodeId = nodeName.Trim().ToLowerInvariant();
        if (nodeId.Length > 24) nodeId = nodeId[..24];
        var memberId = "m-" + Guid.NewGuid().ToString("N")[..8];
        var dataRoot = AppPaths.DataRoot;
        var manifest = new ClusterManifest
        {
            ShareName = shareName,
            MasterNodeId = nodeId,
            LocalEntryPath = localEntryPath,
            IsDemo = false,
            Nodes = new List<NodeInfo>
            {
                new()
                {
                    Id = nodeId,
                    DisplayName = nodeId + "（主节点）",
                    HostName = Environment.MachineName.ToLowerInvariant(),
                    OwnerMemberId = memberId,
                    IsOnline = true,
                    LastSeenAt = DateTimeOffset.Now,
                    StorageRoot = storageRoot ?? Path.Combine(dataRoot, "nodes", nodeId),
                    UsedBytes = 0,
                    TotalBytes = GetDriveTotalBytes(localEntryPath),
                    AuditConfigured = true,
                    SyncTaskOk = true,
                    BackupTaskOk = true,
                    CredentialsComplete = true,
                    OsVersion = Environment.OSVersion.VersionString
                }
            },
            Members = new List<Member>
            {
                new()
                {
                    Id = memberId,
                    DisplayName = masterDisplayName.Trim(),
                    WindowsAccount = string.IsNullOrWhiteSpace(windowsAccount) ? $"{Environment.MachineName.ToLowerInvariant()}\\{masterDisplayName.Trim()}" : windowsAccount.Trim(),
                    Role = MemberRole.Master,
                    IsActive = true,
                    CredentialsComplete = true,
                    NodeIds = new List<string> { nodeId }
                }
            },
            Settings = new ClusterSettings
            {
                TrayAutoStart = false,
                TrayPromptDismissed = false,
                AuditConfigured = true,
                AuditArchiveEnabled = true,
                AuditRetentionDays = 45,
                AuditArchivePath = Path.Combine(dataRoot, "audit-archive"),
                KeepSource24HoursDefault = false
            },
            Backup = new BackupSettings
            {
                Enabled = false,
                TargetPath = Path.Combine(dataRoot, "backups"),
                FrequencyHours = 24,
                BackupTimeHour = 2,
                RetentionDays = 14,
                SpaceCapGb = 300,
                LastRunStatus = "未配置",
                SkippedAtInit = true
            }
        };
        manifest.LocalEntryPath = string.IsNullOrWhiteSpace(localEntryPath) ? Path.Combine(dataRoot, "entry", shareName) : localEntryPath;
        return manifest;
    }

    private static long GetDriveTotalBytes(string path)
    {
        try
        {
            var root = Path.GetPathRoot(Path.GetFullPath(path));
            if (!string.IsNullOrEmpty(root))
            {
                var drive = new DriveInfo(root);
                if (drive.IsReady) return drive.TotalSize;
            }
        }
        catch { }
        return 512L * 1024 * 1024 * 1024;
    }

    public static void ExportConfig(ClusterManifest manifest, string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        File.WriteAllText(path, ClusterStore.Serialize(manifest));
    }

    public static ClusterManifest ImportConfig(string path)
    {
        if (!File.Exists(path)) throw new InvalidOperationException("配置文件不存在。");
        ClusterManifest? manifest;
        try
        {
            manifest = ClusterStore.Deserialize(File.ReadAllText(path));
        }
        catch (JsonException)
        {
            throw new InvalidOperationException("配置文件格式不正确。");
        }
        if (manifest is null) throw new InvalidOperationException("无法读取配置文件。");
        if (manifest.Members.Count == 0 || manifest.Nodes.Count == 0)
            throw new InvalidOperationException("配置文件缺少成员或电脑信息。");
        if (manifest.Members.Count(m => m.IsActive && m.Role == MemberRole.Master) != 1)
            throw new InvalidOperationException("配置文件必须包含且仅包含一名主用户。");
        return manifest;
    }

    public static Member? GetMaster(ClusterManifest manifest) =>
        manifest.Members.FirstOrDefault(m => m.IsActive && m.Role == MemberRole.Master);

    public static NodeInfo? GetNode(ClusterManifest manifest, string? nodeId) =>
        manifest.Nodes.FirstOrDefault(n => n.Id == nodeId);
}