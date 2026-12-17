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

    /// <summary>旧版向导创建的共享没有登记任何存储文件夹（Units 为空），已备份元数据并回到新建流程。</summary>
    public bool IncompleteShareArchived { get; private set; }

    /// <summary>配置文件存在但无法解析：禁止新建/加入覆盖，等待人工处理。</summary>
    public bool ManifestCorrupted { get; private set; }

    /// <summary>共享已存在但尚未在本机绑定“当前使用者”，此时不默认成主用户，也不允许管理操作。</summary>
    public bool NeedsIdentityBinding => Manifest is not null && !Manifest.IsDemo && ActiveMember is null && Manifest.Members.Any(m => m.IsActive);

    public void Load()
    {
        var existedBefore = Store.Exists;
        Manifest = Store.Load();
        if (existedBefore && Manifest is null)
        {
            // 有清单文件但解析失败：不当作全新安装，避免随后新建共享覆盖原配置。
            ManifestCorrupted = true;
            ActiveMember = null;
            return;
        }
        ManifestCorrupted = false;
        if (Manifest is not null && !Manifest.IsDemo && Manifest.Units.Count == 0)
        {
            try
            {
                Store.ArchiveIncompleteManifest();
                IncompleteShareArchived = true;
                Manifest = null;
            }
            catch
            {
                // 归档失败时不覆盖旧元数据，保持原状提示用户处理。
                ManifestCorrupted = true;
                Manifest = null;
            }
        }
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
            // 正式模式只恢复本机上次明确选择的成员；没有记录或成员失效时保持未绑定，绝不默认主用户。
            ActiveMember = Manifest.Members.FirstOrDefault(m => m.Id == state.ActiveMemberId && m.IsActive);
        }
        Manifest.LastChecks = HealthCheckService.Evaluate(Manifest);
    }

    public void SetCluster(ClusterManifest manifest, Member? active = null)
    {
        Manifest = manifest;
        ManifestCorrupted = false;
        ActiveMember = active;
        Manifest.LastChecks = HealthCheckService.Evaluate(manifest);
        Store.Save(manifest);
        SaveState();
        Changed?.Invoke();
    }

    public void LoadDemo()
    {
        // 演示数据使用独立临时目录，绝不写入正式配置、计划任务或真实共享目录。
        var demoRoot = Path.Combine(Path.GetTempPath(), "PotluckFS-Demo-" + Environment.ProcessId);
        var demo = DemoData.Create(demoRoot);
        Manifest = demo;
        ActiveMember = ManifestService.GetMaster(demo);
        demo.LastChecks = HealthCheckService.Evaluate(demo);
        Changed?.Invoke();
    }

    public void Save()
    {
        if (Manifest is null) return;
        if (Manifest.IsDemo) return;
        Manifest.LastChecks = HealthCheckService.Evaluate(Manifest);
        Store.Save(Manifest);
        SaveState();
        Changed?.Invoke();
    }

    public void SaveState()
    {
        if (Manifest is null || Manifest.IsDemo) return;
        Store.SaveState(new AppState
        {
            ActiveMemberId = ActiveMember?.Id,
            LastSyncedAt = DateTimeOffset.Now,
            DataRoot = AppPaths.DataRoot
        });
    }

    public bool Can(ManagementAction action) => ManifestService.CanPerform(ActiveMember, action);

    /// <summary>绑定或切换当前使用者（正式模式需由用户明确选择，演示模式用于体验不同角色）。</summary>
    public bool SwitchIdentity(string memberId)
    {
        if (Manifest is null) return false;
        var member = Manifest.Members.FirstOrDefault(m => m.Id == memberId && m.IsActive);
        if (member is null) return false;
        ActiveMember = member;
        SaveState();
        Changed?.Invoke();
        return true;
    }

    public bool SwitchDemoIdentity(string memberId) => Manifest?.IsDemo == true && SwitchIdentity(memberId);

    public bool IsDemo => Manifest?.IsDemo == true;
    public string DataRoot => IsDemo ? Path.GetTempPath() : AppPaths.DataRoot;
}