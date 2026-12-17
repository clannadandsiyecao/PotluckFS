using PotluckFS.Core.Models;
using PotluckFS.Core.Services;
using PotluckFS.Windows;

namespace PotluckFS.App;

/// <summary>本机登记的一套共享工作区（独立清单、入口、日志与备份目录）。</summary>
public sealed class WorkspaceSlot
{
    public string Id { get; init; } = string.Empty;
    public string Folder { get; init; } = string.Empty;
    public string RootPath { get; init; } = string.Empty;
    public ClusterStore Store { get; init; } = null!;
    public ClusterManifest? Manifest { get; set; }
    public AppState State { get; set; } = new();
    public bool Corrupted { get; set; }
    public bool IncompleteArchived { get; set; }
    public bool IsLegacy => string.IsNullOrWhiteSpace(Folder);
    public string DisplayName => Manifest?.ShareName ?? (Corrupted ? "配置异常" : "未完成共享");
}

public sealed class AppSession
{
    private WorkspaceRegistryStore _registryStore = null!;
    private WorkspaceRegistry _registry = new();
    private readonly List<WorkspaceSlot> _slots = new();
    private WorkspaceSlot? _active;
    private WorkspaceSlot? _draft;
    private ClusterStore _emptyStore = null!;

    public AppSession()
    {
        _emptyStore = new ClusterStore(AppPaths.DataRoot);
        Load();
    }

    public ClusterStore Store => _active?.Store ?? _emptyStore;
    public ClusterManifest? Manifest { get; private set; }
    public Member? ActiveMember { get; private set; }
    public event Action? Changed;

    /// <summary>旧版向导创建的共享没有登记任何存储文件夹（Units 为空），已备份元数据并回到新建流程。</summary>
    public bool IncompleteShareArchived { get; private set; }

    /// <summary>配置文件存在但无法解析：禁止新建/加入覆盖，等待人工处理。</summary>
    public bool ManifestCorrupted { get; private set; }

    public IReadOnlyList<WorkspaceSlot> Workspaces => _slots;
    public string ActiveWorkspaceId => _active?.Id ?? string.Empty;
    public string ActiveWorkspaceRoot => _active?.RootPath ?? AppPaths.DataRoot;
    public bool HasOtherUsableWorkspace => _slots.Any(s => s != _active && !s.Corrupted);

    /// <summary>共享已存在但尚未在本机绑定“当前使用者”，此时不默认成主用户，也不允许管理操作。</summary>
    public bool NeedsIdentityBinding => Manifest is not null && !Manifest.IsDemo && ActiveMember is null && Manifest.Members.Any(m => m.IsActive);

    public void Load()
    {
        AppPaths.SetActiveRoot(null);
        var baseRoot = AppPaths.DataRoot;
        _registryStore = new WorkspaceRegistryStore(baseRoot);
        _registry = _registryStore.Load();
        _slots.Clear();
        _active = null;
        _draft = null;

        // 旧版只有基础目录下的一套配置：自动登记为 legacy 工作区，原文件位置不变。
        var registryChanged = false;
        if (_registry.Items.Count == 0 && File.Exists(Path.Combine(baseRoot, "cluster", "manifest.json")))
        {
            _registry.Items.Add(new WorkspaceInfo { Id = "legacy", Folder = string.Empty });
            _registry.ActiveId = "legacy";
            registryChanged = true;
        }

        foreach (var info in _registry.Items.ToList())
        {
            if (string.IsNullOrWhiteSpace(info.Id)) { registryChanged = true; continue; }
            var root = WorkspaceRegistryStore.ResolveRoot(baseRoot, info);
            var slot = new WorkspaceSlot
            {
                Id = info.Id,
                Folder = info.Folder,
                RootPath = root,
                Store = new ClusterStore(root)
            };
            if (slot.Store.Exists)
            {
                var manifest = slot.Store.Load();
                if (manifest is null)
                {
                    slot.Corrupted = true;
                }
                else
                {
                    slot.State = slot.Store.LoadState();
                    if (ManifestService.NormalizeLegacyApprovalState(manifest))
                    {
                        try { slot.Store.Save(manifest); } catch { }
                    }
                    if (!manifest.IsDemo && manifest.Units.Count == 0)
                    {
                        try
                        {
                            slot.Store.ArchiveIncompleteManifest();
                            slot.IncompleteArchived = true;
                        }
                        catch
                        {
                            slot.Corrupted = true;
                        }
                    }
                    else
                    {
                        manifest.LastChecks = HealthCheckService.Evaluate(manifest);
                        slot.Manifest = manifest;
                    }
                }
            }
            if (slot.Manifest is null && !slot.Corrupted)
            {
                _registry.Items.Remove(info);
                registryChanged = true;
                continue;
            }
            _slots.Add(slot);
        }

        var chosen = _slots.FirstOrDefault(s => s.Id == _registry.ActiveId)
                     ?? _slots.FirstOrDefault(s => !s.Corrupted)
                     ?? _slots.FirstOrDefault();
        if (chosen is not null)
        {
            if (_registry.ActiveId != chosen.Id) { _registry.ActiveId = chosen.Id; registryChanged = true; }
            ActivateSlot(chosen);
        }
        else
        {
            Manifest = null;
            ActiveMember = null;
            ManifestCorrupted = false;
            IncompleteShareArchived = false;
            AppPaths.SetActiveRoot(null);
            if (_registry.ActiveId is not null) { _registry.ActiveId = null; registryChanged = true; }
        }
        if (registryChanged) TrySaveRegistry();
    }

