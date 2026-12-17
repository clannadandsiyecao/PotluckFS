using PotluckFS.App.UIControls;
using PotluckFS.Core.Models;
using PotluckFS.Core.Services;
using PotluckFS.Windows;

namespace PotluckFS.App.Pages;

public sealed class CheckPage : PageBase
{
    private bool _showAllChecks;
    public CheckPage(AppSession session, MainForm host) : base(session, host) { }

    protected override void BuildData()
    {
        ClearBlocks();
        var m = Session.Manifest;
        if (m is null) return;
        var checks = HealthCheckService.Evaluate(m);
        m.LastChecks = checks;
        bool canRepair = Session.Can(ManagementAction.Repair);

        var toggle = Ui.SecondaryButton(_showAllChecks ? "收起详细检查" : $"全部检查项（{checks.Count(c => !c.Ignored)}）", 150);
        toggle.Height = 32;
        toggle.Click += (_, _) => { _showAllChecks = !_showAllChecks; RefreshData(); };

        var header = Header("检查与修复", "默认只显示影响共享使用的问题；其余提醒收在“全部检查项”里，可逐项忽略，修复不碰业务文件",
            Ui.SecondaryButton("重新检查", 96), toggle, Ui.PrimaryButton("一键修复全部", 116));
        var buttons = header.Controls.OfType<FlowLayoutPanel>().SelectMany(f => f.Controls.OfType<RoundedButton>()).ToList();
        if (buttons.Count >= 3)
        {
            buttons[0].Click += (_, _) =>
            {
                m.LastChecks = HealthCheckService.Evaluate(m, forceRefreshEnvironment: true);
                Session.Save();
                Host.ShowToast("检查完成。", "success");
                Host.RefreshAll();
            };
            buttons[2].Enabled = canRepair;
            buttons[2].Click += (_, _) => FixAll();
        }
        AddBlock(header, 12);

        var activeChecks = checks.Where(c => !c.Ignored).ToList();
        var ignoredChecks = checks.Where(c => c.Ignored).ToList();
        var essentialIssues = activeChecks.Where(HealthCheckService.IsEssential).ToList();
        var optionalIssues = activeChecks.Where(c => c.Severity != CheckSeverity.Ok && !HealthCheckService.IsEssential(c)).ToList();
        var okChecks = activeChecks.Where(c => c.Severity == CheckSeverity.Ok).ToList();
        AddBlock(summaryCard(essentialIssues.Count, optionalIssues.Count, okChecks.Count, ignoredChecks.Count, canRepair), 14);

        if (essentialIssues.Count > 0)
        {
            AddBlock(BuildCheckList("需要处理", essentialIssues, m, canRepair), 14);
        }
        else
        {
            var okCard = new CardPanel { Height = 72, Padding = new Padding(20, 14, 20, 12) };
            var okText = "✓ 没有影响共享使用的问题。";
            if (optionalIssues.Count > 0)
                okText += $"另有 {optionalIssues.Count} 项可选提醒（不影响日常共享），需要时可点上方“全部检查项”查看或忽略。";
            okCard.Controls.Add(Ui.Label(okText, 9.25f, FontStyle.Regular, Theme.Success));
            AddBlock(okCard, 14);
        }

        if (!_showAllChecks)
        {
            if (optionalIssues.Count > 0)
                AddBlock(Ui.Label($"提示：还有 {optionalIssues.Count} 项可选提醒已收起，不会在首页打扰你；需要时可点“全部检查项”查看、修复或忽略。", 8.75f, FontStyle.Regular, Theme.TextMuted), 0);
            return;
        }

        if (optionalIssues.Count > 0)
            AddBlock(BuildCheckList("可选提醒（不影响日常共享，可忽略）", optionalIssues, m, canRepair), 14);
        if (okChecks.Count > 0)
            AddBlock(BuildCheckList($"已通过的检查（{okChecks.Count} 项）", okChecks, m, canRepair), 14);

        if (ignoredChecks.Count > 0)
        {
            var ignoredCard = new CardPanel { Height = Math.Min(420, 52 + ignoredChecks.Count * 74 + 24), Padding = new Padding(18, 12, 18, 12) };
            var ignoredStack = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, BackColor = Color.White, AutoScroll = true };
            ignoredStack.Controls.Add(Ui.Label($"已忽略的提醒（{ignoredChecks.Count} 项）", 10.5f, FontStyle.Bold));
            ignoredStack.Controls.Add(Ui.Label("这些项不再计入提醒数量，也不会出现在共享概况提示中；需要时可在右侧恢复。", 8.5f, FontStyle.Regular, Theme.TextMuted));
            foreach (var check in ignoredChecks) ignoredStack.Controls.Add(BuildIgnoredRow(check));
            ignoredStack.Resize += (_, _) =>
            {
                int width = Math.Max(520, ignoredStack.ClientSize.Width - 22);
                ignoredStack.SuspendLayout();
                foreach (Control c in ignoredStack.Controls) c.Width = width;
                ignoredStack.ResumeLayout();
            };
            ignoredCard.Controls.Add(ignoredStack);
            AddBlock(ignoredCard, 14);
        }

