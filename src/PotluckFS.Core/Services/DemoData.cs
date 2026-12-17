using PotluckFS.Core.Models;

namespace PotluckFS.Core.Services;

public static class DemoData
{
    public static ClusterManifest Create(string dataRoot, bool seedFiles = true)
    {
        var now = DateTimeOffset.Now;
        var todayTwoAm = now.Date.AddHours(2);
        if (todayTwoAm > now) todayTwoAm = todayTwoAm.AddDays(-1);
        var yesterdayTwoAm = todayTwoAm.AddDays(-1);

        var manifest = new ClusterManifest
        {
            IsDemo = true,
            ShareName = "共享资料",
            MasterNodeId = "pc-a",
            LocalEntryPath = Path.Combine(dataRoot, "entry", "共享资料"),
            CreatedAt = now.AddDays(-38),
            Settings = new ClusterSettings
            {
                TrayAutoStart = false,
                TrayPromptDismissed = false,
                AuditConfigured = true,
                EnableReadAudit = false,
                AuditArchiveEnabled = true,
                AuditRetentionDays = 45,
                AuditArchivePath = Path.Combine(dataRoot, "audit-archive"),
                KeepSource24HoursDefault = false
            },
            Backup = new BackupSettings
            {
                Enabled = true,
                TargetPath = Path.Combine(dataRoot, "backups"),
                FrequencyHours = 24,
                BackupTimeHour = 2,
                RetentionDays = 14,
                SpaceCapGb = 300,
                LastSuccessAt = todayTwoAm,
                LastRunStatus = "成功",
                LastError = string.Empty,
                SkippedAtInit = false
            }
        };

        manifest.Nodes = new List<NodeInfo>
        {
            new() { Id = "pc-a", DisplayName = "pc-a（主节点）", HostName = "pc-a", OwnerMemberId = "m-alice", IsOnline = true, LastSeenAt = now, StorageRoot = Path.Combine(dataRoot, "nodes", "pc-a"), UsedBytes = 68L * 1024 * 1024 * 1024, TotalBytes = 512L * 1024 * 1024 * 1024, PendingMappings = 0, AuditConfigured = true, SyncTaskOk = true, BackupTaskOk = true, CredentialsComplete = true, OsVersion = "Windows 11" },
            new() { Id = "pc-b", DisplayName = "pc-b", HostName = "pc-b", OwnerMemberId = "m-bob", IsOnline = true, LastSeenAt = now.AddMinutes(-2), StorageRoot = Path.Combine(dataRoot, "nodes", "pc-b"), UsedBytes = 204L * 1024 * 1024 * 1024, TotalBytes = 512L * 1024 * 1024 * 1024, PendingMappings = 0, AuditConfigured = false, SyncTaskOk = true, BackupTaskOk = true, CredentialsComplete = true, OsVersion = "Windows 11" },
            new() { Id = "pc-c", DisplayName = "pc-c", HostName = "pc-c", OwnerMemberId = "m-carol", IsOnline = false, LastSeenAt = now.AddHours(-4), StorageRoot = Path.Combine(dataRoot, "nodes", "pc-c"), UsedBytes = 20L * 1024 * 1024 * 1024, TotalBytes = 256L * 1024 * 1024 * 1024, PendingMappings = 2, AuditConfigured = true, SyncTaskOk = true, BackupTaskOk = true, CredentialsComplete = false, OsVersion = "Windows 10" },
            new() { Id = "pc-d", DisplayName = "pc-d", HostName = "pc-d", OwnerMemberId = "m-dave", IsOnline = true, LastSeenAt = now.AddMinutes(-5), StorageRoot = Path.Combine(dataRoot, "nodes", "pc-d"), UsedBytes = 36L * 1024 * 1024 * 1024, TotalBytes = 512L * 1024 * 1024 * 1024, PendingMappings = 0, AuditConfigured = true, SyncTaskOk = true, BackupTaskOk = true, CredentialsComplete = true, OsVersion = "Windows 11" }
        };

        manifest.Members = new List<Member>
        {
            new() { Id = "m-alice", DisplayName = "alice", WindowsAccount = "pc-a\\pfs_alice", Role = MemberRole.Master, IsActive = true, JoinedAt = now.AddDays(-38), CredentialsComplete = true, NodeIds = new() { "pc-a" } },
            new() { Id = "m-bob", DisplayName = "bob", WindowsAccount = "pc-b\\pfs_bob", Role = MemberRole.DeputyAdmin, IsActive = true, JoinedAt = now.AddDays(-30), CredentialsComplete = true, NodeIds = new() { "pc-b" } },
            new() { Id = "m-carol", DisplayName = "carol", WindowsAccount = "pc-c\\pfs_carol", Role = MemberRole.Member, IsActive = true, JoinedAt = now.AddDays(-20), CredentialsComplete = false, NodeIds = new() { "pc-c" } },
            new() { Id = "m-dave", DisplayName = "dave", WindowsAccount = "pc-d\\pfs_dave", Role = MemberRole.Member, IsActive = true, JoinedAt = now.AddDays(-12), CredentialsComplete = true, NodeIds = new() { "pc-d" } }
        };

        manifest.Units = new List<StorageUnit>
        {
            new() { Id = "u-photos", LogicalPath = "2026项目/示范项目/现场照片", OwnerNodeId = "pc-b", SizeBytes = 200L * 1024 * 1024 * 1024, FileCount = 12568, Generation = 3, LastBackupAt = todayTwoAm, UnbackedUpChanges = 0 },
            new() { Id = "u-reports", LogicalPath = "2026项目/示范项目/检测报告", OwnerNodeId = "pc-a", SizeBytes = 12L * 1024 * 1024 * 1024, FileCount = 86, Generation = 2, LastBackupAt = yesterdayTwoAm, UnbackedUpChanges = 3 },
            new() { Id = "u-standards", LogicalPath = "标准规范", OwnerNodeId = "pc-a", SizeBytes = 30L * 1024 * 1024 * 1024, FileCount = 210, Generation = 1, LastBackupAt = null, UnbackedUpChanges = 0 },
            new() { Id = "u-templates", LogicalPath = "公共模板", OwnerNodeId = "pc-d", SizeBytes = 5L * 1024 * 1024 * 1024, FileCount = 320, Generation = 1, LastBackupAt = todayTwoAm, UnbackedUpChanges = 0 },
            new() { Id = "u-archive", LogicalPath = "历史归档", OwnerNodeId = "pc-c", SizeBytes = 20L * 1024 * 1024 * 1024, FileCount = 1450, Generation = 1, LastBackupAt = yesterdayTwoAm, UnbackedUpChanges = 2 }
        };

        manifest.Permissions = new List<FolderPermission>
        {
            NewPermission("u-photos", ("m-alice", AccessLevel.Manage), ("m-bob", AccessLevel.Manage), ("m-carol", AccessLevel.Edit), ("m-dave", AccessLevel.ReadOnly)),
            NewPermission("u-reports", ("m-alice", AccessLevel.Manage), ("m-bob", AccessLevel.Edit), ("m-carol", AccessLevel.ReadOnly), ("m-dave", AccessLevel.Deny)),
            NewPermission("u-standards", ("m-alice", AccessLevel.Manage), ("m-bob", AccessLevel.Edit), ("m-carol", AccessLevel.ReadOnly), ("m-dave", AccessLevel.ReadOnly)),
            NewPermission("u-templates", ("m-alice", AccessLevel.Manage), ("m-bob", AccessLevel.Edit), ("m-carol", AccessLevel.Edit), ("m-dave", AccessLevel.Edit)),
            NewPermission("u-archive", ("m-alice", AccessLevel.Manage), ("m-bob", AccessLevel.Edit), ("m-carol", AccessLevel.ReadOnly), ("m-dave", AccessLevel.Deny))
        };

        manifest.Migrations = new List<MigrationRecord>
        {
            new() { Id = "mig-001", UnitId = "u-photos", LogicalPath = "2026项目/示范项目/现场照片", FromNodeId = "pc-a", ToNodeId = "pc-b", SizeBytes = 200L * 1024 * 1024 * 1024, FullVerify = true, RetainHours = 0, State = MigrationState.Completed, StartedAt = now.AddDays(-9).AddMinutes(-22), CompletedAt = now.AddDays(-9), Actor = "alice", Message = "完整校验通过，已释放原空间", CopiedFiles = 12568, CopiedBytes = 200L * 1024 * 1024 * 1024 },
            new() { Id = "mig-002", UnitId = "u-templates", LogicalPath = "公共模板", FromNodeId = "pc-a", ToNodeId = "pc-d", SizeBytes = 5L * 1024 * 1024 * 1024, FullVerify = true, RetainHours = 24, State = MigrationState.Completed, StartedAt = now.AddDays(-3).AddMinutes(-16), CompletedAt = now.AddDays(-3), ReleaseAt = now.AddDays(-2), Actor = "bob", Message = "完整校验通过，已保留 24 小时后释放", CopiedFiles = 320, CopiedBytes = 5L * 1024 * 1024 * 1024 },
            new() { Id = "mig-003", UnitId = "u-reports", LogicalPath = "2026项目/示范项目/检测报告", FromNodeId = "pc-a", ToNodeId = "pc-c", SizeBytes = 12L * 1024 * 1024 * 1024, FullVerify = true, RetainHours = 0, State = MigrationState.Failed, StartedAt = now.AddDays(-1).AddHours(-2), CompletedAt = now.AddDays(-1).AddHours(-2).AddMinutes(4), Actor = "bob", Message = "预检失败：目标电脑 pc-c 离线", CopiedFiles = 0, CopiedBytes = 0 }
        };

        manifest.AuditEvents = BuildAuditEvents(now);
        manifest.JoinRequests = new List<JoinRequest>
        {
            new() { Id = "join-001", DisplayName = "erin", NodeName = "pc-e", WindowsAccount = "pc-e\\pfs_erin", RequestedAt = now.AddHours(-3), InviteCode = "INV-8K2P", Status = "待处理" }
        };

        manifest.ManagementLog = new List<ManagementLogEntry>
        {
            Entry(manifest, now.AddDays(-9), "m-alice", "alice", "迁移文件夹", "2026项目/示范项目/现场照片", "成功", "pc-a → pc-b，完整校验"),
            Entry(manifest, now.AddDays(-3), "m-bob", "bob", "迁移文件夹", "公共模板", "成功", "pc-a → pc-d，保留 24 小时后释放"),
            Entry(manifest, now.AddHours(-3), "m-alice", "alice", "调整权限", "2026项目/示范项目/检测报告", "成功", "dave: 只读 → 禁止")
        };

        if (seedFiles)
        {
            SeedFiles(manifest);
        }

        return manifest;
    }