    private void ActivateSlot(WorkspaceSlot slot)
    {
        _active = slot;
        AppPaths.SetActiveRoot(slot.RootPath);
        Manifest = slot.Manifest;
        ManifestCorrupted = slot.Corrupted;
        IncompleteShareArchived = slot.IncompleteArchived;
        ActiveMember = null;
        if (Manifest is null) return;
        Manifest.LastChecks = HealthCheckService.Evaluate(Manifest);
        if (Manifest.IsDemo)
        {
            ActiveMember = Manifest.Members.FirstOrDefault(m => m.Id == slot.State.ActiveMemberId && m.IsActive)
                            ?? ManifestService.GetMaster(Manifest);
        }
        else
        {
            // 正式模式只恢复本机上次明确选择的成员；没有记录或成员失效时保持未绑定，绝不默认主用户。
            ActiveMember = Manifest.Members.FirstOrDefault(m => m.Id == slot.State.ActiveMemberId && m.IsActive);
        }
    }

    public bool SwitchWorkspace(string workspaceId)
    {
        if (_draft is not null) return false;
        var slot = _slots.FirstOrDefault(s => s.Id == workspaceId);
        if (slot is null || slot == _active) return false;
        if (Manifest is not null && !Manifest.IsDemo) SaveStateOnly();
        _registry.ActiveId = slot.Id;
        TrySaveRegistry();
        ActivateSlot(slot);
        Changed?.Invoke();
        return true;
    }

    /// <summary>在当前共享之外准备一套全新的独立共享目录，随后打开创建或加入向导，成功后提交，取消则回滚。</summary>
    public string BeginDraftWorkspace()
    {
        if (_active is not null && Manifest is not null && !Manifest.IsDemo) SaveStateOnly();
        var id = "s-" + Guid.NewGuid().ToString("N")[..8];
        var folder = Path.Combine("shares", id);
        var root = Path.GetFullPath(Path.Combine(AppPaths.DataRoot, folder));
        Directory.CreateDirectory(root);
        _draft = new WorkspaceSlot
        {
            Id = id,
            Folder = folder,
            RootPath = root,
            Store = new ClusterStore(root)
        };
        AppPaths.SetActiveRoot(root);
        return id;
    }

    public void CancelDraftWorkspace()
    {
        if (_draft is not null)
        {
            try { if (Directory.Exists(_draft.RootPath)) Directory.Delete(_draft.RootPath, true); } catch { }
            _draft = null;
        }
        AppPaths.SetActiveRoot(_active?.RootPath);
    }

    public void CommitDraftWorkspace(ClusterManifest manifest, Member? active)
    {
        var slot = _draft ?? throw new InvalidOperationException("没有待提交的新共享工作区。");
        _draft = null;
        manifest.LastChecks = HealthCheckService.Evaluate(manifest);
        slot.Manifest = manifest;
        slot.State = new AppState { ActiveMemberId = active?.Id, LastSyncedAt = DateTimeOffset.Now, DataRoot = AppPaths.DataRoot };
        slot.Store.Save(manifest);
        _slots.Add(slot);
        _registry.Items.Add(new WorkspaceInfo { Id = slot.Id, Folder = slot.Folder });
        _registry.ActiveId = slot.Id;
        _active = slot;
        AppPaths.SetActiveRoot(slot.RootPath);
        Manifest = manifest;
        ActiveMember = active;
        ManifestCorrupted = false;
        IncompleteShareArchived = false;
        SaveStateOnly();
        TrySaveRegistry();
        Changed?.Invoke();
    }

