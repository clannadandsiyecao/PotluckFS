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
        var changes = ManifestService.PreviewPermissions(m, "u-photos", desired);
        Assert.Single(changes);
        Assert.Equal("bob", changes[0].MemberName);
        Assert.Equal(AccessLevel.Manage, changes[0].OldAccess);
        Assert.Equal(AccessLevel.ReadOnly, changes[0].NewAccess);

        ManifestService.ApplyPermissionChanges(m, "u-photos", desired, ManifestService.GetMaster(m)!);
        Assert.Empty(ManifestService.PreviewPermissions(m, "u-photos", desired));
        Assert.Equal(AccessLevel.ReadOnly, m.Permissions.First(p => p.UnitId == "u-photos").GetAccess(bob.Id));
    }

    [Fact]
    public void BeginMigration_ValidatesTargetAndRetainHours()
    {
        var m = NewManifest();
        var alice = ManifestService.GetMaster(m)!;
        Assert.Throws<InvalidOperationException>(() => ManifestService.BeginMigration(m, "u-photos", "pc-b", true, 0, alice));
        Assert.Throws<InvalidOperationException>(() => ManifestService.BeginMigration(m, "u-photos", "pc-c", true, 0, alice));
        Assert.Throws<InvalidOperationException>(() => ManifestService.BeginMigration(m, "u-photos", "pc-d", true, 12, alice));
        var record = ManifestService.BeginMigration(m, "u-photos", "pc-d", true, 24, alice);
        Assert.Equal(24, record.RetainHours);
        Assert.Equal(MigrationState.Draft, record.State);
    }

    [Fact]
    public void CommitUnitOwner_UpdatesOwnerGenerationAndNodeUsage()
    {
        var m = NewManifest();
        var unit = m.Units.First(u => u.Id == "u-photos");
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
        Assert.Contains(checks, c => c.Key == "audit" && c.Severity == CheckSeverity.Error);
        Assert.Contains(checks, c => c.Key == "backup" && c.Severity == CheckSeverity.Warning);
        Assert.Contains(checks, c => c.Key == "mapping" && c.Severity == CheckSeverity.Warning);
        Assert.Contains(checks, c => c.Key == "offline-units");
    }

    [Fact]
    public void ApplyFix_RequiresRepairPermission_AndClearsIssue()
    {
        var m = NewManifest();
        var carol = m.Members.First(x => x.DisplayName == "carol");
        var alice = ManifestService.GetMaster(m)!;
        Assert.Throws<InvalidOperationException>(() => ManifestService.ApplyFix(m, "mapping", carol));
        var result = ManifestService.ApplyFix(m, "audit", alice);
        Assert.NotNull(result);
        Assert.Equal(CheckSeverity.Ok, result!.Severity);
        Assert.All(m.Nodes.Where(n => n.IsOnline), n => Assert.True(n.AuditConfigured));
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
        Assert.Contains("原始记录.xlsx", csv);
        var search = AuditQueryService.Query(m.AuditEvents, keyword: "示例照片-01", confidence: "确定");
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
    public void DeleteMember_RemovesPermissionsAndDeactivates()
    {
        var m = NewManifest();
        var alice = ManifestService.GetMaster(m)!;
        var dave = m.Members.First(x => x.DisplayName == "dave");
        ManifestService.RemoveMember(m, dave.Id, alice);
        Assert.False(dave.IsActive);
        Assert.All(m.Permissions, p => Assert.DoesNotContain(p.Entries, e => e.MemberId == dave.Id));
    }
}