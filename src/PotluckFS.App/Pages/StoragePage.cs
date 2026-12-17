using PotluckFS.App.Dialogs;
using PotluckFS.App.UIControls;
using PotluckFS.Core.Models;
using PotluckFS.Core.Services;
using PotluckFS.Windows;

namespace PotluckFS.App.Pages;

public sealed class StoragePage : PageBase
{
    private string? _selectedUnitId;
    private string? _selectedMigrationId;
    private RoundedButton? _migrateButton;
    private RoundedButton? _releaseButton;

    public StoragePage(AppSession session, MainForm host) : base(session, host) { }

    public override void RefreshData()
    {
        ClearBlocks();
        var m = Session.Manifest;
        if (m is null) return;

        var header = Header("存储与迁移", "当前版本迁移仅做“复制到目标位置并校验”，不切换映射、不删除源文件；源空间释放功能已停用",
            Ui.SecondaryButton("刷新", 82));
        var refresh = header.Controls.OfType<FlowLayoutPanel>().SelectMany(f => f.Controls.OfType<RoundedButton>()).FirstOrDefault();
        if (refresh is not null) refresh.Click += (_, _) => { Session.Load(); Host.RefreshAll(); };
        AddBlock(header, 12);
        AddBlock(BuildNodeCards(m), 14);
        AddBlock(BuildUnitsCard(m), 14);
        AddBlock(BuildHistoryCard(m), 0);
    }

