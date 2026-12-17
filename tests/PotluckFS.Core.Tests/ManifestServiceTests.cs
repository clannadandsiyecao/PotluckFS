using PotluckFS.Core.Models;
using PotluckFS.Core.Services;
using Xunit;

namespace PotluckFS.Core.Tests;

public class ManifestServiceTests
{
    private static ClusterManifest NewManifest()
    {
        var manifest = DemoData.Create(Path.Combine(Path.GetTempPath(), "potluckfs-tests-" + Guid.NewGuid().ToString("N")[..6]), seedFiles: false);
        return manifest;
    }

    [Fact]
    public void DemoData_HasExpectedRolesAndDeputyLimitState()
    {
        var m = NewManifest();
        Assert.Equal(MemberRole.Master, ManifestService.GetMaster(m)!.Role);
        Assert.Equal(1, ManifestService.CountActiveDeputies(m));
        Assert.Equal(5, m.Units.Count);
        Assert.True(m.AuditEvents.Count >= 5);
    }

    [Fact]
    public void AddDeputy_EnforcesMaximumTwo()
    {
        var m = NewManifest();
        var alice = ManifestService.GetMaster(m)!;
        var carol = m.Members.First(x => x.DisplayName == "carol");
        ManifestService.SetRole(m, carol.Id, MemberRole.DeputyAdmin, alice);
        Assert.Equal(2, ManifestService.CountActiveDeputies(m));

        var dave = m.Members.First(x => x.DisplayName == "dave");
        var ex = Assert.Throws<InvalidOperationException>(() => ManifestService.SetRole(m, dave.Id, MemberRole.DeputyAdmin, alice));
        Assert.Contains("最多 2 名", ex.Message);
    }

    [Fact]
    public void OnlyMaster_CanChangeDeputyRoles()
    {
        var m = NewManifest();
        var bob = m.Members.First(x => x.DisplayName == "bob");
        var carol = m.Members.First(x => x.DisplayName == "carol");
        Assert.Throws<InvalidOperationException>(() => ManifestService.SetRole(m, carol.Id, MemberRole.DeputyAdmin, bob));
        Assert.Equal(MemberRole.Member, carol.Role);
    }

    [Theory]
    [InlineData(ManagementAction.ManageDeputies, false)]
    [InlineData(ManagementAction.ConfigureAudit, false)]
    [InlineData(ManagementAction.RenameShare, false)]
    [InlineData(ManagementAction.ApproveJoin, true)]
    [InlineData(ManagementAction.Migrate, true)]
    [InlineData(ManagementAction.EditPermissions, true)]
    [InlineData(ManagementAction.ExportAudit, true)]
    public void DeputyPermissions_MatchMatrix(ManagementAction action, bool expected)
    {
        var m = NewManifest();
        var bob = m.Members.First(x => x.DisplayName == "bob");
        Assert.Equal(expected, ManifestService.CanPerform(bob, action));
        var carol = m.Members.First(x => x.DisplayName == "carol");
        Assert.False(ManifestService.CanPerform(carol, action));
    }

    [Fact]
    public void PermissionPreview_OnlyListsChangedEntries()
    {
        var m = NewManifest();
        var bob = m.Members.First(x => x.DisplayName == "bob");
        var desired = new Dictionary<string, AccessLevel>
        {
            [m.Members.First(x => x.DisplayName == "alice").Id] = AccessLevel.Manage,
            [bob.Id] = AccessLevel.ReadOnly,
            [m.Members.First(x => x.DisplayName == "carol").Id] = AccessLevel.Edit,
            [m.Members.First(x => x.DisplayName == "dave").Id] = AccessLevel.ReadOnly
        };
        var changes = ManifestService.PreviewPermissions(m, "u-media", desired);
        Assert.Single(changes);
        Assert.Equal("bob", changes[0].MemberName);
        Assert.Equal(AccessLevel.Manage, changes[0].OldAccess);
        Assert.Equal(AccessLevel.ReadOnly, changes[0].NewAccess);

        ManifestService.ApplyPermissionChanges(m, "u-media", desired, ManifestService.GetMaster(m)!);
        Assert.Empty(ManifestService.PreviewPermissions(m, "u-media", desired));
        Assert.Equal(AccessLevel.ReadOnly, m.Permissions.First(p => p.UnitId == "u-media").GetAccess(bob.Id));
    }

