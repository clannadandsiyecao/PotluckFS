using PotluckFS.App.UIControls;
using PotluckFS.Core.Models;
using PotluckFS.Core.Services;
using PotluckFS.Windows;

namespace PotluckFS.App.Pages;

public sealed class CheckPage : PageBase
{
    public CheckPage(AppSession session, MainForm host) : base(session, host) { }

    public override void RefreshData()
    {
        ClearBlocks();
        var m = Session.Manifest;
        if (m is null) return;
        var checks = HealthCheckService.Evaluate(m);
        m.LastChecks = checks;
        bool canRepair = Session.Can(ManagementAction.Repair);

        var header = Header("检查与修复", "检查共享、目录映射、审计、备份、计划任务与凭据；修复只改配置与映射，不碰业务文件",
            Ui.SecondaryButton("重新检查", 96),
            Ui.SecondaryButton("导出配置", 96),
            Ui.SecondaryButton("导入配置", 96),
            Ui.PrimaryButton("一键修复全部", 116));
        var buttons = header.Controls.OfType<FlowLayoutPanel>().SelectMany(f => f.Controls.OfType<RoundedButton>()).ToList();
        if (buttons.Count >= 4)
        {
            buttons[0].Click += (_, _) =>
            {
                m.LastChecks = HealthCheckService.Evaluate(m);
                Session.Save();
                Host.ShowToast("检查完成。", "success");
                Host.RefreshAll();
            };
            buttons[1].Click += (_, _) => ExportConfig();
            buttons[2].Click += (_, _) => ImportConfig();
            buttons[3].Enabled = canRepair;
            buttons[3].Click += (_, _) => FixAll();
        }
        AddBlock(header, 12);

        int ok = checks.Count(c => c.Severity == CheckSeverity.Ok);
        int warn = checks.Count(c => c.Severity == CheckSeverity.Warning);
        int error = checks.Count(c => c.Severity == CheckSeverity.Error);
        var summary = summaryCard(ok, warn, error, canRepair);
        AddBlock(summary, 14);

        var listCard = new CardPanel { Height = Math.Max(200, checks.Count * 86 + 32), Padding = new Padding(18, 12, 18, 12) };
        var stack = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, BackColor = Color.White, AutoScroll = true };
        foreach (var check in checks) stack.Controls.Add(BuildCheckRow(check, m, canRepair));
        stack.Resize += (_, _) =>
        {
            int width = Math.Max(520, stack.ClientSize.Width - 22);
            stack.SuspendLayout();
            foreach (Control c in stack.Controls) c.Width = width;
            stack.ResumeLayout();
        };
        listCard.Controls.Add(stack);
        AddBlock(listCard, 14);

