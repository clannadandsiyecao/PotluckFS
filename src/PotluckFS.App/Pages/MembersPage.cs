using PotluckFS.App.Dialogs;
using PotluckFS.App.UIControls;
using PotluckFS.Core.Models;
using PotluckFS.Core.Services;

namespace PotluckFS.App.Pages;

public sealed class MembersPage : PageBase
{
    private string _tab = "members";
    private string? _selectedMemberId;
    private string? _selectedUnitId;
    private readonly Dictionary<string, ComboBox> _permissionCombos = new();
    private RoundedButton? _btnDeputy;
    private RoundedButton? _btnToggle;
    private RoundedButton? _btnRemove;
    private SmoothGrid? _grid;

    public MembersPage(AppSession session, MainForm host) : base(session, host) { }

    public override void RefreshData()
    {
        ClearBlocks();
        _permissionCombos.Clear();
        var m = Session.Manifest;
        if (m is null) return;

        var header = Header("成员与权限", "按人员管理访问权限；副管理员最多 2 名，由主用户任命", Ui.PrimaryButton("＋ 添加成员", 112));
        AddBlock(header, 12);
        var addButton = header.Controls.OfType<FlowLayoutPanel>().SelectMany(f => f.Controls.OfType<RoundedButton>()).FirstOrDefault();
        if (addButton is not null) addButton.Click += (_, _) => AddMember();

        var tabs = new FlowLayoutPanel { Height = 44, BackColor = Color.Transparent, FlowDirection = FlowDirection.LeftToRight, WrapContents = false };
        var tabMembers = _tab == "members" ? Ui.PrimaryButton("成员", 96) : Ui.SecondaryButton("成员", 96);
        var tabPerm = _tab == "permissions" ? Ui.PrimaryButton("文件夹权限", 116) : Ui.SecondaryButton("文件夹权限", 116);
        tabMembers.Height = 34;
        tabPerm.Height = 34;
        tabMembers.Click += (_, _) => { _tab = "members"; RefreshData(); };
        tabPerm.Click += (_, _) => { _tab = "permissions"; RefreshData(); };
        tabs.Controls.Add(tabMembers);
        tabs.Controls.Add(tabPerm);
        AddBlock(tabs, 10);

        if (_tab == "members")
        {
            AddBlock(BuildMembersCard(m), 14);
            AddBlock(BuildJoinRequests(m), 0);
        }
        else
        {
            AddBlock(BuildPermissionsCard(m), 0);
        }
    }

