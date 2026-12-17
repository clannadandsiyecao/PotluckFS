using System.Text.Json.Serialization;

namespace PotluckFS.Core.Models;

public enum MemberRole
{
    Master,
    DeputyAdmin,
    Member
}

public enum AccessLevel
{
    Deny,
    ReadOnly,
    Edit,
    Manage
}

public enum ProtectionStatus
{
    Protected,
    Stale,
    Unprotected
}

public enum MigrationState
{
    Draft,
    Preflight,
    Locking,
    Copying,
    Verifying,
    Copied,
    Configuring,
    Switching,
    VerifyingAccess,
    AwaitingRelease,
    Completed,
    Failed,
    RollingBack,
    RolledBack
}

public enum CheckSeverity
{
    Ok,
    Warning,
    Error
}

public sealed class ClusterManifest
{
    public int SchemaVersion { get; set; } = 2;
    public string ClusterId { get; set; } = Guid.NewGuid().ToString("N");
    public int Revision { get; set; } = 1;
    public string ShareName { get; set; } = "共享资料";
    public string MasterNodeId { get; set; } = "pc-a";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.Now;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.Now;
    public bool IsDemo { get; set; }
    public string? LocalEntryPath { get; set; }
    /// <summary>最近一次在本机刷新统一访问入口映射（符号链接/目录联接）的时间；不代表文件内容复制或跨机配置同步。</summary>
    public DateTimeOffset? LastMappingSyncAt { get; set; }
    public List<NodeInfo> Nodes { get; set; } = new();
    public List<Member> Members { get; set; } = new();
    public List<StorageUnit> Units { get; set; } = new();
    public List<FolderPermission> Permissions { get; set; } = new();
    public List<MigrationRecord> Migrations { get; set; } = new();
    public List<AuditEvent> AuditEvents { get; set; } = new();
    public List<ManagementLogEntry> ManagementLog { get; set; } = new();
    public List<JoinRequest> JoinRequests { get; set; } = new();
    public BackupSettings Backup { get; set; } = new();
    public ClusterSettings Settings { get; set; } = new();
    public List<CheckResult> LastChecks { get; set; } = new();
    public long NextAuditId { get; set; } = 1;
    public long NextManagementLogId { get; set; } = 1;
}

public sealed class NodeInfo
{
    public string Id { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public string HostName { get; set; } = string.Empty;
    public string OwnerMemberId { get; set; } = string.Empty;
    public bool IsOnline { get; set; } = true;
    public DateTimeOffset LastSeenAt { get; set; } = DateTimeOffset.Now;
    /// <summary>最近一次通过局域网在线心跳收到的探测时间；为空表示旧版清单尚未启用实时在线检测。</summary>
    public DateTimeOffset? LastPresenceAt { get; set; }
    /// <summary>本机存储根目录（仅本机节点有意义，跨机读取时改用节点共享名）。</summary>
    public string StorageRoot { get; set; } = string.Empty;
    /// <summary>本机发布的存储根 SMB 共享名；其他电脑复制到本机时通过 \\Host\StorageShareName 访问。</summary>
    public string StorageShareName { get; set; } = string.Empty;
    public long UsedBytes { get; set; }
    public long TotalBytes { get; set; } = 512L * 1024 * 1024 * 1024;
    public int PendingMappings { get; set; }
    public bool AuditConfigured { get; set; } = true;
    public bool SyncTaskOk { get; set; } = true;
    public bool BackupTaskOk { get; set; } = true;
    public bool CredentialsComplete { get; set; } = true;
    public string OsVersion { get; set; } = "Windows 11";
    public long FreeBytes => Math.Max(0, TotalBytes - UsedBytes);
}

public sealed class Member
{
    public string Id { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public string WindowsAccount { get; set; } = string.Empty;
    public MemberRole Role { get; set; } = MemberRole.Member;
    public bool IsActive { get; set; } = true;
    public DateTimeOffset JoinedAt { get; set; } = DateTimeOffset.Now;
    public bool CredentialsComplete { get; set; } = true;
    public List<string> NodeIds { get; set; } = new();
}

public sealed class StorageUnit
{
    public string Id { get; set; } = string.Empty;
    public string LogicalPath { get; set; } = string.Empty;
    public string OwnerNodeId { get; set; } = "pc-a";
    /// <summary>可选：该存储单元直接对应的真实文件夹路径；为空时使用节点存储根下的 unit.Id 子目录。</summary>
    public string PhysicalPath { get; set; } = string.Empty;
    /// <summary>在存放电脑上发布该文件夹的 SMB 共享名；其他电脑通过 \\HostName\ShareName 访问同一份文件。</summary>
    public string ShareName { get; set; } = string.Empty;
    public long SizeBytes { get; set; }
    public int FileCount { get; set; }
    public int Generation { get; set; } = 1;
    public DateTimeOffset? LastBackupAt { get; set; }
    public int UnbackedUpChanges { get; set; }
    public ProtectionStatus Protection => UnbackedUpChanges > 0
        ? (LastBackupAt is null ? ProtectionStatus.Unprotected : ProtectionStatus.Stale)
        : (LastBackupAt is null ? ProtectionStatus.Unprotected : ProtectionStatus.Protected);
    public string Name => LogicalPath.Split('/').Last();
}

public sealed class FolderPermission
{
    public string UnitId { get; set; } = string.Empty;
    public List<PermissionEntry> Entries { get; set; } = new();

