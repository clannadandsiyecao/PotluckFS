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

    /// <summary>
    /// 修复旧版“批准加入申请”留下的不一致状态：旧版会把新成员节点写成离线、待映射 1、凭据待补齐，
    /// 但新成员当时已在线提交申请，且主用户电脑并不能代为刷新对方电脑的入口映射。
    /// 只处理符合该旧签名的远端节点，不碰其他正常离线节点。
    /// </summary>
    public static bool NormalizeLegacyApprovalState(ClusterManifest manifest)
    {
        bool changed = false;
        foreach (var node in manifest.Nodes)
        {
            if (AppPaths.IsLocalNode(node)) { node.IsOnline = true; continue; }
            if (node.LastPresenceAt is null && !node.IsOnline && node.PendingMappings == 1 && !node.CredentialsComplete
                && !string.IsNullOrWhiteSpace(node.OwnerMemberId))
            {
                node.IsOnline = true;
                node.LastSeenAt = DateTimeOffset.Now;
                node.PendingMappings = 0;
                node.CredentialsComplete = true;
                changed = true;
                var member = manifest.Members.FirstOrDefault(m => m.Id == node.OwnerMemberId);
                if (member is not null && !string.IsNullOrWhiteSpace(member.WindowsAccount) && !member.CredentialsComplete)
                {
                    member.CredentialsComplete = true;
                    changed = true;
                }
            }
        }
        // 旧版批准申请时没有给新成员写任何文件夹权限，导致批准后实际仍无权访问。
        // 对已绑定成员电脑、但在全部文件夹中都没有任何权限条目的非主成员，补默认只读权限。
        foreach (var member in manifest.Members.Where(m => m.IsActive && m.Role != MemberRole.Master && !string.IsNullOrWhiteSpace(m.WindowsAccount)))
        {
            var hasAnyEntry = manifest.Permissions.Any(p => p.Entries.Any(e => e.MemberId == member.Id));
            if (hasAnyEntry) continue;
            var boundToNode = manifest.Nodes.Any(n => string.Equals(n.OwnerMemberId, member.Id, StringComparison.OrdinalIgnoreCase))
                              || member.NodeIds.Count > 0;
            if (!boundToNode) continue;
            foreach (var unit in manifest.Units)
            {
                var permission = manifest.Permissions.FirstOrDefault(p => p.UnitId == unit.Id);
                if (permission is null)
                {
                    permission = new FolderPermission { UnitId = unit.Id };
                    manifest.Permissions.Add(permission);
                }
                permission.SetAccess(member.Id, AccessLevel.ReadOnly);
                changed = true;
                manifest.Settings.SharePermissionsDirty = true;
            }
        }
        return changed;
    }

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
        if (manifest.Migrations.Any(x => x.UnitId == unitId && x.State is MigrationState.Draft or MigrationState.Preflight or MigrationState.Locking or MigrationState.Copying or MigrationState.Verifying))
            throw new InvalidOperationException("该文件夹已有进行中的复制任务，请等待完成或查看历史记录。");
        if (retainHours is not (0 or 24)) throw new InvalidOperationException("保留时间只支持立即释放或 24 小时。");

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
        AddLog(manifest, actor, "发起复制校验", unit.LogicalPath, "进行中", $"{record.FromNodeId} → {record.ToNodeId}（仅复制校验，不切换、不删除）");
        return record;
    }

    public static void RollbackMigration(ClusterManifest manifest, string recordId, string reason, Member actor)
    {
        if (!CanPerform(actor, ManagementAction.Migrate)) throw new InvalidOperationException("当前角色无权执行回滚。");
        var record = manifest.Migrations.FirstOrDefault(m => m.Id == recordId) ?? throw new InvalidOperationException("迁移记录不存在。");
        if (record.State is MigrationState.Completed or MigrationState.RolledBack)
            throw new InvalidOperationException("该任务已结束，不能回滚。");
        // 复制校验模式从未切换原映射，因此没有需要回滚的映射，也不能伪报“已回滚”。
        throw new InvalidOperationException("当前版本只做复制校验，不切换映射，因此无需回滚；原路径与源数据保持不变。");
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

    /// <summary>主用户清理共享文件夹：只从共享清单移除登记与权限记录，不删除、不移动实际文件夹内容。</summary>
    public static StorageUnit RemoveStorageUnit(ClusterManifest manifest, string unitId, Member actor)
    {
        if (actor.Role != MemberRole.Master || !actor.IsActive)
            throw new InvalidOperationException("只有主用户可以清理共享文件夹。");
        var unit = manifest.Units.FirstOrDefault(u => u.Id == unitId)
            ?? throw new InvalidOperationException("找不到要清理的共享文件夹。");
        manifest.Units.Remove(unit);
        manifest.Permissions.RemoveAll(p => p.UnitId == unit.Id);
        foreach (var node in manifest.Nodes)
            node.UsedBytes = manifest.Units.Where(u => u.OwnerNodeId == node.Id).Sum(u => u.SizeBytes);
        manifest.Revision++;
        manifest.UpdatedAt = DateTimeOffset.Now;
        return unit;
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
        if (checkKey is "mapping" or "audit" or "tasks" or "credentials")
        {
            // 安全检查项只能通过真实的系统操作（重建映射、重建 SACL、注册计划任务等）并重新探测后改变状态；
            // 这里禁止在配置里直接把布尔值改成正常，避免“假修复”。
            throw new InvalidOperationException("该修复需要执行真实系统操作并重新检测，不能在配置中直接改为正常。请使用桌面端的修复流程。");
        }
        return null;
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
        var dataRoot = AppPaths.ActiveRoot;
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
                    TotalBytes = GetDriveTotalBytes(storageRoot ?? localEntryPath),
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