    private static FolderPermission NewPermission(string unitId, params (string Member, AccessLevel Access)[] entries)
    {
        var permission = new FolderPermission { UnitId = unitId };
        foreach (var (member, access) in entries)
        {
            permission.Entries.Add(new PermissionEntry { MemberId = member, Access = access });
        }
        return permission;
    }

    private static ManagementLogEntry Entry(ClusterManifest manifest, DateTimeOffset time, string actorId, string actorName, string action, string target, string result, string detail)
    {
        var entry = new ManagementLogEntry
        {
            Id = manifest.NextManagementLogId++,
            Timestamp = time,
            ActorId = actorId,
            ActorName = actorName,
            Action = action,
            Target = target,
            Result = result,
            Detail = detail
        };
        return entry;
    }

    private static List<AuditEvent> BuildAuditEvents(DateTimeOffset now)
    {
        var list = new List<AuditEvent>
        {
            NewAudit(1, now.Date.AddHours(8).AddMinutes(32), "m-alice", "alice", "pc-a", 4663, "新建", "2026项目/示范项目/检测报告/检测报告.docx", "确定", false, "WINWORD.EXE", "0x2A11", "0x2", "WriteData"),
            NewAudit(2, now.Date.AddHours(9).AddMinutes(15), "m-bob", "bob", "pc-b", 4663, "修改", "2026项目/示范项目/现场照片/示例照片-01.jpg", "确定", false, "explorer.exe", "0x2B07", "0x2", "WriteData"),
            NewAudit(3, now.Date.AddHours(11).AddMinutes(35), "m-dave", "dave", "pc-d", 4660, "删除", "2026项目/示范项目/检测报告/原始记录.xlsx", "确定", false, "explorer.exe", "0x3C02", "0x10000", "DELETE"),
            NewAudit(4, now.Date.AddHours(14).AddMinutes(26), "m-alice", "alice", "pc-a", 4663, "重命名", "2026项目/示范项目/检测报告/检测报告终版.docx", "疑似", false, "explorer.exe", "0x2A11", "0x2", "WriteData / Rename"),
            NewAudit(5, now.Date.AddHours(14).AddMinutes(27), "m-alice", "alice", "pc-a", 4663, "重命名", "2026项目/示范项目/检测报告/检测报告.docx", "疑似", false, "explorer.exe", "0x2A11", "0x2", "Delete / Rename"),
            NewAudit(6, now.Date.AddDays(-1).AddHours(16).AddMinutes(40), "m-carol", "carol", "pc-c", 5145, "访问", "2026项目/示范项目/现场照片", "确定", true, "explorer.exe", "0x1F45", "0x1", "ReadData"),
            NewAudit(7, now.Date.AddDays(-1).AddHours(16).AddMinutes(12), "m-bob", "bob", "pc-b", 4670, "改权限", "2026项目/示范项目/现场照片", "确定", false, "PotluckFS.exe", "0x2B07", "0x40000", "PermissionsChanged"),
            NewAudit(8, now.Date.AddHours(-2).AddMinutes(-12), "m-carol", "carol", "pc-c", 4663, "写入失败", "2026项目/示范项目/检测报告/检测报告.docx", "无法确定", false, "WINWORD.EXE", "0x1F45", "0x2", "AccessDenied")
        };
        return list;
    }