    public AccessLevel GetAccess(string memberId) =>
        Entries.FirstOrDefault(e => e.MemberId == memberId)?.Access ?? AccessLevel.Deny;

    public void SetAccess(string memberId, AccessLevel access)
    {
        var existing = Entries.FirstOrDefault(e => e.MemberId == memberId);
        if (existing is null) Entries.Add(new PermissionEntry { MemberId = memberId, Access = access });
        else existing.Access = access;
    }
}

public sealed class PermissionEntry
{
    public string MemberId { get; set; } = string.Empty;
    public AccessLevel Access { get; set; } = AccessLevel.ReadOnly;
}

public sealed class PermissionChange
{
    public string UnitId { get; set; } = string.Empty;
    public string LogicalPath { get; set; } = string.Empty;
    public string MemberName { get; set; } = string.Empty;
    public string NodeId { get; set; } = string.Empty;
    public AccessLevel OldAccess { get; set; }
    public AccessLevel NewAccess { get; set; }
}

public sealed class MigrationRecord
{
    public string Id { get; set; } = string.Empty;
    public string UnitId { get; set; } = string.Empty;
    public string LogicalPath { get; set; } = string.Empty;
    public string FromNodeId { get; set; } = string.Empty;
    public string ToNodeId { get; set; } = string.Empty;
    /// <summary>迁移开始时源单元所在的实际路径，用于人工核对；当前版本不会自动删除源。</summary>
    public string SourcePath { get; set; } = string.Empty;
    /// <summary>仅复制校验时保留的目标副本位置。</summary>
    public string TargetPath { get; set; } = string.Empty;
    public long SizeBytes { get; set; }
    public bool FullVerify { get; set; } = true;
    public int RetainHours { get; set; }
    public MigrationState State { get; set; } = MigrationState.Draft;
    public DateTimeOffset StartedAt { get; set; } = DateTimeOffset.Now;
    public DateTimeOffset? CompletedAt { get; set; }
    public DateTimeOffset? ReleaseAt { get; set; }
    public string Actor { get; set; } = string.Empty;
    public string Message { get; set; } = string.Empty;
    public string? LogPath { get; set; }
    public int CopiedFiles { get; set; }
    public long CopiedBytes { get; set; }
}

public sealed class AuditEvent
{
    public long Id { get; set; }
    public DateTimeOffset Timestamp { get; set; } = DateTimeOffset.Now;
    public string MemberId { get; set; } = string.Empty;
    public string MemberName { get; set; } = string.Empty;
    public string Account { get; set; } = string.Empty;
    public string NodeId { get; set; } = string.Empty;
    public int EventId { get; set; } = 4663;
    public string Operation { get; set; } = string.Empty;
    public string Path { get; set; } = string.Empty;
    public string Confidence { get; set; } = "确定";
    public bool IsRead { get; set; }
    public string ProcessName { get; set; } = "explorer.exe";
    public string LogonId { get; set; } = "0x0";
    public string SourceIp { get; set; } = "-";
    public string AccessMask { get; set; } = string.Empty;
    public string? RawXml { get; set; }
    public string? Note { get; set; }
}

public sealed class ManagementLogEntry
{
    public long Id { get; set; }
    public DateTimeOffset Timestamp { get; set; } = DateTimeOffset.Now;
    public string ActorId { get; set; } = string.Empty;
    public string ActorName { get; set; } = string.Empty;
    public string Action { get; set; } = string.Empty;
    public string Target { get; set; } = string.Empty;
    public string Result { get; set; } = "成功";
    public string Detail { get; set; } = string.Empty;
}

public sealed class BackupSettings
{
    public bool Enabled { get; set; } = true;
    public string TargetPath { get; set; } = string.Empty;
    public int FrequencyHours { get; set; } = 24;
    public int BackupTimeHour { get; set; } = 2;
    public int RetentionDays { get; set; } = 14;
    public int SpaceCapGb { get; set; } = 300;
    public DateTimeOffset? LastSuccessAt { get; set; }
    public string LastRunStatus { get; set; } = "尚未运行";
    public string LastError { get; set; } = string.Empty;
    public bool SkippedAtInit { get; set; }
}

public sealed class ClusterSettings
{
    public bool TrayAutoStart { get; set; }
    public bool TrayPromptDismissed { get; set; }
    public bool AuditConfigured { get; set; } = true;
    public bool EnableReadAudit { get; set; }
    public bool AuditArchiveEnabled { get; set; } = true;
    public int AuditRetentionDays { get; set; } = 45;
    public int AuditArchiveHour { get; set; } = 1;
    public bool KeepSource24HoursDefault { get; set; }
    public string AuditArchivePath { get; set; } = string.Empty;
    public bool DiscoveryEnabled { get; set; }
    public string JoinCode { get; set; } = string.Empty;
    /// <summary>用户选择忽略的检查项 Key（如 backup、audit、tasks），可在检查与修复页恢复。</summary>
    public List<string> IgnoredCheckKeys { get; set; } = new();
    /// <summary>成员权限已改动但尚未成功应用到本机 Windows SMB 共享 / NTFS ACL。</summary>
    public bool SharePermissionsDirty { get; set; }
}

public sealed class CheckResult
{
    public string Key { get; set; } = string.Empty;
    public string Category { get; set; } = string.Empty;
    public CheckSeverity Severity { get; set; } = CheckSeverity.Ok;
    public string Title { get; set; } = string.Empty;
    public string Detail { get; set; } = string.Empty;
    public bool Fixable { get; set; }
    public string FixAction { get; set; } = string.Empty;
    public string Suggestion { get; set; } = string.Empty;
    public DateTimeOffset CheckedAt { get; set; } = DateTimeOffset.Now;
    public bool Ignored { get; set; }
}

public sealed class JoinRequest
{
    public string Id { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public string NodeName { get; set; } = string.Empty;
    public string WindowsAccount { get; set; } = string.Empty;
    public DateTimeOffset RequestedAt { get; set; } = DateTimeOffset.Now;
    public string InviteCode { get; set; } = string.Empty;
    public string Status { get; set; } = "待处理";
    public DateTimeOffset? ProcessedAt { get; set; }
    public string MemberId { get; set; } = string.Empty;
}

public sealed class BackupSnapshot
{
    public string Id { get; set; } = string.Empty;
    public string UnitId { get; set; } = string.Empty;
    public string LogicalPath { get; set; } = string.Empty;
    public DateTimeOffset Timestamp { get; set; }
    public string DirectoryPath { get; set; } = string.Empty;
    public long SizeBytes { get; set; }
    public int FileCount { get; set; }
    public bool Verified { get; set; }
}

public sealed class AppState
{
    [JsonIgnore]
    public ClusterManifest? Manifest { get; set; }
    public string? ActiveMemberId { get; set; }
    public DateTimeOffset? LastSyncedAt { get; set; }
    public string DataRoot { get; set; } = string.Empty;
}