    [Fact]
    public void BeginMigration_ValidatesTargetAndRetainHours()
    {
        var m = NewManifest();
        var alice = ManifestService.GetMaster(m)!;
        Assert.Throws<InvalidOperationException>(() => ManifestService.BeginMigration(m, "u-media", "pc-b", true, 0, alice));
        Assert.Throws<InvalidOperationException>(() => ManifestService.BeginMigration(m, "u-media", "pc-c", true, 0, alice));
        Assert.Throws<InvalidOperationException>(() => ManifestService.BeginMigration(m, "u-media", "pc-d", true, 12, alice));
        var record = ManifestService.BeginMigration(m, "u-media", "pc-d", true, 24, alice);
        Assert.Equal(24, record.RetainHours);
        Assert.Equal(MigrationState.Draft, record.State);
    }

    [Fact]
    public void CommitUnitOwner_UpdatesOwnerGenerationAndNodeUsage()
    {
        var m = NewManifest();
        var unit = m.Units.First(u => u.Id == "u-media");
        var source = m.Nodes.First(n => n.Id == "pc-b");
        var target = m.Nodes.First(n => n.Id == "pc-d");
        long oldSourceUsed = source.UsedBytes;
        long oldTargetUsed = target.UsedBytes;
        int gen = unit.Generation;
        ManifestService.CommitUnitOwner(m, unit, target, source);
        Assert.Equal("pc-d", unit.OwnerNodeId);
        Assert.Equal(gen + 1, unit.Generation);
        Assert.Equal(oldSourceUsed - unit.SizeBytes, source.UsedBytes);
        Assert.Equal(oldTargetUsed + unit.SizeBytes, target.UsedBytes);
    }

    [Fact]
    public void HealthCheck_ReportsOfflineAuditAndBackupIssues()
    {
        var m = NewManifest();
        var checks = HealthCheckService.Evaluate(m);
        Assert.Contains(checks, c => c.Key == "network" && c.Severity == CheckSeverity.Warning);
        Assert.Contains(checks, c => c.Key == "audit" && c.Severity == CheckSeverity.Warning);
        Assert.DoesNotContain(checks.Where(c => c.Key == "audit"), HealthCheckService.IsEssential);
        Assert.Contains(checks, c => c.Key == "backup" && c.Severity == CheckSeverity.Warning);
        Assert.DoesNotContain(checks.Where(c => c.Key == "backup"), HealthCheckService.IsEssential);
        Assert.Contains(checks, c => c.Key == "mapping" && c.Severity == CheckSeverity.Warning);
        Assert.Contains(checks, c => c.Key == "offline-units");
    }

    [Fact]
    public void ApplyFix_RequiresRepairPermission_AndNeverFakesState()
    {
        var m = NewManifest();
        var carol = m.Members.First(x => x.DisplayName == "carol");
        var alice = ManifestService.GetMaster(m)!;
        Assert.Throws<InvalidOperationException>(() => ManifestService.ApplyFix(m, "mapping", carol));
        m.Settings.AuditConfigured = false;
        // 修复必须由桌面端执行真实系统操作并重新检测，禁止在配置里直接把布尔值改为正常。
        Assert.Throws<InvalidOperationException>(() => ManifestService.ApplyFix(m, "audit", alice));
        Assert.Throws<InvalidOperationException>(() => ManifestService.ApplyFix(m, "mapping", alice));
        Assert.Throws<InvalidOperationException>(() => ManifestService.ApplyFix(m, "tasks", alice));
        Assert.Contains(m.Nodes, n => !n.AuditConfigured);
        Assert.False(m.Settings.AuditConfigured);
        Assert.Contains(m.Nodes, n => n.PendingMappings > 0);
    }

    [Fact]
    public void AppPaths_LocalUsesPhysicalPath_RemoteUsesUnc_AndRejectsUnpublishedShare()
    {
        var m = NewManifest();
        var localNode = m.Nodes[0];
        localNode.HostName = Environment.MachineName.ToLowerInvariant();
        var localUnit = m.Units.First(u => u.OwnerNodeId == localNode.Id);
        localUnit.PhysicalPath = @"C:\data\local-share";
        Assert.Equal(@"C:\data\local-share", AppPaths.ResolveUnitPath(m, localUnit));

        var remoteNode = m.Nodes.First(n => n.Id != localNode.Id);
        remoteNode.HostName = "other-pc";
        var remoteUnit = m.Units.First(u => u.OwnerNodeId == remoteNode.Id);
        remoteUnit.ShareName = string.Empty;
        var ex = Assert.Throws<InvalidOperationException>(() => AppPaths.ResolveUnitPath(m, remoteUnit));
        Assert.Contains("尚未发布共享", ex.Message);
        remoteUnit.ShareName = "PotluckFS-u-test";
        Assert.Equal(@"\\other-pc\PotluckFS-u-test", AppPaths.ResolveUnitPath(m, remoteUnit));
        Assert.Throws<InvalidOperationException>(() => AppPaths.ResolveNodeRoot(m, remoteNode));
        remoteNode.StorageShareName = "PotluckFS-Node";
        Assert.Equal(@"\\other-pc\PotluckFS-Node", AppPaths.ResolveNodeRoot(m, remoteNode));
    }