    private static AuditEvent NewAudit(long id, DateTimeOffset ts, string memberId, string name, string node, int eventId, string op, string path, string confidence, bool isRead, string process, string logon, string ip, string mask)
    {
        return new AuditEvent
        {
            Id = id,
            Timestamp = ts,
            MemberId = memberId,
            MemberName = name,
            Account = $"{node}\\pfs_{name}",
            NodeId = node,
            EventId = eventId,
            Operation = op,
            Path = path,
            Confidence = confidence,
            IsRead = isRead,
            ProcessName = process,
            LogonId = logon,
            SourceIp = ip,
            AccessMask = mask,
            RawXml = $"<Event><System><EventID>{eventId}</EventID><Computer>{node}</Computer></System><EventData><Data Name=\"SubjectUserName\">pfs_{name}</Data><Data Name=\"ObjectName\">\\\\{node}\\共享资料\\{path}</Data></EventData></Event>",
            Note = confidence == "疑似" ? "由同一登录会话内相邻的写入与重命名事件整理得出，原始日志未记录重命名目标，需结合原始事件核对。" : null
        };
    }

    private static void SeedFiles(ClusterManifest manifest)
    {
        try
        {
            AppPaths.EnsureBaseDirectories();
            Directory.CreateDirectory(manifest.LocalEntryPath!);
            foreach (var node in manifest.Nodes) Directory.CreateDirectory(node.StorageRoot);

            foreach (var unit in manifest.Units)
            {
                var node = manifest.Nodes.FirstOrDefault(n => n.Id == unit.OwnerNodeId);
                if (node is null) continue;
                var unitDir = Path.Combine(node.StorageRoot, unit.Id);
                Directory.CreateDirectory(unitDir);
                Directory.CreateDirectory(Path.Combine(unitDir, "子目录"));

                var sample = Path.Combine(unitDir, "示例文件.txt");
                File.WriteAllText(sample, $"PotluckFS 演示文件\n目录：{unit.LogicalPath}\n存放：{node.Id}\n这是一个本地演示文件，可以安全修改或删除。\n");
                File.WriteAllText(Path.Combine(unitDir, "子目录", "说明.txt"), "演示用子目录文件。\n");
            }

            if (!string.IsNullOrWhiteSpace(manifest.Backup.TargetPath) && manifest.Backup.Enabled)
            {
                foreach (var unit in manifest.Units.Where(u => u.LastBackupAt is not null && u.Protection == ProtectionStatus.Protected))
                {
                    var node = manifest.Nodes.FirstOrDefault(n => n.Id == unit.OwnerNodeId);
                    if (node is null) continue;
                    var unitDir = Path.Combine(node.StorageRoot, unit.Id);
                    if (!Directory.Exists(unitDir)) continue;
                    var stamp = unit.LastBackupAt!.Value.ToString("yyyyMMdd-HHmmss");
                    var dest = Path.Combine(manifest.Backup.TargetPath, stamp, unit.Id);
                    Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                    CopySmallDirectory(unitDir, dest);
                }
            }
        }
        catch
        {
            // Demo file seeding is best-effort; manifest still works without files.
        }
    }

    private static void CopySmallDirectory(string source, string destination)
    {
        Directory.CreateDirectory(destination);
        foreach (var file in Directory.EnumerateFiles(source))
            File.Copy(file, Path.Combine(destination, Path.GetFileName(file)), true);
        foreach (var dir in Directory.EnumerateDirectories(source))
            CopySmallDirectory(dir, Path.Combine(destination, Path.GetFileName(dir)));
    }
}