    private Control BuildNodeCards(ClusterManifest m)
    {
        int count = Math.Max(1, m.Nodes.Count);
        var table = new TableLayoutPanel { Height = 124, ColumnCount = count, RowCount = 1, BackColor = Color.Transparent, Margin = new Padding(0) };
        for (int i = 0; i < count; i++) table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f / count));
        int col = 0;
        foreach (var node in m.Nodes)
        {
            var card = new CardPanel { Dock = DockStyle.Fill, Margin = new Padding(5, 0, 5, 0), Padding = new Padding(14, 10, 14, 8) };
            var stack = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, BackColor = Color.White };
            var titleRow = new FlowLayoutPanel { AutoSize = true, WrapContents = false, BackColor = Color.White };
            titleRow.Controls.Add(new Label { Text = node.Id, AutoSize = true, Font = Theme.Font(9.5f, FontStyle.Bold), ForeColor = Theme.TextPrimary, BackColor = Color.White, Margin = new Padding(0, 0, 6, 0) });
            titleRow.Controls.Add(new Label { Text = node.IsOnline ? "● 在线" : "○ 离线", AutoSize = true, Font = Theme.Font(8f, FontStyle.Bold), ForeColor = node.IsOnline ? Theme.Success : Theme.Danger, BackColor = Color.White });
            stack.Controls.Add(titleRow);
            var bar = new Panel { Width = 150, Height = 8, BackColor = Color.FromArgb(0xE8, 0xEE, 0xF6) };
            int percent = node.TotalBytes > 0 ? Math.Min(100, (int)(node.UsedBytes * 100 / node.TotalBytes)) : 0;
            var fill = new Panel { Height = 8, Width = Math.Max(4, (int)(150 * percent / 100.0)), BackColor = node.IsOnline ? Theme.Primary : Theme.TextMuted, Dock = DockStyle.Left };
            bar.Controls.Add(fill);
            bar.Resize += (_, _) => fill.Width = Math.Max(4, (int)(bar.Width * percent / 100.0));
            stack.Controls.Add(bar);
            stack.Controls.Add(new Label { Text = $"{Formatting.Bytes(node.UsedBytes)} / {Formatting.Bytes(node.TotalBytes)} · {percent}%", AutoSize = true, Font = Theme.Font(8.25f), ForeColor = Theme.TextSecondary, BackColor = Color.White, Margin = new Padding(0, 2, 0, 0) });
            card.Controls.Add(stack);
            table.Controls.Add(card, col++, 0);
        }
        return table;
    }

    private CardPanel BuildUnitsCard(ClusterManifest m)
    {
        var card = new CardPanel { Height = 342, Padding = new Padding(18, 14, 18, 12) };
        var top = new TableLayoutPanel { Dock = DockStyle.Top, Height = 38, ColumnCount = 2, BackColor = Color.White };
        top.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        top.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        top.Controls.Add(Ui.Label("存储单元", 11f, FontStyle.Bold), 0, 0);
        var canMigrate = Session.Can(ManagementAction.Migrate);
        var actions = new FlowLayoutPanel { AutoSize = false, Width = 570, Height = 34, FlowDirection = FlowDirection.LeftToRight, WrapContents = false, BackColor = Color.White };
        var registerButton = Ui.SecondaryButton("新增/登记共享文件夹", 164);
        registerButton.Height = 32;
        registerButton.Enabled = canMigrate && !m.IsDemo;
        registerButton.Click += (_, _) => OpenRegisterFolder();
        var joinButton = Ui.SecondaryButton("导出加入配置包", 144);
        joinButton.Height = 32;
        joinButton.Enabled = Session.Can(ManagementAction.ExportImportConfig) && !m.IsDemo;
        joinButton.Click += (_, _) => ExportJoinPackage();
        actions.Controls.Add(registerButton);
        actions.Controls.Add(joinButton);
        _migrateButton = Ui.PrimaryButton("复制到目标电脑（仅校验）", 180);
        _migrateButton.Height = 32;
        _migrateButton.Enabled = canMigrate && !m.IsDemo;
        _migrateButton.Click += (_, _) => OpenMigration();
        actions.Controls.Add(_migrateButton);
        if (!canMigrate) actions.Controls.Add(Ui.Badge("仅主用户/副管理员可管理文件夹", "muted"));
        top.Controls.Add(actions, 1, 0);

        var grid = new SmoothGrid { Dock = DockStyle.Fill };
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "逻辑路径", FillWeight = 32 });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "存放电脑", FillWeight = 12 });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "大小 / 文件数", FillWeight = 20 });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "备份保护", FillWeight = 14 });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "版本", FillWeight = 8 });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "映射状态", FillWeight = 14 });

        if (m.Units.All(u => u.Id != _selectedUnitId)) _selectedUnitId = m.Units.FirstOrDefault()?.Id;
        foreach (var unit in m.Units)
        {
            var node = m.Nodes.FirstOrDefault(n => n.Id == unit.OwnerNodeId);
            var protection = unit.Protection switch
            {
                ProtectionStatus.Protected => "✓ 已保护",
                ProtectionStatus.Stale => $"⚠ {unit.UnbackedUpChanges} 个修改未备份",
                _ => "✕ 未配置备份"
            };
            var mapping = node is null ? "未知" : !AppPaths.IsLocalNode(node) ? (node.IsOnline ? "由存放机同步" : "存放机离线") : node.PendingMappings > 0 ? $"{node.PendingMappings} 个待同步" : "已同步";
            int row = grid.Rows.Add(unit.LogicalPath, unit.OwnerNodeId, $"{Formatting.Bytes(unit.SizeBytes)} / {unit.FileCount:N0}", protection, $"v{unit.Generation}", mapping);
            grid.Rows[row].Tag = unit.Id;
            grid.Rows[row].Cells[3].Style.ForeColor = unit.Protection == ProtectionStatus.Protected ? Theme.Success : unit.Protection == ProtectionStatus.Stale ? Theme.Warning : Theme.Danger;
            grid.Rows[row].Cells[5].Style.ForeColor = mapping == "已同步" ? Theme.TextSecondary : Theme.Warning;
        }
        SelectRow(grid, _selectedUnitId);
        grid.SelectionChanged += (_, _) =>
        {
            if (grid.SelectedRows.Count == 0) return;
            _selectedUnitId = grid.SelectedRows[0].Tag as string;
        };
        grid.CellDoubleClick += (_, e) => { if (e.RowIndex >= 0 && canMigrate) OpenMigration(); };
        card.Controls.Add(grid);
        card.Controls.Add(top);
        return card;
    }

    private CardPanel BuildHistoryCard(ClusterManifest m)
    {
        var card = new CardPanel { Height = 312, Padding = new Padding(18, 14, 18, 12) };
        var top = new TableLayoutPanel { Dock = DockStyle.Top, Height = 40, ColumnCount = 2, BackColor = Color.White };
        top.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        top.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        top.Controls.Add(Ui.Label("迁移历史", 11f, FontStyle.Bold), 0, 0);
        var actions = new FlowLayoutPanel { AutoSize = false, Width = 270, Height = 34, FlowDirection = FlowDirection.LeftToRight, WrapContents = false, BackColor = Color.White };
        _releaseButton = Ui.SecondaryButton("源空间释放（已停用）", 152);
        _releaseButton.Height = 32;
        _releaseButton.Enabled = false;
        _releaseButton.Click += async (_, _) => await ReleaseSelected();
        var logButton = Ui.SecondaryButton("查看日志", 86);
        logButton.Height = 32;
        logButton.Click += (_, _) => OpenSelectedLog();
        actions.Controls.Add(_releaseButton);
        actions.Controls.Add(logButton);
        top.Controls.Add(actions, 1, 0);

        var grid = new SmoothGrid { Dock = DockStyle.Fill };
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "开始时间", FillWeight = 14 });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "文件夹", FillWeight = 26 });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "原 → 新", FillWeight = 14 });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "大小", FillWeight = 10 });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "校验/处理", FillWeight = 14 });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "结果", FillWeight = 10 });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "操作人", FillWeight = 8 });

        if (m.Migrations.All(x => x.Id != _selectedMigrationId)) _selectedMigrationId = m.Migrations.LastOrDefault()?.Id;
        foreach (var record in m.Migrations.OrderByDescending(x => x.StartedAt))
        {
            var verify = record.FullVerify ? "完整" : "快速";
            var retain = record.State == MigrationState.Copied ? " / 未切换" : " / 保留源";
            int row = grid.Rows.Add(Formatting.FullTime(record.StartedAt), record.LogicalPath, $"{record.FromNodeId} → {record.ToNodeId}", Formatting.Bytes(record.SizeBytes), verify + retain, Formatting.MigrationState(record.State), record.Actor);
            grid.Rows[row].Tag = record.Id;
            grid.Rows[row].Cells[5].Style.ForeColor = record.State switch
            {
                MigrationState.Completed => Theme.Success,
                MigrationState.Failed or MigrationState.RolledBack => Theme.Danger,
                MigrationState.AwaitingRelease => Theme.Warning,
                _ => Theme.Primary
            };
            if (!string.IsNullOrWhiteSpace(record.Message)) grid.Rows[row].Cells[5].ToolTipText = record.Message;
        }
        SelectRow(grid, _selectedMigrationId);
        grid.SelectionChanged += (_, _) =>
        {
            if (grid.SelectedRows.Count == 0) return;
            _selectedMigrationId = grid.SelectedRows[0].Tag as string;
            UpdateReleaseButton(m);
        };
        UpdateReleaseButton(m);
        card.Controls.Add(grid);
        card.Controls.Add(top);
        return card;
    }

    private static void SelectRow(SmoothGrid grid, string? id)
    {
        if (id is null) return;
        for (int i = 0; i < grid.Rows.Count; i++)
        {
            if ((string?)grid.Rows[i].Tag == id)
            {
                grid.Rows[i].Selected = true;
                grid.CurrentCell = grid.Rows[i].Cells[0];
                break;
            }
        }
    }

    private void UpdateReleaseButton(ClusterManifest m)
    {
        if (_releaseButton is null) return;
        var record = m.Migrations.FirstOrDefault(x => x.Id == _selectedMigrationId);
        _releaseButton.Enabled = false; // 源空间释放已全局停用
    }

    private void OpenMigration()
    {
        var m = Session.Manifest;
        if (m is null) return;
        var unit = m.Units.FirstOrDefault(u => u.Id == _selectedUnitId);
        if (unit is null)
        {
            Host.ShowToast("请先选择一个存储单元。", "warning");
            return;
        }
        if (!Session.Can(ManagementAction.Migrate))
        {
            Host.ShowToast("当前角色无权迁移文件夹。", "warning");
            return;
        }
        using var wizard = new MigrationWizardForm(Session, unit.Id);
        wizard.ShowDialog(Host);
        Host.RefreshAll();
    }

    private Task ReleaseSelected()
    {
        var m = Session.Manifest;
        if (m is null || _selectedMigrationId is null) return Task.CompletedTask;
        var record = m.Migrations.FirstOrDefault(x => x.Id == _selectedMigrationId);
        if (record is null || record.State != MigrationState.AwaitingRelease) return Task.CompletedTask;
        Host.ShowToast("当前版本已停用源空间释放与自动删除功能，源文件保持不变。请人工核对后处理。", "warning");
        Host.RefreshAll();
        return Task.CompletedTask;
    }

    private void OpenRegisterFolder()
    {
        var m = Session.Manifest;
        if (m is null) return;
        if (!Session.Can(ManagementAction.Migrate))
        {
            Host.ShowToast("当前角色无权新增/登记共享文件夹。", "warning");
            return;
        }
        var localNode = m.Nodes.FirstOrDefault(AppPaths.IsLocalNode);
        if (localNode is null)
        {
            Host.ShowToast("找不到当前电脑对应的节点记录，无法登记本机文件夹。请重新创建或加入共享。", "danger");
            return;
        }
        using var dialog = new RegisterFolderDialog(m, localNode);
        if (dialog.ShowDialog(Host) != DialogResult.OK) return;
        var warnings = new List<string>();
        try
        {
            Directory.CreateDirectory(dialog.PhysicalFolder);
            var stats = FileOps.GetStats(dialog.PhysicalFolder);
            var unit = ManifestService.AddStorageUnit(m, dialog.LogicalPath, localNode.Id, stats.TotalBytes, stats.FileCount, Session.ActiveMember!);
            unit.PhysicalPath = dialog.PhysicalFolder;
            var summary = $"“{unit.LogicalPath}”已登记（{stats.FileCount:N0} 个文件，{Formatting.Bytes(stats.TotalBytes)}）";

            if (!WindowsProcess.IsAdministrator())
            {
                localNode.UsedBytes = m.Units.Where(u => u.OwnerNodeId == localNode.Id).Sum(u => u.SizeBytes);
                ManifestService.AddLog(m, Session.ActiveMember!, "新增/登记共享文件夹", unit.LogicalPath, "成功", summary + "；等待管理员授权完成共享发布与映射");
                Session.Save();
                var keys = new List<string> { "mapping", "network" };
                if (m.Settings.AuditConfigured) keys.Add("audit");
                var request = new ElevatedRequest { Op = "fix", CheckKeys = keys };
                if (ElevatedHelper.RunElevated(request, out _, out var elevateError))
                {
                    var updated = Session.Store.Load();
                    if (updated is not null) Session.SetCluster(updated, ManifestService.GetMaster(updated));
                    Host.RefreshAll();
                    Host.ShowToast(summary + "，已通过管理员授权发布共享并建立映射。", "success");
                }
                else
                {
                    Host.RefreshAll();
                    Host.ShowToast(summary + "，但系统配置未完成：" + elevateError + "。可在“检查与修复”重试。", "warning");
                }
                return;
            }

            var acl = SecurityService.ApplyFolderAcl(dialog.PhysicalFolder, m, unit.Id);
            if (!acl.Success) warnings.Add("NTFS 权限未完全配置：" + acl.Detail);
            var master = ManifestService.GetMaster(m);
            var account = string.IsNullOrWhiteSpace(master?.WindowsAccount) ? WindowsProcess.CurrentUserAccount() : master.WindowsAccount;
            var publishName = $"PotluckFS-{unit.Id}";
            var share = SecurityService.ConfigureSmbShare(publishName, dialog.PhysicalFolder, account);
            if (share.Success) unit.ShareName = publishName;
            else warnings.Add("文件夹已登记，但共享发布失败（其他电脑暂时无法访问）：" + share.Detail);

            var links = SymbolicLinkService.ApplyAll(m);
            var failed = links.Where(l => !l.Success).ToList();
            localNode.PendingMappings = failed.Count;
            foreach (var fail in failed) warnings.Add($"入口映射失败：{fail.LinkPath}（{fail.Message}）");
            localNode.UsedBytes = m.Units.Where(u => u.OwnerNodeId == localNode.Id).Sum(u => u.SizeBytes);

            ManifestService.AddLog(m, Session.ActiveMember!, "新增/登记共享文件夹", unit.LogicalPath,
                warnings.Count == 0 ? "成功" : "部分成功",
                summary + (warnings.Count > 0 ? "；" + string.Join("；", warnings) : $"；已发布共享 {unit.ShareName}"));
            Session.Save();
            Host.RefreshAll();
            Host.ShowToast(warnings.Count == 0 ? summary + "，已发布共享。" : summary + "，但需处理：" + warnings[0], warnings.Count == 0 ? "success" : "warning");
        }
        catch (Exception ex)
        {
            Host.ShowToast("登记文件夹失败：" + ex.Message, "danger");
        }
    }

    private void ExportJoinPackage()
    {
        var m = Session.Manifest;
        if (m is null) return;
        if (!Session.Can(ManagementAction.ExportImportConfig))
        {
            Host.ShowToast("只有主用户可以导出加入配置包。", "warning");
            return;
        }
        using var dialog = new SaveFileDialog
        {
            Title = "导出加入配置包（发给要加入的电脑）",
            Filter = "PotluckFS 加入配置包 (*.json)|*.json",
            FileName = $"potluckfs-join-{DateTime.Now:yyyyMMdd-HHmmss}.json"
        };
        if (dialog.ShowDialog(Host) != DialogResult.OK) return;
        try
        {
            File.WriteAllText(dialog.FileName, JoinPackageService.Export(m));
            var nonMasterCount = m.Members.Count(x => x.IsActive && x.Role != MemberRole.Master);
            if (nonMasterCount == 0)
                Host.ShowToast("已导出配置包。注意：当前没有普通成员或副管理员，其他电脑打开配置包后无法选择身份；请先在“成员与权限”添加成员再重新导出。", "warning");
            else
                Host.ShowToast("已导出加入配置包。请把该文件发给要加入的电脑，由对方在“加入已有共享”中选择它。", "success");
        }
        catch (Exception ex)
        {
            Host.ShowToast("导出失败：" + ex.Message, "danger");
        }
    }

    private void OpenSelectedLog()
    {
        var m = Session.Manifest;
        var record = m?.Migrations.FirstOrDefault(x => x.Id == _selectedMigrationId);
        if (record is null) return;
        if (string.IsNullOrWhiteSpace(record.LogPath) || !File.Exists(record.LogPath))
        {
            MessageBox.Show(Host, $"当前记录说明：\n\n{record.Message}\n\n暂无日志文件（演示记录或未生成日志）。", "迁移记录", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("notepad.exe", $"\"{record.LogPath}\"") { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            Host.ShowToast("无法打开日志：" + ex.Message, "warning");
        }
    }
}