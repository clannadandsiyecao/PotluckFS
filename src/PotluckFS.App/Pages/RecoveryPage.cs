using PotluckFS.App.Dialogs;
using PotluckFS.App.UIControls;
using PotluckFS.Core.Models;
using PotluckFS.Core.Services;
using PotluckFS.Windows;

namespace PotluckFS.App.Pages;

public sealed class RecoveryPage : PageBase
{
    public RecoveryPage(AppSession session, MainForm host) : base(session, host) { }

    protected override void BuildData()
    {
        ClearBlocks();
        var m = Session.Manifest;
        if (m is null) return;
        var canRestore = Session.Can(ManagementAction.Restore);

        var header = Header("文件恢复中心", "显示真实保护状态：最后备份时间、未备份修改、任务状态与可用快照；共享文件夹删除不进桌面回收站",
            Ui.SecondaryButton("备份设置", 96),
            Ui.PrimaryButton("立即备份", 96));
        var buttons = header.Controls.OfType<FlowLayoutPanel>().SelectMany(f => f.Controls.OfType<RoundedButton>()).ToList();
        if (buttons.Count >= 2)
        {
            buttons[0].Enabled = Session.Can(ManagementAction.ConfigureBackup);
            buttons[0].Click += (_, _) => OpenBackupSettings();
            buttons[1].Enabled = canRestore;
            buttons[1].Click += async (_, _) => await RunBackupNow();
        }
        AddBlock(header, 12);

        if (!m.Backup.Enabled)
        {
            AddBlock(AlertCard(CheckSeverity.Error,
                "未配置备份 —— 误删或文件损坏将无法恢复",
                "共享文件夹里的删除不会进入桌面回收站；请立即配置备份目标与计划。",
                "配置备份", OpenBackupSettings), 12);
        }
        else if (m.Backup.LastSuccessAt is null)
        {
            AddBlock(AlertCard(CheckSeverity.Error,
                "备份已启用，但尚未成功运行过一次",
                "首次备份成功前，无法保证任何文件可恢复。",
                "立即备份", async () => await RunBackupNow()), 12);
        }
        else if (DateTimeOffset.Now - m.Backup.LastSuccessAt.Value > TimeSpan.FromHours(Math.Max(36, m.Backup.FrequencyHours + 12)))
        {
            AddBlock(AlertCard(CheckSeverity.Warning,
                "最近备份已超过计划间隔",
                $"最近成功备份：{Formatting.FullTime(m.Backup.LastSuccessAt)}，请检查备份计划任务是否运行。",
                "立即备份", async () => await RunBackupNow()), 12);
        }

        if (!canRestore)
        {
            AddBlock(AlertCard(CheckSeverity.Warning, "当前角色只能查看保护状态", "恢复与备份配置仅主用户 / 副管理员可操作。"), 12);
        }

        AddBlock(BuildSummary(m), 14);
        AddBlock(BuildUnitsCard(m), 14);
        AddBlock(BuildSnapshotsCard(m, canRestore), 0);
    }