        AddBlock(BuildScopeCard(), 14);
        AddBlock(BuildLogCard(m), 0);
    }

    private static string Capitalize(string s) => s;

    private CardPanel summaryCard(int ok, int warn, int error, bool canRepair)
    {
        var card = new CardPanel { Height = 82, Padding = new Padding(20, 12, 20, 10) };
        var flow = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.LeftToRight, WrapContents = false, BackColor = Color.White };
        flow.Controls.Add(new Label { Text = error == 0 && warn == 0 ? "✓ 所有检查通过" : error > 0 ? "✕ 存在需要处理的问题" : "⚠ 存在提醒项", AutoSize = true, Font = Theme.Font(12f, FontStyle.Bold), ForeColor = error > 0 ? Theme.Danger : warn > 0 ? Theme.Warning : Theme.Success, BackColor = Color.White, Margin = new Padding(0, 4, 20, 0) });
        flow.Controls.Add(new Label { Text = $"通过 {ok} 项", AutoSize = true, Font = Theme.Font(9.25f, FontStyle.Bold), ForeColor = Theme.Success, BackColor = Color.White, Margin = new Padding(0, 8, 16, 0) });
        flow.Controls.Add(new Label { Text = $"提醒 {warn} 项", AutoSize = true, Font = Theme.Font(9.25f, FontStyle.Bold), ForeColor = Theme.Warning, BackColor = Color.White, Margin = new Padding(0, 8, 16, 0) });
        flow.Controls.Add(new Label { Text = $"问题 {error} 项", AutoSize = true, Font = Theme.Font(9.25f, FontStyle.Bold), ForeColor = Theme.Danger, BackColor = Color.White, Margin = new Padding(0, 8, 16, 0) });
        flow.Controls.Add(new Label { Text = canRepair ? "修复前会显示将要执行的变更" : "当前角色只能查看检查结果，不能执行修复", AutoSize = true, Font = Theme.Font(8.75f), ForeColor = Theme.TextSecondary, BackColor = Color.White, Margin = new Padding(0, 8, 0, 0) });
        card.Controls.Add(flow);
        return card;
    }

    private CardPanel BuildCheckRow(CheckResult check, ClusterManifest m, bool canRepair)
    {
        Color fore = check.Severity == CheckSeverity.Ok ? Theme.Success : check.Severity == CheckSeverity.Warning ? Theme.Warning : Theme.Danger;
        Color soft = check.Severity == CheckSeverity.Ok ? Theme.SuccessSoft : check.Severity == CheckSeverity.Warning ? Theme.WarningSoft : Theme.DangerSoft;
        string glyph = check.Severity == CheckSeverity.Ok ? "✓" : check.Severity == CheckSeverity.Warning ? "!" : "✕";
        var row = new CardPanel
        {
            Width = 880,
            Height = 78,
            Margin = new Padding(0, 0, 0, 8),
            Padding = new Padding(12, 8, 10, 8),
            FillColor = Color.FromArgb(0xFB, 0xFC, 0xFE),
            BackColor = Color.FromArgb(0xFB, 0xFC, 0xFE),
            BorderColor = Theme.Border
        };
        var table = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 4, RowCount = 1, BackColor = row.FillColor };
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 38));
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        table.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 86));

        var icon = new Label { Text = glyph, Font = Theme.Font(12f, FontStyle.Bold), ForeColor = fore, BackColor = soft, TextAlign = ContentAlignment.MiddleCenter, Dock = DockStyle.Fill, Margin = new Padding(4, 10, 4, 10) };
        var textPanel = new Panel { Dock = DockStyle.Fill, BackColor = row.FillColor };
        var title = new Label { Text = check.Title, AutoSize = true, Font = Theme.Font(9.5f, FontStyle.Bold), ForeColor = Theme.TextPrimary, BackColor = row.FillColor, Location = new Point(0, 2) };
        var detail = new Label { Text = check.Detail, AutoSize = false, Width = 510, Height = 20, AutoEllipsis = true, Font = Theme.Font(8.75f), ForeColor = Theme.TextSecondary, BackColor = row.FillColor, Location = new Point(0, 24) };
        detail.MouseHover += (_, _) => toolTip.SetToolTip(detail, check.Detail);
        var suggestion = new Label { Text = string.IsNullOrWhiteSpace(check.Suggestion) ? string.Empty : check.Suggestion, AutoSize = false, Width = 540, Height = 16, AutoEllipsis = true, Font = Theme.Font(8f), ForeColor = Theme.TextMuted, BackColor = row.FillColor, Location = new Point(0, 44) };
        textPanel.Resize += (_, _) =>
        {
            int width = Math.Max(120, textPanel.ClientSize.Width - 8);
            detail.Width = width;
            suggestion.Width = width;
        };
        textPanel.Controls.Add(title);
        textPanel.Controls.Add(detail);
        textPanel.Controls.Add(suggestion);

        var statusBadge = new Label { Text = check.Severity == CheckSeverity.Ok ? "正常" : check.Severity == CheckSeverity.Warning ? "提醒" : "需处理", AutoSize = true, Font = Theme.Font(8.25f, FontStyle.Bold), ForeColor = fore, BackColor = soft, Padding = new Padding(7, 3, 7, 3), Margin = new Padding(0, 12, 8, 0), Anchor = AnchorStyles.Top | AnchorStyles.Right };

        var actionCell = new Panel { Dock = DockStyle.Fill, BackColor = row.FillColor };
        if (check.Fixable && !string.IsNullOrWhiteSpace(check.FixAction))
        {
            var button = Ui.SecondaryButton(check.FixAction.StartsWith("fix-") ? "修复" : check.FixAction == "backup-now" ? "备份" : "处理", 78);
            button.Height = 32;
            button.Location = new Point(0, 14);
            button.Enabled = canRepair;
            button.Click += (_, _) => HandleFix(check);
            actionCell.Controls.Add(button);
        }
        else
        {
            actionCell.Controls.Add(new Label { Text = "—", AutoSize = true, ForeColor = Theme.TextMuted, BackColor = row.FillColor, Location = new Point(32, 24) });
        }

        table.Controls.Add(icon, 0, 0);
        table.Controls.Add(textPanel, 1, 0);
        table.Controls.Add(statusBadge, 2, 0);
        table.Controls.Add(actionCell, 3, 0);
        row.Controls.Add(table);
        return row;
    }

    private readonly ToolTip toolTip = new();

    private void HandleFix(CheckResult check)
    {
        var m = Session.Manifest;
        if (m is null) return;
        if (check.FixAction == "open-backup-settings" || check.FixAction == "backup-now")
        {
            Host.Navigate(PageKind.Recovery);
            return;
        }
        if (!Session.Can(ManagementAction.Repair))
        {
            Host.ShowToast("当前角色无权修复。", "warning");
            return;
        }
        var actionDescription = check.FixAction switch
        {
            "fix-share" => "将在本机把实际登记的共享文件夹发布为 SMB 共享（需要管理员权限；不会共享整个磁盘或修改业务文件），并按实际结果显示成败。",
            "fix-mapping" => "将重新同步本机的统一访问入口映射（不改动业务文件），并按实际结果显示成败。",
            "fix-audit" => "将尝试在本机启用文件系统审核策略并重建本机存放目录的 SACL（需要管理员权限；失败会如实提示）。",
            "fix-tasks" => "将在本机注册同步任务；备份/归档任务仅在已启用对应功能时注册（需要相应权限；失败会如实提示）。",
            _ => "将执行配置修复。"
        };
        if (!Host.Confirm("确认修复：" + check.Title, actionDescription + "\n\n不会删除、移动或修改任何业务文件。")) return;
        try
        {
            if (!WindowsProcess.IsAdministrator())
            {
                var request = new ElevatedRequest { Op = "fix", CheckKeys = new List<string> { check.Key } };
                if (!ElevatedHelper.RunElevated(request, out _, out var elevateError))
                {
                    Host.ShowToast("修复未完成：" + elevateError, "warning");
                    return;
                }
                ReloadAfterElevated();
                m = Session.Manifest ?? m;
            }
            else
            {
                RealFixService.Apply(m, check.Key, Session.ActiveMember!);
                Session.Save();
            }
            var latest = HealthCheckService.Evaluate(m).FirstOrDefault(c => c.Key == check.Key) ?? check;
            var ok = latest.Severity == CheckSeverity.Ok;
            Host.ShowToast($"{check.Title}：{(ok ? "已修复并通过重新检测。" : "仍未通过检测。" + latest.Detail)}", ok ? "success" : "warning");
            Host.RefreshAll();
        }
        catch (Exception ex)
        {
            Host.ShowToast("修复失败：" + ex.Message, "danger");
        }
    }

    private void FixAll()
    {
        var m = Session.Manifest;
        if (m is null) return;
        if (!Session.Can(ManagementAction.Repair))
        {
            Host.ShowToast("当前角色无权修复。", "warning");
            return;
        }
        var fixable = HealthCheckService.Evaluate(m).Where(c => c.Fixable && c.FixAction.StartsWith("fix-")).ToList();
        if (fixable.Count == 0)
        {
            Host.ShowToast("没有可自动修复的项。", "info");
            return;
        }
        var list = string.Join("\n", fixable.Select(c => "• " + c.Title));
        if (!Host.Confirm("一键修复全部", $"将修复以下 {fixable.Count} 项：\n{list}\n\n只修改共享、映射、ACL/SACL、计划任务与状态记录，不碰业务文件。")) return;
        int done = 0;
        var keys = fixable.Select(c => c.Key).ToList();
        if (!WindowsProcess.IsAdministrator())
        {
            var request = new ElevatedRequest { Op = "fix", CheckKeys = keys };
            if (!ElevatedHelper.RunElevated(request, out _, out var elevateError))
            {
                Host.ShowToast("一键修复未完成：" + elevateError, "warning");
                return;
            }
            ReloadAfterElevated();
            m = Session.Manifest ?? m;
        }
        else
        {
            foreach (var check in fixable)
            {
                try
                {
                    RealFixService.Apply(m, check.Key, Session.ActiveMember!);
                }
                catch { }
            }
            Session.Save();
        }
        var finalChecks = HealthCheckService.Evaluate(m);
        foreach (var check in fixable)
        {
            if (finalChecks.FirstOrDefault(c => c.Key == check.Key)?.Severity == CheckSeverity.Ok) done++;
        }
        Host.ShowToast($"修复并通过重新检测 {done}/{fixable.Count} 项；其余项仍存在，请按提示人工处理。", done == fixable.Count ? "success" : "warning");
        Host.RefreshAll();
    }

    private void ReloadAfterElevated()
    {
        var updated = Session.Store.Load();
        if (updated is null) return;
        var activeId = Session.ActiveMember?.Id;
        var member = updated.Members.FirstOrDefault(x => x.Id == activeId && x.IsActive) ?? ManifestService.GetMaster(updated);
        Session.SetCluster(updated, member);
    }

    private CardPanel BuildScopeCard()
    {
        var card = new CardPanel { Height = 120, Padding = new Padding(20, 14, 20, 12) };
        var stack = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, BackColor = Color.White };
        stack.Controls.Add(Ui.Label("修复范围与边界", 10.5f, FontStyle.Bold));
        stack.Controls.Add(Ui.Label("• 只改共享、目录映射、NTFS ACL/SACL、审核策略、计划任务与配置状态；不删除、不覆盖业务文件。", 9f, FontStyle.Regular, Theme.TextSecondary));
        stack.Controls.Add(Ui.Label("• 修改其他电脑的共享/权限需要该节点管理员账号；无权限时会如实提示失败，不静默跳过。", 9f, FontStyle.Regular, Theme.TextSecondary));
        stack.Controls.Add(Ui.Label("• 配置导出用于换机恢复：只恢复配置，不覆盖现有文件；密码永不写入配置。", 9f, FontStyle.Regular, Theme.TextSecondary));
        card.Controls.Add(stack);
        return card;
    }

    private CardPanel BuildLogCard(ClusterManifest m)
    {
        var logs = m.ManagementLog.OrderByDescending(x => x.Timestamp).Take(6).ToList();
        var card = new CardPanel { Height = 238, Padding = new Padding(18, 12, 18, 12) };
        var top = new Panel { Dock = DockStyle.Top, Height = 28, BackColor = Color.White };
        top.Controls.Add(Ui.Label("最近管理操作", 10.5f, FontStyle.Bold));
        var grid = new SmoothGrid { Dock = DockStyle.Fill };
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "时间", FillWeight = 16 });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "操作人", FillWeight = 12 });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "动作", FillWeight = 16 });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "对象", FillWeight = 28 });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "结果", FillWeight = 10 });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "说明", FillWeight = 28 });
        foreach (var log in logs)
            grid.Rows.Add(Formatting.Time(log.Timestamp), log.ActorName, log.Action, log.Target, log.Result, log.Detail);
        card.Controls.Add(grid);
        card.Controls.Add(top);
        return card;
    }

    private void ExportConfig()
    {
        var m = Session.Manifest;
        if (m is null) return;
        if (!Session.Can(ManagementAction.ExportImportConfig))
        {
            Host.ShowToast("只有主用户可以导出配置。", "warning");
            return;
        }
        using var dialog = new SaveFileDialog { Filter = "PotluckFS 配置 (*.json)|*.json", FileName = $"potluckfs-config-{DateTime.Now:yyyyMMdd-HHmmss}.json" };
        if (dialog.ShowDialog(Host) != DialogResult.OK) return;
        try
        {
            ManifestService.ExportConfig(m, dialog.FileName);
            Host.ShowToast("配置已导出（不含明文密码）。", "success");
        }
        catch (Exception ex)
        {
            Host.ShowToast("导出失败：" + ex.Message, "danger");
        }
    }

    private void ImportConfig()
    {
        var m = Session.Manifest;
        if (m is null) return;
        if (!Session.Can(ManagementAction.ExportImportConfig))
        {
            Host.ShowToast("只有主用户可以导入配置。", "warning");
            return;
        }
        using var dialog = new OpenFileDialog { Filter = "PotluckFS 配置 (*.json)|*.json" };
        if (dialog.ShowDialog(Host) != DialogResult.OK) return;
        if (!Host.Confirm("导入配置（换机恢复）", "将恢复共享设置、成员与存储单元清单。\n只恢复配置，不会覆盖、删除或移动任何现有文件。\n是否继续？")) return;
        try
        {
            var imported = ManifestService.ImportConfig(dialog.FileName);
            Session.SetCluster(imported, ManifestService.GetMaster(imported));
            Host.ShowToast("配置已导入；现有文件未被改动。", "success");
            Host.RefreshAll();
        }
        catch (Exception ex)
        {
            Host.ShowToast("导入失败：" + ex.Message, "danger");
        }
    }
}