    [Fact]
    public void JoinPackage_StripsHistoryAndLocalPaths_ButKeepsMembersAndShareNames()
    {
        var m = NewManifest();
        m.Nodes[0].HostName = "host-pc";
        foreach (var unit in m.Units) unit.OwnerNodeId = m.Nodes[0].Id;
        m.Units[0].ShareName = "PotluckFS-u-1";
        m.Units[1].ShareName = "";
        var json = JoinPackageService.Export(m);
        Assert.DoesNotContain("示例图片-01", json);
        Assert.DoesNotContain(@"C:\", json);
        var imported = ClusterStore.Deserialize(json)!;
        Assert.Empty(imported.AuditEvents);
        Assert.Empty(imported.ManagementLog);
        Assert.Empty(imported.Migrations);
        Assert.Equal(string.Empty, imported.LocalEntryPath);
        Assert.All(imported.Nodes, n => Assert.Equal(string.Empty, n.StorageRoot));
        Assert.All(imported.Nodes, n => Assert.False(n.IsOnline));
        Assert.Equal(m.Members.Count, imported.Members.Count);
        Assert.Contains(imported.Units, u => u.ShareName == "PotluckFS-u-1");
        var missing = JoinPackageService.DescribeMissingShares(imported);
        Assert.Equal(imported.Units.Count - 1, missing.Count);
        Assert.DoesNotContain(missing, x => x.StartsWith(imported.Units[0].LogicalPath));
    }

    [Fact]
    public void HealthCheck_Credentials_IsManualOnly_AndTasksIgnoresBackupWhenDisabled()
    {
        var m = NewManifest();
        var checks = HealthCheckService.Evaluate(m);
        var cred = checks.First(c => c.Key == "credentials");
        Assert.False(cred.Fixable);
        Assert.Equal(string.Empty, cred.FixAction);
        m.Backup.Enabled = false;
        foreach (var n in m.Nodes) { n.SyncTaskOk = true; n.BackupTaskOk = false; n.IsOnline = true; }
        var tasks = HealthCheckService.Evaluate(m).First(c => c.Key == "tasks");
        Assert.Equal(CheckSeverity.Ok, tasks.Severity);
        m.Backup.Enabled = true;
        tasks = HealthCheckService.Evaluate(m).First(c => c.Key == "tasks");
        Assert.Equal(CheckSeverity.Warning, tasks.Severity);
    }

    [Fact]
    public void AuditQuery_FiltersAndExportsCsv()
    {
        var m = NewManifest();
        var all = AuditQueryService.Query(m.AuditEvents, includeReads: false);
        Assert.DoesNotContain(all, e => e.IsRead);
        var dave = AuditQueryService.Query(m.AuditEvents, member: "dave");
        Assert.Single(dave);
        Assert.Equal("删除", dave[0].Operation);
        var csv = AuditQueryService.ExportCsv(dave);
        Assert.Contains("时间,成员,账号", csv);
        Assert.Contains("数据表格.xlsx", csv);
        var search = AuditQueryService.Query(m.AuditEvents, keyword: "示例图片-01", confidence: "确定");
        Assert.NotEmpty(search);
    }

    [Fact]
    public void ConfigExportImport_RoundTrips()
    {
        var m = NewManifest();
        var path = Path.Combine(Path.GetTempPath(), "potluckfs-config-" + Guid.NewGuid().ToString("N")[..6] + ".json");
        try
        {
            ManifestService.ExportConfig(m, path);
            var imported = ManifestService.ImportConfig(path);
            Assert.Equal(m.ShareName, imported.ShareName);
            Assert.Equal(m.Units.Count, imported.Units.Count);
            Assert.Single(imported.Members, x => x.Role == MemberRole.Master);
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }

    [Fact]
    public void InitialManifest_HasSingleMasterAndBackupDisabledUntilConfigured()
    {
        var root = Path.Combine(Path.GetTempPath(), "potluckfs-init-" + Guid.NewGuid().ToString("N")[..6]);
        var oldRoot = AppPaths.DataRoot;
        AppPaths.SetDataRootForTests(root);
        try
        {
            var m = ManifestService.CreateInitialManifest("团队共享", Path.Combine(root, "entry", "团队共享"), "pc-a", "alice", "pc-a\\alice");
            Assert.Single(m.Members);
            Assert.Equal(MemberRole.Master, m.Members[0].Role);
            Assert.False(m.Backup.Enabled);
            Assert.True(m.Settings.TrayAutoStart is false);
            Assert.Equal("团队共享", m.ShareName);
        }
        finally
        {
            AppPaths.SetDataRootForTests(oldRoot);
            try { Directory.Delete(root, true); } catch { }
        }
    }

    [Fact]
    public void NormalizeLegacyApprovalState_FixesOnlyLegacyRemoteNode()
    {
        var m = NewManifest();
        var bob = m.Members.First(x => x.DisplayName == "bob");
        bob.WindowsAccount = "pc-b\\bob";
        bob.CredentialsComplete = false;
        var legacy = m.Nodes.First(x => x.Id == "pc-b");
        legacy.OwnerMemberId = bob.Id;
        legacy.IsOnline = false;
        legacy.PendingMappings = 1;
        legacy.CredentialsComplete = false;
        legacy.LastPresenceAt = null;
        Assert.True(ManifestService.NormalizeLegacyApprovalState(m));
        Assert.True(legacy.IsOnline);
        Assert.Equal(0, legacy.PendingMappings);
        Assert.True(legacy.CredentialsComplete);
        Assert.True(bob.CredentialsComplete);
        Assert.False(ManifestService.NormalizeLegacyApprovalState(m));
    }

    [Fact]
    public void HealthCheck_MappingOnlyUsesLocalNode_AndIgnoredKeysAreMarked()
    {
        var m = NewManifest();
        foreach (var n in m.Nodes) n.PendingMappings = 0;
        m.Nodes[0].HostName = Environment.MachineName;
        m.Nodes[0].PendingMappings = 0;
        m.Nodes.First(n => n.Id != m.Nodes[0].Id).PendingMappings = 2;
        var mapping = HealthCheckService.Evaluate(m).First(c => c.Key == "mapping");
        Assert.Equal(CheckSeverity.Ok, mapping.Severity);

        m.Nodes[0].PendingMappings = 2;
        m.Settings.IgnoredCheckKeys.Add("mapping");
        mapping = HealthCheckService.Evaluate(m).First(c => c.Key == "mapping");
        Assert.Equal(CheckSeverity.Warning, mapping.Severity);
        Assert.True(mapping.Ignored);
    }

    [Fact]
    public void HealthCheck_IncludesWindowsEnvironmentChecks_AndAllowsIgnoring()
    {
        if (!OperatingSystem.IsWindows()) return;
        var m = NewManifest();
        var checks = HealthCheckService.Evaluate(m, forceRefreshEnvironment: true);
        var env = checks.Where(c => c.Key.StartsWith("win-", StringComparison.Ordinal)).ToList();
        Assert.NotEmpty(env);
        Assert.Contains(env, c => c.Key == "win-profile");
        Assert.Contains(env, c => c.Key == "win-smb");
        Assert.Contains(env, c => c.Key == "win-guest");
        var nonOk = env.FirstOrDefault(c => c.Severity != CheckSeverity.Ok);
        if (nonOk is not null)
        {
            m.Settings.IgnoredCheckKeys.Add(nonOk.Key);
            var recheck = HealthCheckService.Evaluate(m, forceRefreshEnvironment: true).First(c => c.Key == nonOk.Key);
            Assert.True(recheck.Ignored);
        }
    }

    [Fact]
    public void DeleteMember_RemovesPermissionsAndDeactivates()
    {
        var m = NewManifest();
        var alice = ManifestService.GetMaster(m)!;
        var dave = m.Members.First(x => x.DisplayName == "dave");
        ManifestService.RemoveMember(m, dave.Id, alice);
        Assert.False(dave.IsActive);
        Assert.All(m.Permissions, p => Assert.DoesNotContain(p.Entries, e => e.MemberId == dave.Id));
    }

    [Fact]
    public void RemoveStorageUnit_IsMasterOnly_AndCleansPermissionsAndUsage()
    {
        var m = NewManifest();
        var alice = ManifestService.GetMaster(m)!;
        var bob = m.Members.First(x => x.DisplayName == "bob");
        var unit = m.Units.First();
        var node = m.Nodes.First(n => n.Id == unit.OwnerNodeId);
        Assert.Throws<InvalidOperationException>(() => ManifestService.RemoveStorageUnit(m, unit.Id, bob));
        Assert.Contains(m.Units, u => u.Id == unit.Id);

        var removed = ManifestService.RemoveStorageUnit(m, unit.Id, alice);
        Assert.Equal(unit.Id, removed.Id);
        Assert.DoesNotContain(m.Units, u => u.Id == unit.Id);
        Assert.DoesNotContain(m.Permissions, p => p.UnitId == unit.Id);
        Assert.Equal(m.Units.Where(u => u.OwnerNodeId == node.Id).Sum(u => u.SizeBytes), node.UsedBytes);
    }
}