    public void SetCluster(ClusterManifest manifest, Member? active = null)
    {
        if (_active is null)
        {
            // 兼容旧调用：直接写入基础目录作为 legacy 工作区。
            var root = AppPaths.DataRoot;
            var slot = new WorkspaceSlot { Id = "legacy", Folder = string.Empty, RootPath = root, Store = new ClusterStore(root) };
            _slots.Add(slot);
            _registry.Items.Add(new WorkspaceInfo { Id = slot.Id, Folder = string.Empty });
            _registry.ActiveId = slot.Id;
            _active = slot;
        }
        _active.Manifest = manifest;
        _active.Corrupted = false;
        _active.IncompleteArchived = false;
        _active.State.ActiveMemberId = active?.Id;
        AppPaths.SetActiveRoot(_active.RootPath);
        Manifest = manifest;
        ManifestCorrupted = false;
        IncompleteShareArchived = false;
        ActiveMember = active;
        manifest.LastChecks = HealthCheckService.Evaluate(manifest);
        _active.Store.Save(manifest);
        SaveStateOnly();
        TrySaveRegistry();
        Changed?.Invoke();
    }

    public void LoadDemo()
    {
        // 演示数据使用独立临时目录，绝不写入正式配置、计划任务或真实共享目录。
        var demoRoot = Path.Combine(Path.GetTempPath(), "PotluckFS-Demo-" + Environment.ProcessId);
        var demo = DemoData.Create(demoRoot);
        Manifest = demo;
        ActiveMember = ManifestService.GetMaster(demo);
        ManifestCorrupted = false;
        demo.LastChecks = HealthCheckService.Evaluate(demo);
        Changed?.Invoke();
    }

    /// <summary>清除当前共享：保存记录、备份清单并从本机共享列表移除；其他已登记的共享继续保留，实际文件和成员电脑上的文件保持原位。</summary>
    public string? ClearClusterAfterShareCleanup()
    {
        if (_active is null || Manifest is null || Manifest.IsDemo) return null;
        Manifest.LastChecks = HealthCheckService.Evaluate(Manifest);
        _active.Manifest = Manifest;
        _active.Store.Save(Manifest);
        var archive = _active.Store.ArchiveIncompleteManifest("cleared");
        var removed = _active;
        _slots.Remove(removed);
        _registry.Items.RemoveAll(i => i.Id == removed.Id);
        if (_slots.Count > 0)
        {
            var next = _slots.FirstOrDefault(s => !s.Corrupted) ?? _slots[0];
            _registry.ActiveId = next.Id;
            ActivateSlot(next);
        }
        else
        {
            _active = null;
            _registry.ActiveId = null;
            Manifest = null;
            ActiveMember = null;
            ManifestCorrupted = false;
            IncompleteShareArchived = false;
            AppPaths.SetActiveRoot(null);
        }
        TrySaveRegistry();
        Changed?.Invoke();
        return archive;
    }

    public void Save()
    {
        if (Manifest is null || Manifest.IsDemo) return;
        if (_active is not null) _active.Manifest = Manifest;
        Manifest.LastChecks = HealthCheckService.Evaluate(Manifest);
        Store.Save(Manifest);
        SaveStateOnly();
        Changed?.Invoke();
    }

    /// <summary>保存指定工作区（例如后台收到另一套共享的加入申请时，无需切换当前共享）。</summary>
    public void SaveWorkspace(WorkspaceSlot slot)
    {
        if (slot.Manifest is null || slot.Manifest.IsDemo) return;
        slot.Manifest.LastChecks = HealthCheckService.Evaluate(slot.Manifest);
        slot.Store.Save(slot.Manifest);
        if (ReferenceEquals(slot, _active))
        {
            Manifest = slot.Manifest;
            SaveStateOnly();
        }
        Changed?.Invoke();
    }

    private void SaveStateOnly()
    {
        if (_active is null || Manifest is null || Manifest.IsDemo) return;
        _active.State = new AppState
        {
            ActiveMemberId = ActiveMember?.Id,
            LastSyncedAt = DateTimeOffset.Now,
            DataRoot = AppPaths.DataRoot
        };
        Store.SaveState(_active.State);
    }

    public void SaveState()
    {
        SaveStateOnly();
    }

    private void TrySaveRegistry()
    {
        try { _registryStore.Save(_registry); } catch { }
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