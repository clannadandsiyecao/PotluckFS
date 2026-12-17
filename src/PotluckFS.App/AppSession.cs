using PotluckFS.Core.Models;
using PotluckFS.Core.Services;
using PotluckFS.Windows;

namespace PotluckFS.App;

public sealed class AppSession
{
    public ClusterStore Store { get; }
    public ClusterManifest? Manifest { get; private set; }
    public Member? ActiveMember { get; private set; }
    public event Action? Changed;

    public AppSession()
    {
        Store = new ClusterStore();
        Load();
    }

    public void Load()
    {
        Manifest = Store.Load();
        var state = Store.LoadState();
        ActiveMember = null;
        if (Manifest is null) return;

        if (Manifest.IsDemo)
        {
            ActiveMember = Manifest.Members.FirstOrDefault(m => m.Id == state.ActiveMemberId && m.IsActive)
                            ?? ManifestService.GetMaster(Manifest);
        }
        else
        {
            ActiveMember = ManifestService.GetMaster(Manifest);
        }
        Manifest.LastChecks = HealthCheckService.Evaluate(Manifest);
    }

    public void SetCluster(ClusterManifest manifest, Member? active = null)
    {
        Manifest = manifest;
        ActiveMember = active ?? ManifestService.GetMaster(manifest);
        Manifest.LastChecks = HealthCheckService.Evaluate(manifest);
        Store.Save(manifest);
        SaveState();
        Changed?.Invoke();
    }

    public void LoadDemo()
    {
        var demo = DemoData.Create(AppPaths.DataRoot);
        Manifest = demo;
        ActiveMember = ManifestService.GetMaster(demo);
        demo.LastChecks = HealthCheckService.Evaluate(demo);
        Store.Save(demo, bumpRevision: false);
        try { SymbolicLinkService.ApplyAll(demo); } catch { }
        SaveState();
        Changed?.Invoke();
    }

    public void Save()
    {
        if (Manifest is null) return;
        Manifest.LastChecks = HealthCheckService.Evaluate(Manifest);
        Store.Save(Manifest);
        SaveState();
        Changed?.Invoke();
    }

    public void SaveState()
    {
        if (Manifest is null) return;
        Store.SaveState(new AppState
        {
            ActiveMemberId = ActiveMember?.Id,
            LastSyncedAt = DateTimeOffset.Now,
            DataRoot = AppPaths.DataRoot
        });
    }

    public bool Can(ManagementAction action) => ManifestService.CanPerform(ActiveMember, action);

    public bool SwitchDemoIdentity(string memberId)
    {
        if (Manifest is null || !Manifest.IsDemo) return false;
        var member = Manifest.Members.FirstOrDefault(m => m.Id == memberId && m.IsActive);
        if (member is null) return false;
        ActiveMember = member;
        SaveState();
        Changed?.Invoke();
        return true;
    }

    public bool IsDemo => Manifest?.IsDemo == true;
    public string DataRoot => AppPaths.DataRoot;
}