    private CardPanel BuildMembersCard(ClusterManifest m)
    {
        var card = new CardPanel { Height = 392, Padding = new Padding(18, 14, 18, 14) };
        var top = new TableLayoutPanel { Dock = DockStyle.Top, Height = 34, ColumnCount = 2, BackColor = Color.White };
        top.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        top.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        top.Controls.Add(Ui.Label($"副管理员 {ManifestService.CountActiveDeputies(m)}/{ManifestService.MaxDeputyAdmins} · 最多 2 名，仅主用户可任命", 8.75f, FontStyle.Regular, Theme.TextSecondary), 0, 0);
        var refresh = Ui.GhostButton("刷新", 62);
        refresh.Click += (_, _) => RefreshData();
        top.Controls.Add(refresh, 1, 0);

        _grid = new SmoothGrid { Dock = DockStyle.Fill };
        _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "显示名", FillWeight = 16 });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "角色", FillWeight = 14 });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "状态", FillWeight = 10 });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Windows 账号映射", FillWeight = 28 });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "凭据", FillWeight = 10 });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "加入时间", FillWeight = 16 });

        foreach (var member in m.Members)
        {
            int row = _grid.Rows.Add(
                member.DisplayName,
                Formatting.Role(member.Role),
                member.IsActive ? "正常" : "已停用",
                string.IsNullOrWhiteSpace(member.WindowsAccount) ? "未映射" : member.WindowsAccount,
                member.CredentialsComplete ? "已配置" : "待补齐",
                member.JoinedAt.ToString("yyyy-MM-dd"));
            _grid.Rows[row].Tag = member.Id;
            _grid.Rows[row].Cells[1].Style.ForeColor = member.Role == MemberRole.Master ? Theme.Primary : member.Role == MemberRole.DeputyAdmin ? Theme.Secondary : Theme.TextSecondary;
            _grid.Rows[row].Cells[2].Style.ForeColor = member.IsActive ? Theme.Success : Theme.TextMuted;
            _grid.Rows[row].Cells[4].Style.ForeColor = member.CredentialsComplete ? Theme.Success : Theme.Warning;
        }
        if (_grid.Rows.Count > 0 && m.Members.All(x => x.Id != _selectedMemberId))
            _selectedMemberId = m.Members.FirstOrDefault()?.Id;
        if (_selectedMemberId is not null)
        {
            for (int i = 0; i < _grid.Rows.Count; i++)
                if ((string?)_grid.Rows[i].Tag == _selectedMemberId)
                {
                    _grid.Rows[i].Selected = true;
                    _grid.CurrentCell = _grid.Rows[i].Cells[0];
                    break;
                }
        }
        _grid.SelectionChanged += (_, _) =>
        {
            if (_grid.SelectedRows.Count == 0) return;
            _selectedMemberId = _grid.SelectedRows[0].Tag as string;
            UpdateActionButtons(m);
        };

        var actions = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 44, FlowDirection = FlowDirection.LeftToRight, WrapContents = false, BackColor = Color.White, Padding = new Padding(0, 8, 0, 0) };
        _btnDeputy = Ui.SecondaryButton("设为副管理员", 128);
        _btnToggle = Ui.SecondaryButton("停用", 82);
        _btnRemove = Ui.SecondaryButton("移除", 82, Theme.Danger);
        _btnDeputy.Click += (_, _) => ToggleDeputy();
        _btnToggle.Click += (_, _) => ToggleActive();
        _btnRemove.Click += (_, _) => RemoveSelected();
        actions.Controls.Add(_btnDeputy);
        actions.Controls.Add(_btnToggle);
        actions.Controls.Add(_btnRemove);
        actions.Controls.Add(Ui.Label("提示：普通成员看不到管理按钮；副管理员不能改共享名、审计策略或任免副管理员。", 8.5f, FontStyle.Regular, Theme.TextMuted));

        card.Controls.Add(_grid);
        card.Controls.Add(actions);
        card.Controls.Add(top);
        UpdateActionButtons(m);
        return card;
    }

    private void UpdateActionButtons(ClusterManifest m)
    {
        if (_btnDeputy is null || _btnToggle is null || _btnRemove is null) return;
        var target = m.Members.FirstOrDefault(x => x.Id == _selectedMemberId);
        var actor = Session.ActiveMember;
        bool isMaster = actor?.Role == MemberRole.Master;
        bool canInvite = Session.Can(ManagementAction.InviteMember);
        if (target is null)
        {
            _btnDeputy.Enabled = _btnToggle.Enabled = _btnRemove.Enabled = false;
            return;
        }
        _btnDeputy.Enabled = isMaster && target.Role != MemberRole.Master;
        _btnDeputy.Text = target.Role == MemberRole.DeputyAdmin ? "取消副管理员" : "设为副管理员";
        _btnToggle.Enabled = canInvite && target.Role != MemberRole.Master && actor?.Id != target.Id;
        _btnToggle.Text = target.IsActive ? "停用" : "启用";
        _btnRemove.Enabled = isMaster && target.Role != MemberRole.Master;
    }

    private CardPanel BuildJoinRequests(ClusterManifest m)
    {
        var card = new CardPanel { Height = 168, Padding = new Padding(18, 14, 18, 12) };
        var stack = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, BackColor = Color.White };
        stack.Controls.Add(Ui.Label("加入申请", 11f, FontStyle.Bold));
        if (m.JoinRequests.Count == 0)
        {
            stack.Controls.Add(Ui.Label("暂无待处理的加入申请。主用户或副管理员可在成员电脑上生成一次性邀请码。", 9f, FontStyle.Regular, Theme.TextSecondary));
        }
        else
        {
            foreach (var req in m.JoinRequests.ToList())
            {
                var row = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.LeftToRight, WrapContents = false, BackColor = Color.White, Margin = new Padding(0, 6, 0, 0) };
                var info = $"{req.DisplayName}（{req.NodeName} · {req.WindowsAccount}）申请加入 · {Formatting.Time(req.RequestedAt)} · 邀请码 {req.InviteCode}";
                var label = new Label { Text = info, AutoSize = true, Font = Theme.Font(9.25f), ForeColor = Theme.TextPrimary, BackColor = Color.White, Margin = new Padding(0, 7, 16, 0) };
                var approve = Ui.PrimaryButton("批准", 72);
                approve.Height = 32;
                approve.Enabled = Session.Can(ManagementAction.ApproveJoin);
                var reject = Ui.SecondaryButton("拒绝", 72);
                reject.Height = 32;
                approve.Click += (_, _) =>
                {
                    try
                    {
                        var actor = Session.ActiveMember!;
                        var member = ManifestService.AddMember(m, req.DisplayName, req.WindowsAccount, MemberRole.Member, actor);
                        member.NodeIds.Add(req.NodeName.ToLowerInvariant());
                        if (m.Nodes.All(n => n.Id != req.NodeName.ToLowerInvariant()))
                        {
                            m.Nodes.Add(new NodeInfo
                            {
                                Id = req.NodeName.ToLowerInvariant(),
                                DisplayName = req.NodeName,
                                HostName = req.NodeName,
                                OwnerMemberId = member.Id,
                                IsOnline = false,
                                LastSeenAt = DateTimeOffset.Now,
                                StorageRoot = Path.Combine(AppPaths.NodesRoot, req.NodeName.ToLowerInvariant()),
                                PendingMappings = 1,
                                CredentialsComplete = false
                            });
                        }
                        m.JoinRequests.Remove(req);
                        Session.Save();
                        Host.ShowToast($"已批准 {req.DisplayName} 加入。", "success");
                        Host.RefreshAll();
                    }
                    catch (Exception ex)
                    {
                        Host.ShowToast("批准失败：" + ex.Message, "danger");
                    }
                };
                reject.Click += (_, _) =>
                {
                    req.Status = "已拒绝";
                    m.JoinRequests.Remove(req);
                    if (Session.ActiveMember is not null)
                        ManifestService.AddLog(m, Session.ActiveMember, "拒绝加入申请", req.DisplayName, "成功", req.NodeName);
                    Session.Save();
                    Host.RefreshAll();
                };
                row.Controls.Add(label);
                if (Session.Can(ManagementAction.ApproveJoin))
                {
                    row.Controls.Add(approve);
                    row.Controls.Add(reject);
                }
                else
                {
                    row.Controls.Add(Ui.Badge("仅主用户/副管理员可处理", "muted"));
                }
                stack.Controls.Add(row);
            }
        }
        card.Controls.Add(stack);
        return card;
    }

    private CardPanel BuildPermissionsCard(ClusterManifest m)
    {
        var card = new CardPanel { Height = 510, Padding = new Padding(20, 16, 20, 16) };
        var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3, BackColor = Color.White };
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 46));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 50));

        var top = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.LeftToRight, WrapContents = false, BackColor = Color.White };
        top.Controls.Add(new Label { Text = "文件夹：", AutoSize = true, Font = Theme.Font(9.25f, FontStyle.Bold), ForeColor = Theme.TextSecondary, BackColor = Color.White, Margin = new Padding(0, 8, 8, 0) });
        var folderCombo = Ui.ComboBox(m.Units.Select(u => $"{u.LogicalPath}（{u.OwnerNodeId}）"), 360);
        folderCombo.Margin = new Padding(0, 4, 10, 0);
        var selected = m.Units.FirstOrDefault(u => u.Id == _selectedUnitId) ?? m.Units.FirstOrDefault();
        _selectedUnitId = selected?.Id;
        if (selected is not null) folderCombo.SelectedIndex = Math.Max(0, m.Units.FindIndex(u => u.Id == selected.Id));
        folderCombo.SelectedIndexChanged += (_, _) =>
        {
            if (folderCombo.SelectedIndex >= 0 && folderCombo.SelectedIndex < m.Units.Count)
            {
                _selectedUnitId = m.Units[folderCombo.SelectedIndex].Id;
                RefreshData();
            }
        };
        top.Controls.Add(folderCombo);
        if (selected is not null)
        {
            var perm = m.Permissions.FirstOrDefault(p => p.UnitId == selected.Id);
            var canEdit = Session.Can(ManagementAction.EditPermissions);
            top.Controls.Add(Ui.Label($"存放电脑：{selected.OwnerNodeId} · {(canEdit ? "可编辑，应用前会预览影响范围" : "当前角色只读")}", 8.75f, FontStyle.Regular, Theme.TextMuted));
        }

        var matrix = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 4, AutoScroll = true, BackColor = Color.White };
        matrix.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 46));
        matrix.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 42));
        matrix.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 34));
        matrix.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 24));
        matrix.RowCount = m.Members.Count(x => x.IsActive) + 1;
        for (int i = 0; i < matrix.RowCount; i++) matrix.RowStyles.Add(new RowStyle(SizeType.Absolute, i == 0 ? 34 : 42));
        matrix.Controls.Add(new Label { Text = "#", Font = Theme.Font(8.75f, FontStyle.Bold), ForeColor = Theme.TextSecondary, BackColor = Color.White, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft }, 0, 0);
        matrix.Controls.Add(new Label { Text = "成员", Font = Theme.Font(8.75f, FontStyle.Bold), ForeColor = Theme.TextSecondary, BackColor = Color.White, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft }, 1, 0);
        matrix.Controls.Add(new Label { Text = "访问权限", Font = Theme.Font(8.75f, FontStyle.Bold), ForeColor = Theme.TextSecondary, BackColor = Color.White, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft }, 2, 0);
        matrix.Controls.Add(new Label { Text = "说明", Font = Theme.Font(8.75f, FontStyle.Bold), ForeColor = Theme.TextSecondary, BackColor = Color.White, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft }, 3, 0);

        if (selected is not null)
        {
            var permission = m.Permissions.FirstOrDefault(p => p.UnitId == selected.Id);
            var canEdit = Session.Can(ManagementAction.EditPermissions);
            int row = 1;
            foreach (var member in m.Members.Where(x => x.IsActive))
            {
                matrix.Controls.Add(new Label { Text = row.ToString(), Font = Theme.Font(9f), ForeColor = Theme.TextMuted, BackColor = Color.White, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft }, 0, row);
                matrix.Controls.Add(new Label { Text = $"{member.DisplayName}（{Formatting.Role(member.Role)}）", Font = Theme.Font(9.25f), ForeColor = Theme.TextPrimary, BackColor = Color.White, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft }, 1, row);
                var combo = Ui.ComboBox(new[] { "禁止", "只读", "编辑", "管理" }, 120);
                combo.Dock = DockStyle.Left;
                combo.Margin = new Padding(0, 6, 0, 4);
                var current = permission?.GetAccess(member.Id) ?? AccessLevel.Deny;
                combo.SelectedIndex = (int)current;
                combo.Enabled = canEdit;
                _permissionCombos[member.Id] = combo;
                matrix.Controls.Add(combo, 2, row);
                var note = member.Role == MemberRole.Master ? "主用户通常保留管理权限" : current switch
                {
                    AccessLevel.Manage => "可修改该目录权限",
                    AccessLevel.Edit => "可新建、修改、删除文件",
                    AccessLevel.ReadOnly => "只能浏览与打开",
                    _ => "不可访问"
                };
                matrix.Controls.Add(new Label { Text = note, Font = Theme.Font(8.5f), ForeColor = Theme.TextMuted, BackColor = Color.White, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft }, 3, row);
                row++;
            }
        }

        var bottom = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.LeftToRight, WrapContents = false, BackColor = Color.White, Padding = new Padding(0, 8, 0, 0) };
        var preview = Ui.PrimaryButton("预览变更", 104);
        preview.Click += (_, _) => PreviewPermissionChanges(m);
        var apply = Ui.SecondaryButton("应用权限", 104);
        apply.Click += (_, _) => ApplyPermissions(m);
        preview.Enabled = apply.Enabled = Session.Can(ManagementAction.EditPermissions);
        bottom.Controls.Add(preview);
        bottom.Controls.Add(apply);
        bottom.Controls.Add(Ui.Label("应用后会按成员账号逐节点重建 NTFS 权限；不复制源机 SID。", 8.5f, FontStyle.Regular, Theme.TextMuted));

        root.Controls.Add(top, 0, 0);
        root.Controls.Add(matrix, 0, 1);
        root.Controls.Add(bottom, 0, 2);
        card.Controls.Add(root);
        return card;
    }

    private Dictionary<string, AccessLevel> CollectPermissions()
    {
        var result = new Dictionary<string, AccessLevel>();
        foreach (var (memberId, combo) in _permissionCombos)
            result[memberId] = (AccessLevel)Math.Clamp(combo.SelectedIndex, 0, 3);
        return result;
    }

    private void PreviewPermissionChanges(ClusterManifest m)
    {
        if (_selectedUnitId is null) return;
        var changes = ManifestService.PreviewPermissions(m, _selectedUnitId, CollectPermissions());
        using var dialog = new PermissionPreviewDialog(changes);
        dialog.ShowDialog(Host);
    }

    private void ApplyPermissions(ClusterManifest m)
    {
        if (_selectedUnitId is null) return;
        var desired = CollectPermissions();
        var changes = ManifestService.PreviewPermissions(m, _selectedUnitId, desired);
        if (changes.Count == 0)
        {
            Host.ShowToast("权限没有变化。", "info");
            return;
        }
        using (var dialog = new PermissionPreviewDialog(changes, applyMode: true))
        {
            if (dialog.ShowDialog(Host) != DialogResult.OK) return;
        }
        try
        {
            ManifestService.ApplyPermissionChanges(m, _selectedUnitId, desired, Session.ActiveMember!);
            Session.Save();
            Host.ShowToast("权限变更已保存到清单；将在节点同步时重建 NTFS 权限。", "success");
            Host.RefreshAll();
        }
        catch (Exception ex)
        {
            Host.ShowToast("应用失败：" + ex.Message, "danger");
        }
    }

    private void AddMember()
    {
        var m = Session.Manifest;
        if (m is null) return;
        if (!Session.Can(ManagementAction.InviteMember))
        {
            Host.ShowToast("当前角色无权添加成员。", "warning");
            return;
        }
        using var dialog = new MemberEditDialog(Session.ActiveMember?.Role == MemberRole.Master);
        if (dialog.ShowDialog(Host) != DialogResult.OK) return;
        try
        {
            ManifestService.AddMember(m, dialog.DisplayName, dialog.WindowsAccount, dialog.Role, Session.ActiveMember!);
            Session.Save();
            Host.ShowToast($"已添加成员 {dialog.DisplayName}。", "success");
            Host.RefreshAll();
        }
        catch (Exception ex)
        {
            Host.ShowToast(ex.Message, "danger");
        }
    }

    private void ToggleDeputy()
    {
        var m = Session.Manifest;
        if (m is null || _selectedMemberId is null) return;
        var target = m.Members.FirstOrDefault(x => x.Id == _selectedMemberId);
        if (target is null) return;
        var newRole = target.Role == MemberRole.DeputyAdmin ? MemberRole.Member : MemberRole.DeputyAdmin;
        try
        {
            ManifestService.SetRole(m, target.Id, newRole, Session.ActiveMember!);
            Session.Save();
            Host.ShowToast($"{target.DisplayName} 的角色已调整为 {Formatting.Role(newRole)}。", "success");
            Host.RefreshAll();
        }
        catch (Exception ex)
        {
            Host.ShowToast(ex.Message, "warning");
        }
    }

    private void ToggleActive()
    {
        var m = Session.Manifest;
        if (m is null || _selectedMemberId is null) return;
        var target = m.Members.FirstOrDefault(x => x.Id == _selectedMemberId);
        if (target is null) return;
        try
        {
            ManifestService.SetMemberActive(m, target.Id, !target.IsActive, Session.ActiveMember!);
            Session.Save();
            Host.ShowToast(target.IsActive ? $"已启用 {target.DisplayName}。" : $"已停用 {target.DisplayName}。", "success");
            Host.RefreshAll();
        }
        catch (Exception ex)
        {
            Host.ShowToast(ex.Message, "warning");
        }
    }

    private void RemoveSelected()
    {
        var m = Session.Manifest;
        if (m is null || _selectedMemberId is null) return;
        var target = m.Members.FirstOrDefault(x => x.Id == _selectedMemberId);
        if (target is null) return;
        if (!Host.Confirm("移除成员", $"确定移除 {target.DisplayName}？将同时删除其在所有文件夹上的权限，但不会删除任何业务文件。")) return;
        try
        {
            ManifestService.RemoveMember(m, target.Id, Session.ActiveMember!);
            _selectedMemberId = null;
            Session.Save();
            Host.ShowToast($"已移除 {target.DisplayName}。", "success");
            Host.RefreshAll();
        }
        catch (Exception ex)
        {
            Host.ShowToast(ex.Message, "warning");
        }
    }
}