    private Control BuildSummary(ClusterManifest m)
    {
        var table = new TableLayoutPanel { Dock = DockStyle.Fill, Height = 96, ColumnCount = 4, RowCount = 1, BackColor = Color.Transparent };
        for (int i = 0; i < 4; i++) table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25));
        string last = m.Backup.LastSuccessAt is null ? "从未成功" : Formatting.FullTime(m.Backup.LastSuccessAt);
        table.Controls.Add(MiniCard("备份状态", m.Backup.Enabled ? (m.Backup.LastSuccessAt is null ? "等待首次备份" : "已启用") : "未配置", m.Backup.Enabled ? Theme.Success : Theme.Danger), 0, 0);
        table.Controls.Add(MiniCard("最近成功备份", last, m.Backup.Enabled ? Theme.Primary : Theme.Danger), 1, 0);
        table.Controls.Add(MiniCard("未备份目录", m.Units.Count(u => u.Protection != ProtectionStatus.Protected).ToString(), m.Units.All(u => u.Protection == ProtectionStatus.Protected) ? Theme.Success : Theme.Warning), 2, 0);
        table.Controls.Add(MiniCard("备份目标", string.IsNullOrWhiteSpace(m.Backup.TargetPath) ? "未设置" : ShortPath(m.Backup.TargetPath), Theme.TextSecondary), 3, 0);
        return new Panel { Height = 104, BackColor = Color.Transparent, Controls = { table } };
    }

    private CardPanel MiniCard(string title, string value, Color accent)
    {
        var card = new CardPanel { Dock = DockStyle.Fill, Margin = new Padding(5), Padding = new Padding(14, 10, 12, 8) };
        var stack = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, BackColor = Color.White };
        stack.Controls.Add(Ui.Label(title, 8.5f, FontStyle.Regular, Theme.TextSecondary));
        var val = new Label { Text = value, AutoSize = true, Font = Theme.Font(10.5f, FontStyle.Bold), ForeColor = accent, BackColor = Color.White, MaximumSize = new Size(230, 0), Margin = new Padding(0, 4, 0, 0) };
        stack.Controls.Add(val);
        card.Controls.Add(stack);
        return card;
    }

    private static string ShortPath(string path) => path.Length <= 26 ? path : path[..12] + "…" + path[^11..];

    private CardPanel BuildUnitsCard(ClusterManifest m)
    {
        var card = new CardPanel { Height = 280, Padding = new Padding(18, 14, 18, 12) };
        var top = new TableLayoutPanel { Dock = DockStyle.Top, Height = 32, ColumnCount = 2, BackColor = Color.White };
        top.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        top.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        top.Controls.Add(Ui.Label("各文件夹保护状态", 11f, FontStyle.Bold), 0, 0);
        top.Controls.Add(Ui.Label($"计划：每 {m.Backup.FrequencyHours} 小时 · 每天 {m.Backup.BackupTimeHour:00}:00 · 保留 {m.Backup.RetentionDays} 天 · 上限 {m.Backup.SpaceCapGb} GB · 任务：{m.Backup.LastRunStatus}", 8.5f, FontStyle.Regular, Theme.TextMuted), 1, 0);

        var grid = new SmoothGrid { Dock = DockStyle.Fill };
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "文件夹", FillWeight = 32 });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "存放电脑", FillWeight = 12 });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "大小", FillWeight = 14 });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "保护状态", FillWeight = 20 });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "最近备份", FillWeight = 22 });
        foreach (var unit in m.Units)
        {
            var status = unit.Protection switch
            {
                ProtectionStatus.Protected => "✓ 已保护",
                ProtectionStatus.Stale => $"⚠ 之后有 {unit.UnbackedUpChanges} 个修改未备份",
                _ => "✕ 未配置备份（无可用版本）"
            };
            int row = grid.Rows.Add(unit.LogicalPath, unit.OwnerNodeId, Formatting.Bytes(unit.SizeBytes), status, Formatting.FullTime(unit.LastBackupAt));
            grid.Rows[row].Cells[3].Style.ForeColor = unit.Protection == ProtectionStatus.Protected ? Theme.Success : unit.Protection == ProtectionStatus.Stale ? Theme.Warning : Theme.Danger;
        }
        card.Controls.Add(grid);
        card.Controls.Add(top);
        return card;
    }

    private CardPanel BuildSnapshotsCard(ClusterManifest m, bool canRestore)
    {
        var card = new CardPanel { Height = 300, Padding = new Padding(18, 14, 18, 12) };
        var top = new TableLayoutPanel { Dock = DockStyle.Top, Height = 36, ColumnCount = 2, BackColor = Color.White };
        top.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        top.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        top.Controls.Add(Ui.Label("可用快照（双击浏览并恢复文件）", 11f, FontStyle.Bold), 0, 0);
        var refresh = Ui.GhostButton("刷新", 62);
        refresh.Click += (_, _) => RefreshData();
        top.Controls.Add(refresh, 1, 0);

        var snapshots = BackupService.ListSnapshots(m);
        var grid = new SmoothGrid { Dock = DockStyle.Fill };
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "快照时间", FillWeight = 20 });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "文件夹", FillWeight = 36 });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "大小", FillWeight = 12 });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "文件数", FillWeight = 12 });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "完整性", FillWeight = 12 });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "操作", FillWeight = 8 });
        foreach (var snapshot in snapshots)
        {
            int row = grid.Rows.Add(Formatting.FullTime(snapshot.Timestamp), snapshot.LogicalPath, Formatting.Bytes(snapshot.SizeBytes), snapshot.FileCount.ToString("N0"), snapshot.Verified ? "✓ 已校验" : "未验证", canRestore ? "恢复" : "只读");
            grid.Rows[row].Tag = snapshot;
            grid.Rows[row].Cells[4].Style.ForeColor = Theme.Success;
        }
        if (snapshots.Count == 0)
        {
            top.Controls.Add(Ui.Label("当前没有物理快照文件：点击“立即备份”生成第一个可恢复版本。", 8.75f, FontStyle.Regular, Theme.Warning));
        }
        grid.CellDoubleClick += (_, e) =>
        {
            if (e.RowIndex < 0 || grid.Rows[e.RowIndex].Tag is not BackupSnapshot snapshot) return;
            if (!canRestore)
            {
                Host.ShowToast("当前角色只能查看快照，不能恢复文件。", "warning");
                return;
            }
            using var dialog = new RestoreDialog(m, snapshot);
            if (dialog.ShowDialog(Host) == DialogResult.OK || dialog.Restored)
            {
                Session.Save();
                Host.RefreshAll();
            }
        };
        grid.CellClick += (_, e) =>
        {
            if (e.RowIndex < 0 || e.ColumnIndex != 5 || grid.Rows[e.RowIndex].Tag is not BackupSnapshot snapshot) return;
            if (!canRestore)
            {
                Host.ShowToast("当前角色只能查看快照，不能恢复文件。", "warning");
                return;
            }
            using var dialog = new RestoreDialog(m, snapshot);
            dialog.ShowDialog(Host);
            if (dialog.Restored)
            {
                Session.Save();
                Host.RefreshAll();
            }
        };
        card.Controls.Add(grid);
        card.Controls.Add(top);
        return card;
    }

    private void OpenBackupSettings()
    {
        var m = Session.Manifest;
        if (m is null) return;
        if (!Session.Can(ManagementAction.ConfigureBackup))
        {
            Host.ShowToast("当前角色无权配置备份。", "warning");
            return;
        }
        using var dialog = new BackupSettingsDialog(m);
        if (dialog.ShowDialog(Host) == DialogResult.OK)
        {
            if (m.Backup.Enabled)
            {
                try
                {
                    var exe = Environment.ProcessPath ?? Application.ExecutablePath;
                    ScheduledTaskService.RegisterDailyTask("Backup", exe, "--task backup", m.Backup.BackupTimeHour, highest: WindowsProcess.IsAdministrator());
                }
                catch { }
            }
            if (Session.ActiveMember is not null)
                ManifestService.AddLog(m, Session.ActiveMember, "修改备份设置", m.Backup.Enabled ? "已启用" : "已关闭", "成功", $"目标：{m.Backup.TargetPath}；每 {m.Backup.FrequencyHours} 小时");
            Session.Save();
            Host.ShowToast(m.Backup.Enabled ? "备份设置已保存。" : "备份已关闭：将持续显示红色告警。", m.Backup.Enabled ? "success" : "warning");
            Host.RefreshAll();
        }
    }

    private async Task RunBackupNow()
    {
        var m = Session.Manifest;
        if (m is null) return;
        if (!Session.Can(ManagementAction.BackupNow))
        {
            Host.ShowToast("当前角色无权执行备份。", "warning");
            return;
        }
        if (!m.Backup.Enabled)
        {
            Host.ShowToast("尚未配置备份，请先配置。", "warning");
            OpenBackupSettings();
            return;
        }
        Host.ShowToast("正在备份，请稍候…", "info");
        using var wait = new Form
        {
            Text = "正在备份", FormBorderStyle = FormBorderStyle.FixedDialog, StartPosition = FormStartPosition.CenterParent,
            ClientSize = new Size(360, 100), ShowInTaskbar = false, MaximizeBox = false, MinimizeBox = false, BackColor = Color.White
        };
        var label = new Label { Text = "正在复制并校验各存储单元，请稍候…", AutoSize = true, Location = new Point(24, 34), Font = Theme.Font(9.25f), ForeColor = Theme.TextPrimary, BackColor = Color.White };
        wait.Controls.Add(label);
        wait.Show(Host);
        Application.DoEvents();
        var result = await Task.Run(() => BackupService.RunBackupAsync(m, Session.Store, Session.ActiveMember, null));
        wait.Close();
        Host.ShowToast(result.Message, result.Success ? "success" : "danger");
        Session.Save();
        Host.RefreshAll();
    }
}