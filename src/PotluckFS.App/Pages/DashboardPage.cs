using System.Diagnostics;
using PotluckFS.App.Dialogs;
using PotluckFS.App.UIControls;
using PotluckFS.Core.Models;
using PotluckFS.Core.Services;
using PotluckFS.Windows;

namespace PotluckFS.App.Pages;

public sealed class DashboardPage : PageBase
{
    public DashboardPage(AppSession session, MainForm host) : base(session, host) { }

    protected override void BuildData()
    {
        ClearBlocks();
        var m = Session.Manifest;
        if (m is null) return;

        var checks = HealthCheckService.Evaluate(m);

        var mappingText = m.LastMappingSyncAt is null ? "入口映射尚未刷新" : $"入口映射最近刷新 {Formatting.Time(m.LastMappingSyncAt)}";
        AddBlock(Header("共享概况", $"权威清单 revision {m.Revision} · {mappingText}",
            Ui.SecondaryButton("立即修复入口映射", 150),
            Ui.PrimaryButton("检查与修复", 110)), 16);

        AddBlock(BuildOverview(m), 14);
        foreach (var alert in BuildAlerts(m, checks)) AddBlock(alert, 12);
        AddBlock(BuildStats(m), 16);
        AddBlock(BuildNodes(m), 16);
        AddBlock(BuildQuickActions(m), 0);

        var headerActions = ((Panel)_flowFirst()).Controls.OfType<FlowLayoutPanel>().FirstOrDefault();
        if (headerActions is not null)
        {
            var buttons = headerActions.Controls.OfType<RoundedButton>().ToList();
            if (buttons.Count >= 2)
            {
                buttons[0].Click += (_, _) => DoSync();
                buttons[1].Click += (_, _) => Host.Navigate(PageKind.Check);
            }
        }
    }

    private Control _flowFirst()
    {
        return Controls.OfType<FlowLayoutPanel>().First().Controls[0];
    }