        var configRow = new FlowLayoutPanel { Height = 38, FlowDirection = FlowDirection.LeftToRight, WrapContents = false, BackColor = Color.Transparent };
        var export = Ui.SecondaryButton("导出配置", 96);
        export.Height = 32;
        export.Click += (_, _) => ExportConfig();
        var import = Ui.SecondaryButton("导入配置", 96);
        import.Height = 32;
        import.Click += (_, _) => ImportConfig();
        configRow.Controls.Add(export);
        configRow.Controls.Add(import);
        AddBlock(configRow, 12);
        AddBlock(BuildScopeCard(), 14);
        AddBlock(BuildLogCard(m), 0);
    }

    private CardPanel BuildCheckList(string title, List<CheckResult> list, ClusterManifest m, bool canRepair)
    {
        int height = Math.Min(640, 40 + Math.Max(1, list.Count) * 86 + 20);
        var card = new CardPanel { Height = height, Padding = new Padding(18, 12, 18, 12) };
        var stack = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, BackColor = Color.White, AutoScroll = true };
        stack.Controls.Add(Ui.Label(title, 10.5f, FontStyle.Bold));
        foreach (var check in list) stack.Controls.Add(BuildCheckRow(check, m, canRepair));
        stack.Resize += (_, _) =>
        {
            int width = Math.Max(520, stack.ClientSize.Width - 22);
            stack.SuspendLayout();
            foreach (Control c in stack.Controls) c.Width = width;
            stack.ResumeLayout();
        };
        card.Controls.Add(stack);
        return card;
    }

    private static string Capitalize(string s) => s;

    private CardPanel summaryCard(int mustFix, int optional, int ok, int ignored, bool canRepair)
    {
        var card = new CardPanel { Height = 82, Padding = new Padding(20, 12, 20, 10) };
        var flow = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.LeftToRight, WrapContents = false, BackColor = Color.White };
        flow.Controls.Add(new Label
        {
            Text = mustFix == 0 ? "✓ 共享可正常使用" : $"需处理 {mustFix} 项",
            AutoSize = true,
            Font = Theme.Font(12f, FontStyle.Bold),
            ForeColor = mustFix > 0 ? Theme.Danger : Theme.Success,
            BackColor = Color.White,
            Margin = new Padding(0, 4, 20, 0)
        });
        flow.Controls.Add(new Label { Text = $"可选提醒 {optional} 项", AutoSize = true, Font = Theme.Font(9.25f, FontStyle.Bold), ForeColor = optional > 0 ? Theme.Warning : Theme.TextMuted, BackColor = Color.White, Margin = new Padding(0, 8, 16, 0) });
        flow.Controls.Add(new Label { Text = $"已通过 {ok} 项", AutoSize = true, Font = Theme.Font(9.25f), ForeColor = Theme.TextSecondary, BackColor = Color.White, Margin = new Padding(0, 8, 16, 0) });
        if (ignored > 0)
            flow.Controls.Add(new Label { Text = $"已忽略 {ignored} 项", AutoSize = true, Font = Theme.Font(8.75f), ForeColor = Theme.TextMuted, BackColor = Color.White, Margin = new Padding(0, 8, 16, 0) });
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
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 140));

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
        if (check.Severity == CheckSeverity.Ok)
        {
            actionCell.Controls.Add(new Label { Text = "—", AutoSize = true, ForeColor = Theme.TextMuted, BackColor = row.FillColor, Location = new Point(56, 24) });
        }
        else
        {
            var actionFlow = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = false,
                BackColor = row.FillColor,
                Padding = new Padding(0, 12, 0, 0),
                Margin = new Padding(0)
            };
            if (check.Fixable && !string.IsNullOrWhiteSpace(check.FixAction))
            {
                var button = Ui.SecondaryButton(check.FixAction.StartsWith("fix-") ? "修复" : check.FixAction == "backup-now" ? "备份" : "处理", 64);
                button.Height = 30;
                button.Margin = new Padding(0, 0, 6, 0);
                button.Enabled = canRepair;
                button.Click += (_, _) => HandleFix(check);
                actionFlow.Controls.Add(button);
            }
            var ignoreButton = Ui.SecondaryButton("忽略", 60, Theme.TextMuted);
            ignoreButton.Height = 30;
            ignoreButton.Margin = new Padding(0);
            ignoreButton.Click += (_, _) => IgnoreCheck(check);
            actionFlow.Controls.Add(ignoreButton);
            actionCell.Controls.Add(actionFlow);
        }

        table.Controls.Add(icon, 0, 0);
        table.Controls.Add(textPanel, 1, 0);
        table.Controls.Add(statusBadge, 2, 0);
        table.Controls.Add(actionCell, 3, 0);
        row.Controls.Add(table);
        return row;
    }

    private CardPanel BuildIgnoredRow(CheckResult check)
    {
        var row = new CardPanel
        {
            Width = 880,
            Height = 66,
            Margin = new Padding(0, 6, 0, 0),
            Padding = new Padding(12, 6, 10, 6),
            FillColor = Color.FromArgb(0xF8, 0xFA, 0xFC),
            BackColor = Color.FromArgb(0xF8, 0xFA, 0xFC),
            BorderColor = Theme.Border
        };
        var table = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 1, BackColor = row.FillColor };
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 38));
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 96));
        table.Controls.Add(new Label { Text = "–", Font = Theme.Font(12f, FontStyle.Bold), ForeColor = Theme.TextMuted, BackColor = Color.FromArgb(0xEE, 0xF2, 0xF7), TextAlign = ContentAlignment.MiddleCenter, Dock = DockStyle.Fill, Margin = new Padding(4, 8, 4, 8) }, 0, 0);
        var textPanel = new Panel { Dock = DockStyle.Fill, BackColor = row.FillColor };
        textPanel.Controls.Add(new Label { Text = check.Title + "（已忽略）", AutoSize = true, Font = Theme.Font(9.25f, FontStyle.Bold), ForeColor = Theme.TextSecondary, BackColor = row.FillColor, Location = new Point(0, 3) });
        textPanel.Controls.Add(new Label { Text = check.Detail, AutoSize = false, Width = 540, Height = 18, AutoEllipsis = true, Font = Theme.Font(8.5f), ForeColor = Theme.TextMuted, BackColor = row.FillColor, Location = new Point(0, 25) });
        textPanel.Resize += (_, _) => textPanel.Controls[1].Width = Math.Max(120, textPanel.ClientSize.Width - 8);
        table.Controls.Add(textPanel, 1, 0);
        var restore = Ui.SecondaryButton("恢复提醒", 82);
        restore.Height = 30;
        restore.Anchor = AnchorStyles.Left;
        restore.Click += (_, _) => RestoreCheck(check);
        table.Controls.Add(restore, 2, 0);
        row.Controls.Add(table);
        return row;
    }

    private void IgnoreCheck(CheckResult check)
    {
        var m = Session.Manifest;
        if (m is null) return;
        if (!m.Settings.IgnoredCheckKeys.Contains(check.Key, StringComparer.OrdinalIgnoreCase))
            m.Settings.IgnoredCheckKeys.Add(check.Key);
        if (Session.ActiveMember is not null)
            ManifestService.AddLog(m, Session.ActiveMember, "忽略检查提醒", check.Title, "成功", check.Detail);
        Session.Save();
        Host.ShowToast($"已忽略“{check.Title}”，可在页面底部恢复提醒。", "info");
        Host.RefreshAll();
    }

    private void RestoreCheck(CheckResult check)
    {
        var m = Session.Manifest;
        if (m is null) return;
        m.Settings.IgnoredCheckKeys.RemoveAll(k => string.Equals(k, check.Key, StringComparison.OrdinalIgnoreCase));
        if (Session.ActiveMember is not null)
            ManifestService.AddLog(m, Session.ActiveMember, "恢复检查提醒", check.Title, "成功", string.Empty);
        Session.Save();
        Host.ShowToast($"已恢复“{check.Title}”的提醒。", "success");
        Host.RefreshAll();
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
            "fix-win-profile" => "将把当前处于“公用网络”的所有已连接网络改为“专用网络”，以便 Windows 允许局域网文件共享和发现。\n只应在家庭、办公室或可信 VPN 网络下这样做；如果这是咖啡店/机场/酒店等公共 Wi-Fi，请取消并保持公用网络。",
            "fix-win-firewall" => "将删除并重建 PotluckFS 专用防火墙规则：仅对“专用/域网络 + 本地子网”放行 TCP 445（文件共享）与 UDP 45889（局域网发现），不会对公用网络开放，也不会关闭防火墙。",
            "fix-win-services" => "将把 Windows Server (LanmanServer) 服务（以及需要时的 Workstation (LanmanWorkstation) 服务）设为自动启动并立即启动；需要管理员权限，不会安装常驻后台程序。",
            _ => "将执行配置修复。"
        };
        if (!Host.Confirm("确认修复：" + check.Title, actionDescription + "\n\n不会删除、移动或修改任何业务文件。")) return;
        try
        {
            if (!WindowsProcess.IsAdministrator())
            {
                var request = new ElevatedRequest { Op = "fix", CheckKeys = new List<string> { check.Key }, WorkspaceRoot = Session.ActiveWorkspaceRoot };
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
            WindowsShareEnvironmentInspector.InvalidateCache();
            var latest = HealthCheckService.Evaluate(m, forceRefreshEnvironment: true).FirstOrDefault(c => c.Key == check.Key) ?? check;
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
        var fixable = HealthCheckService.Evaluate(m).Where(c => !c.Ignored && c.Fixable && c.FixAction.StartsWith("fix-")).ToList();
        if (fixable.Count == 0)
        {
            Host.ShowToast("没有可自动修复的项。", "info");
            return;
        }
        var list = string.Join("\n", fixable.Select(c => "• " + c.Title));
        if (!Host.Confirm("一键修复全部", $"将修复以下 {fixable.Count} 项：\n{list}\n\n只修改共享、映射、Windows 共享环境（专用网络/防火墙/共享服务）、ACL/SACL、计划任务与状态记录，不碰业务文件；不会关闭防火墙或启用 Guest。")) return;
        int done = 0;
        var keys = fixable.Select(c => c.Key).ToList();
        if (!WindowsProcess.IsAdministrator())
        {
            var request = new ElevatedRequest { Op = "fix", CheckKeys = keys, WorkspaceRoot = Session.ActiveWorkspaceRoot };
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
        WindowsShareEnvironmentInspector.InvalidateCache();
        var finalChecks = HealthCheckService.Evaluate(m, forceRefreshEnvironment: true);
        foreach (var check in fixable)
        {
            if (finalChecks.FirstOrDefault(c => c.Key == check.Key)?.Severity == CheckSeverity.Ok) done++;
        }
        Host.ShowToast($"修复并通过重新检测 {done}/{fixable.Count} 项；其余项仍存在，请按提示人工处理。", done == fixable.Count ? "success" : "warning");
        Host.RefreshAll();
    }

    private void ReloadAfterElevated()
    {
        WindowsShareEnvironmentInspector.InvalidateCache();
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