    private CardPanel BuildOverview(ClusterManifest m)
    {
        var online = m.Nodes.Count(n => n.IsOnline || AppPaths.IsLocalNode(n));
        var activeMembers = m.Members.Count(x => x.IsActive);
        long used = m.Nodes.Sum(n => n.UsedBytes);
        long total = m.Nodes.Sum(n => n.TotalBytes);
        var role = Session.ActiveMember?.Role ?? MemberRole.Member;

        var card = new CardPanel { Height = 142, Padding = new Padding(24, 20, 24, 18) };
        var table = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, BackColor = Color.White };
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 62));
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 38));

        var left = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, WrapContents = false, Dock = DockStyle.Fill, BackColor = Color.White };
        var nameRow = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.LeftToRight, WrapContents = false, BackColor = Color.White };
        nameRow.Controls.Add(new Label { Text = m.ShareName, AutoSize = true, Font = Theme.Font(17f, FontStyle.Bold), ForeColor = Theme.TextPrimary, BackColor = Color.White, Margin = new Padding(0, 0, 12, 0) });
        nameRow.Controls.Add(new Label { Text = Formatting.Role(role), AutoSize = true, BackColor = Theme.PrimarySoft, ForeColor = Theme.Primary, Font = Theme.Font(8.5f, FontStyle.Bold), Padding = new Padding(8, 4, 8, 4), Margin = new Padding(0, 4, 6, 0) });
        if (m.IsDemo)
            nameRow.Controls.Add(new Label { Text = "演示模式", AutoSize = true, BackColor = Theme.AccentSoft, ForeColor = Theme.Warning, Font = Theme.Font(8.5f, FontStyle.Bold), Padding = new Padding(8, 4, 8, 4), Margin = new Padding(0, 4, 0, 0) });
        left.Controls.Add(nameRow);
        left.Controls.Add(Ui.Label($"主节点 {m.MasterNodeId} · 成员 {activeMembers} · 在线电脑 {online}/{m.Nodes.Count} · 可用数据 {online} 台电脑", 9.25f, FontStyle.Regular, Theme.TextSecondary));
        left.Controls.Add(Ui.Label($"统一访问入口：{m.LocalEntryPath}", 9f, FontStyle.Regular, Theme.TextSecondary));

        var right = new Panel { Dock = DockStyle.Fill, BackColor = Theme.PrimarySoft, Padding = new Padding(16, 10, 16, 10) };
        var usageLabel = new Label
        {
            Dock = DockStyle.Top,
            Height = 30,
            Text = $"已用空间 {Formatting.Bytes(used)} / {Formatting.Bytes(total)}",
            Font = Theme.Font(10.5f, FontStyle.Bold),
            ForeColor = Theme.Primary,
            BackColor = Theme.PrimarySoft
        };
        var percent = total > 0 ? Math.Min(100, (int)(used * 100 / total)) : 0;
        var bar = new Panel { Dock = DockStyle.Top, Height = 10, BackColor = Color.FromArgb(0xD6, 0xE4, 0xFF), Padding = new Padding(0) };
        var fill = new Panel { Height = 10, Width = Math.Max(8, (int)(bar.Width * percent / 100.0)), BackColor = Theme.Primary, Dock = DockStyle.Left };
        bar.Controls.Add(fill);
        bar.Resize += (_, _) => fill.Width = Math.Max(8, (int)(bar.Width * percent / 100.0));
        var hint = new Label { Dock = DockStyle.Top, Height = 26, Text = $"占用 {percent}% · 数据分散存放在各成员电脑", Font = Theme.Font(8.5f), ForeColor = Theme.TextSecondary, BackColor = Theme.PrimarySoft };
        right.Controls.Add(hint);
        right.Controls.Add(new Panel { Dock = DockStyle.Top, Height = 8, BackColor = Theme.PrimarySoft });
        right.Controls.Add(bar);
        right.Controls.Add(usageLabel);
        table.Controls.Add(left, 0, 0);
        table.Controls.Add(right, 1, 0);
        _ = fill;
        card.Controls.Add(table);
        return card;
    }

    private IEnumerable<Control> BuildAlerts(ClusterManifest m, List<CheckResult> checks)
    {
        var list = new List<Control>();
        var ignored = new HashSet<string>(m.Settings.IgnoredCheckKeys ?? new List<string>(), StringComparer.OrdinalIgnoreCase);
        var localNode = m.Nodes.FirstOrDefault(AppPaths.IsLocalNode);
        var offlineUnits = m.Units.Where(u => m.Nodes.Any(n => n.Id == u.OwnerNodeId && !n.IsOnline && !AppPaths.IsLocalNode(n))).ToList();
        if (offlineUnits.Count > 0 && !ignored.Contains("offline-units") && !ignored.Contains("network"))
        {
            var offlineNode = m.Nodes.First(n => !n.IsOnline && !AppPaths.IsLocalNode(n) && offlineUnits.Any(u => u.OwnerNodeId == n.Id));
            list.Add(AlertCard(CheckSeverity.Warning,
                $"{offlineNode.DisplayName} 离线，{string.Join("、", offlineUnits.Select(u => u.Name))} 暂不可用",
                $"上次在线 {Formatting.Time(offlineNode.LastSeenAt)}；离线期间相关目录不会显示为空目录。",
                "查看详情", () => Host.Navigate(PageKind.Storage)));
        }

        var networkCheck = checks.FirstOrDefault(c => c.Key == "network");
        if (networkCheck is { Fixable: true } && !ignored.Contains("network"))
        {
            list.Add(AlertCard(networkCheck.Severity,
                networkCheck.Severity == CheckSeverity.Error ? "本机共享文件夹尚未真正发布" : "共享权限尚未应用到 Windows",
                networkCheck.Detail,
                "去修复", () => Host.Navigate(PageKind.Check),
                "忽略", () => IgnoreDashboardWarning(m, "network")));
        }

        // 只在共享概况显示真正影响使用的提醒（离线目录、共享发布/权限、入口映射）。
        // 审计、备份、Windows 环境检查等可选提醒统一收在“检查与修复 → 全部检查项”里，避免首页堆满提醒。
        // 只提示本机待修复的入口映射；远端电脑的映射由对方电脑自己刷新，主用户无法代修。
        var pendingNode = localNode is { PendingMappings: > 0 } ? localNode : null;
        if (pendingNode is not null && !ignored.Contains("mapping"))
        {
            list.Add(AlertCard(CheckSeverity.Warning,
                $"{pendingNode.DisplayName} 有 {pendingNode.PendingMappings} 个入口映射未更新",
                "仅影响本机统一访问入口快捷方式；共享文件内容仍是同一份，不会复制或改动文件。",
                "立即修复入口映射", DoSync,
                "忽略", () => IgnoreDashboardWarning(m, "mapping")));
        }

        if (m.Settings.TrayAutoStart == false && !m.Settings.TrayPromptDismissed && Session.ActiveMember?.Role == MemberRole.Master)
        {
            list.Add(AlertCard(CheckSeverity.Ok,
                "开启后台托盘可及时收到提醒",
                "主用户默认不开启；开启后随 Windows 登录在托盘待命，接收加入申请、离线与备份告警。",
                "开启托盘", async () => await Host.SetTrayAutoStartAsync(true),
                "不再提示", () =>
                {
                    m.Settings.TrayPromptDismissed = true;
                    Session.Save();
                    Host.RefreshAll();
                }));
        }
        return list;
    }

    private Control BuildStats(ClusterManifest m)
    {
        var table = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 4, RowCount = 1, Height = 118, BackColor = Color.Transparent, Margin = new Padding(0) };
        for (int i = 0; i < 4; i++) table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25));
        var activeMembers = m.Members.Count(x => x.IsActive);
        var deputies = ManifestService.CountActiveDeputies(m);
        var protectedBytes = m.Units.Where(u => u.Protection == ProtectionStatus.Protected).Sum(u => u.SizeBytes);
        var pending = m.Nodes.Where(AppPaths.IsLocalNode).Sum(n => n.PendingMappings);
        var backupText = m.Backup.Enabled && m.Backup.LastSuccessAt is not null ? Formatting.Time(m.Backup.LastSuccessAt) : "未配置";

        table.Controls.Add(StatCard("成员", activeMembers.ToString(), $"副管理员 {deputies}/2", Theme.Primary), 0, 0);
        table.Controls.Add(StatCard("存储单元", m.Units.Count.ToString(), $"{m.Units.Count(u => u.Protection != ProtectionStatus.Protected)} 个需关注备份", Theme.Secondary), 1, 0);
        table.Controls.Add(StatCard("已保护数据", Formatting.Bytes(protectedBytes), $"最近备份 {backupText}", Theme.Success), 2, 0);
        var pendingHint = pending > 0 ? "建议修复入口映射" : (m.LastMappingSyncAt is null ? "尚未刷新入口映射" : "本机入口无待修复项");
        table.Controls.Add(StatCard("待修复入口", pending.ToString(), pendingHint, pending == 0 ? Theme.Success : Theme.Warning), 3, 0);
        return new Panel { Height = 124, BackColor = Color.Transparent, Padding = new Padding(0), Controls = { table } };
    }

    private CardPanel StatCard(string title, string value, string hint, Color accent)
    {
        var card = new CardPanel { Dock = DockStyle.Fill, Margin = new Padding(6), Padding = new Padding(16, 12, 14, 10) };
        var stack = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, BackColor = Color.White };
        stack.Controls.Add(Ui.Label(title, 8.75f, FontStyle.Regular, Theme.TextSecondary));
        stack.Controls.Add(new Label { Text = value, AutoSize = true, Font = Theme.Font(16f, FontStyle.Bold), ForeColor = accent, BackColor = Color.White, Margin = new Padding(0, 2, 0, 0) });
        stack.Controls.Add(Ui.Label(hint, 8.25f, FontStyle.Regular, Theme.TextMuted));
        card.Controls.Add(stack);
        return card;
    }

    private CardPanel BuildNodes(ClusterManifest m)
    {
        var card = new CardPanel { Height = 278, Padding = new Padding(18, 16, 18, 12) };
        var titleRow = new TableLayoutPanel { Dock = DockStyle.Top, Height = 34, ColumnCount = 2, BackColor = Color.White };
        titleRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        titleRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        titleRow.Controls.Add(Ui.Label("成员电脑与容量", 11f, FontStyle.Bold), 0, 0);
        var openLink = new LinkLabel { Text = "管理成员 →", AutoSize = true, LinkColor = Theme.Primary, Font = Theme.Font(8.75f, FontStyle.Bold), BackColor = Color.White, Anchor = AnchorStyles.Right };
        openLink.LinkClicked += (_, _) => Host.Navigate(PageKind.Members);
        titleRow.Controls.Add(openLink, 1, 0);

        var grid = new SmoothGrid { Dock = DockStyle.Fill, Height = 200, Margin = new Padding(0, 5, 0, 0) };
        AddColumn(grid, "电脑", 18);
        AddColumn(grid, "状态", 12);
        AddColumn(grid, "已存单元", 12);
        AddColumn(grid, "已用 / 剩余", 24);
        AddColumn(grid, "任务与审计", 34);

        foreach (var node in m.Nodes)
        {
            var units = m.Units.Count(u => u.OwnerNodeId == node.Id);
            var status = node.IsOnline ? "● 在线" : "○ 离线";
            var tasks = $"同步{(node.SyncTaskOk ? "✓" : "✕")} 备份{(node.BackupTaskOk ? "✓" : "✕")} 审计{(node.AuditConfigured ? "✓" : "✕")}";
            int row = grid.Rows.Add(node.DisplayName, status, units.ToString(), $"{Formatting.Bytes(node.UsedBytes)} / {Formatting.Bytes(node.FreeBytes)}", tasks);
            grid.Rows[row].Cells[1].Style.ForeColor = node.IsOnline ? Theme.Success : Theme.Danger;
            if (!node.AuditConfigured)
                grid.Rows[row].Cells[4].Style.ForeColor = Theme.Warning;
        }
        card.Controls.Add(grid);
        card.Controls.Add(titleRow);
        return card;
    }

    private CardPanel BuildQuickActions(ClusterManifest m)
    {
        var card = new CardPanel { Height = 86, Padding = new Padding(18, 14, 18, 12) };
        var flow = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.LeftToRight, WrapContents = false, BackColor = Color.White };
        var sync = Ui.SecondaryButton("立即修复入口映射", 150);
        sync.Click += (_, _) => DoSync();
        var backup = Ui.SecondaryButton("立即备份", 104);
        backup.Click += async (_, _) => await DoBackup();
        var open = Ui.SecondaryButton("打开统一访问入口", 150);
        open.Click += (_, _) => OpenEntry(m);
        var export = Ui.SecondaryButton("导出配置", 104);
        export.Click += (_, _) => ExportConfig(m);
        var shortcut = Ui.SecondaryButton("桌面快捷方式", 128);
        shortcut.Click += (_, _) => CreateDesktopShortcut(m);
        flow.Controls.Add(sync);
        flow.Controls.Add(backup);
        flow.Controls.Add(open);
        flow.Controls.Add(shortcut);
        flow.Controls.Add(export);
        card.Controls.Add(flow);
        return card;
    }

    private static void AddColumn(SmoothGrid grid, string header, int weight)
    {
        grid.Columns.Add(new DataGridViewTextBoxColumn
        {
            HeaderText = header,
            FillWeight = weight,
            ReadOnly = true,
            SortMode = DataGridViewColumnSortMode.NotSortable
        });
    }

    private void DoSync()
    {
        var m = Session.Manifest;
        if (m is null) return;
        var links = SymbolicLinkService.ApplyAll(m);
        if (Session.ActiveMember is not null)
            ManifestService.AddLog(m, Session.ActiveMember, "刷新入口映射", m.ShareName, "成功", $"更新 {links.Count(l => l.Success)}/{links.Count} 个入口");
        Session.Save();
        var failed = links.Count(l => !l.Success);
        Host.ShowToast(failed == 0 ? $"入口映射已刷新：{links.Count} 个入口可用。" : $"入口映射已刷新；{failed} 个入口未更新，请查看“检查与修复”。", failed == 0 ? "success" : "warning");
        Host.RefreshAll();
    }

    private async Task DoBackup()
    {
        var m = Session.Manifest;
        if (m is null) return;
        if (!m.Backup.Enabled)
        {
            Host.ShowToast("尚未配置备份，请先到“文件恢复中心”配置。", "warning");
            Host.Navigate(PageKind.Recovery);
            return;
        }
        Host.ShowToast("正在备份，请稍候…", "info");
        var result = await BackupService.RunBackupAsync(m, Session.Store, Session.ActiveMember, null);
        Host.ShowToast(result.Message, result.Success ? "success" : "danger");
        Host.RefreshAll();
    }

    private void OpenEntry(ClusterManifest m)
    {
        try
        {
            Directory.CreateDirectory(m.LocalEntryPath!);
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{m.LocalEntryPath}\"") { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            Host.ShowToast("无法打开统一访问入口：" + ex.Message, "danger");
        }
    }

    private void IgnoreDashboardWarning(ClusterManifest m, string key)
    {
        if (!m.Settings.IgnoredCheckKeys.Contains(key, StringComparer.OrdinalIgnoreCase))
            m.Settings.IgnoredCheckKeys.Add(key);
        Session.Save();
        Host.ShowToast("已忽略该提醒，可在“检查与修复”底部恢复。", "info");
        Host.RefreshAll();
    }

    private void CreateDesktopShortcut(ClusterManifest m)
    {
        try
        {
            var entry = string.IsNullOrWhiteSpace(m.LocalEntryPath)
                ? Path.Combine(AppPaths.EntryRoot, m.ShareName)
                : m.LocalEntryPath;
            m.LocalEntryPath = entry;
            var lnk = DesktopShortcutService.CreateForShare(DesktopShortcutService.ResolveShortcutName(m), DesktopShortcutService.ResolveShareTarget(m, entry));
            Session.Save();
            Host.ShowToast($"已在桌面创建快捷方式：{Path.GetFileName(lnk)}", "success");
        }
        catch (Exception ex)
        {
            Host.ShowToast("创建桌面快捷方式失败：" + ex.Message, "danger");
        }
    }

    private void ExportConfig(ClusterManifest m)
    {
        using var dialog = new SaveFileDialog
        {
            Filter = "PotluckFS 配置 (*.json)|*.json",
            FileName = $"potluckfs-config-{DateTime.Now:yyyyMMdd-HHmmss}.json"
        };
        if (dialog.ShowDialog() != DialogResult.OK) return;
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
}