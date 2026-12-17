using System.Diagnostics;
using PotluckFS.App.Dialogs;
using PotluckFS.App.Pages;
using PotluckFS.App.UIControls;
using PotluckFS.Core.Models;
using PotluckFS.Core.Services;
using PotluckFS.Windows;

namespace PotluckFS.App;

public enum PageKind
{
    Dashboard,
    Members,
    Storage,
    Audit,
    Recovery,
    Check
}

public sealed class MainForm : Form
{
    private readonly AppSession _session;
    private readonly bool _startMinimized;
    private readonly Panel _content;
    private readonly FlowLayoutPanel _navPanel;
    private readonly Dictionary<PageKind, NavButton> _navButtons = new();
    private readonly Dictionary<PageKind, PageBase> _pages = new();
    private readonly Label _shareLabel;
    private readonly Label _pathLabel;
    private readonly Label _syncLabel;
    private readonly ComboBox _identityCombo;
    private readonly Label _roleLabel;
    private readonly Panel _sidebar;
    private readonly Panel _topBar;
    private WelcomePage? _welcomePage;
    private PageKind _currentPage = PageKind.Dashboard;
    private bool _refreshing;
    private bool _updatingTopBar;
    private bool _reallyExit;
    private NotifyIcon? _trayIcon;
    private Panel? _toastPanel;
    private System.Windows.Forms.Timer? _toastTimer;

    public MainForm(AppSession session, bool startMinimized)
    {
        _session = session;
        _startMinimized = startMinimized;
        Text = "PotluckFS — 局域网共享文件夹管理工具";
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(1200, 760);
        MinimumSize = new Size(960, 620);
        BackColor = Theme.Background;
        Font = Theme.Font(9.25f);
        try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { Icon = SystemIcons.Application; }

        _sidebar = new Panel { Dock = DockStyle.Left, Width = 228, BackColor = Color.White };
        _sidebar.Paint += (_, e) =>
        {
            using var pen = new Pen(Theme.Border);
            e.Graphics.DrawLine(pen, _sidebar.Width - 1, 0, _sidebar.Width - 1, _sidebar.Height);
        };

        var brand = new Panel { Dock = DockStyle.Top, Height = 86, BackColor = Color.White };
        var logo = new PictureBox { Size = new Size(40, 40), SizeMode = PictureBoxSizeMode.Zoom, Location = new Point(18, 22), BackColor = Color.White };
        var iconPath = Path.Combine(AppContext.BaseDirectory, "Assets", "potluckfs-icon.png");
        if (File.Exists(iconPath)) logo.Image = Image.FromFile(iconPath);
        brand.Controls.Add(logo);
        brand.Controls.Add(new Label { Text = "PotluckFS", AutoSize = true, Font = Theme.Font(13.5f, FontStyle.Bold), ForeColor = Theme.TextPrimary, BackColor = Color.White, Location = new Point(68, 18) });
        brand.Controls.Add(new Label { Text = "局域网共享文件夹管理工具", AutoSize = true, Font = Theme.Font(7.5f), ForeColor = Theme.TextMuted, BackColor = Color.White, Location = new Point(69, 45) });

        var bottom = new Panel { Dock = DockStyle.Bottom, Height = 112, BackColor = Color.White };
        var settingsButton = new RoundedButton
        {
            Text = "⚙  设置",
            Width = 196,
            Height = 38,
            BaseColor = Color.FromArgb(0xF8, 0xFA, 0xFC),
            HoverColor = Theme.Hover,
            PressedColor = Theme.PrimarySoft,
            TextColor = Theme.TextPrimary,
            BorderColor = Theme.Border,
            TextAlign = ContentAlignment.MiddleLeft,
            Padding = new Padding(14, 0, 0, 0),
            Location = new Point(16, 10)
        };
        settingsButton.Click += (_, _) => OpenSettings();
        bottom.Controls.Add(settingsButton);
        bottom.Controls.Add(new Label { Text = "v0.2.0 · Windows 原生能力", AutoSize = true, Font = Theme.Font(8f), ForeColor = Theme.TextMuted, BackColor = Color.White, Location = new Point(18, 60) });
        bottom.Controls.Add(new Label { Text = "文件默认只存一份", AutoSize = true, Font = Theme.Font(8f), ForeColor = Theme.TextMuted, BackColor = Color.White, Location = new Point(18, 78) });

        _navPanel = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            BackColor = Color.White,
            Padding = new Padding(8, 10, 8, 8),
            AutoScroll = false
        };
        AddNav(PageKind.Dashboard, "共享概况", "\uE80F");
        AddNav(PageKind.Members, "成员与权限", "\uE716");
        AddNav(PageKind.Storage, "存储与迁移", "\uE8B7");
        AddNav(PageKind.Audit, "操作记录", "\uE81C");
        AddNav(PageKind.Recovery, "文件恢复中心", "\uE777");
        AddNav(PageKind.Check, "检查与修复", "\uE73E");

        _sidebar.Controls.Add(_navPanel);
        _sidebar.Controls.Add(brand);
        _sidebar.Controls.Add(bottom);

        _topBar = new Panel { Dock = DockStyle.Top, Height = 64, BackColor = Color.White };
        _topBar.Paint += (_, e) =>
        {
            using var pen = new Pen(Theme.Border);
            e.Graphics.DrawLine(pen, 0, _topBar.Height - 1, _topBar.Width, _topBar.Height - 1);
        };
        _shareLabel = new Label { Text = "尚未加入共享", AutoSize = true, Font = Theme.Font(10.5f, FontStyle.Bold), ForeColor = Theme.TextPrimary, BackColor = Color.White, Location = new Point(26, 12) };
        _pathLabel = new Label { Text = "创建新共享，或加入已有共享开始使用", AutoSize = true, Font = Theme.Font(8.5f), ForeColor = Theme.TextSecondary, BackColor = Color.White, Location = new Point(27, 37) };
        _topBar.Controls.Add(_shareLabel);
        _topBar.Controls.Add(_pathLabel);

        var topRight = new FlowLayoutPanel
        {
            Dock = DockStyle.Right,
            AutoSize = true,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            BackColor = Color.White,
            Padding = new Padding(0, 16, 16, 0)
        };
        _syncLabel = new Label { AutoSize = true, Font = Theme.Font(8.5f), ForeColor = Theme.TextMuted, BackColor = Color.White, Margin = new Padding(0, 8, 12, 0), Text = "最后同步 —" };
        _identityCombo = Ui.ComboBox(Array.Empty<string>(), 170);
        _identityCombo.Visible = false;
        _identityCombo.Margin = new Padding(0, 4, 8, 0);
        _identityCombo.SelectedIndexChanged += (_, _) => OnIdentityChanged();
        _roleLabel = new Label { AutoSize = true, Font = Theme.Font(8.75f, FontStyle.Bold), ForeColor = Theme.Primary, BackColor = Theme.PrimarySoft, Padding = new Padding(8, 5, 8, 5), Margin = new Padding(0, 5, 0, 0) };
        topRight.Controls.Add(_syncLabel);
        topRight.Controls.Add(_identityCombo);
        topRight.Controls.Add(_roleLabel);
        _topBar.Controls.Add(topRight);

        _content = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Background };
        Controls.Add(_content);
        Controls.Add(_topBar);
        Controls.Add(_sidebar);

        _session.Changed += OnSessionChanged;
        Shown += (_, _) => { FitToScreen(); OnShown(); };
        FormClosing += OnFormClosing;
    }

    private void AddNav(PageKind kind, string text, string glyph)
    {
        var button = new NavButton(text, glyph)
        {
            Width = 212,
            Margin = new Padding(0, 2, 0, 2)
        };
        button.Click += (_, _) => Navigate(kind);
        _navButtons[kind] = button;
        _navPanel.Controls.Add(button);
    }

    private void FitToScreen()
    {
        var area = Screen.FromControl(this).WorkingArea;
        double scale = DeviceDpi / 96.0;
        int width = Math.Min((int)(1360 * scale), area.Width - 16);
        int height = Math.Min((int)(860 * scale), area.Height - 16);
        Size = new Size(Math.Max(960, width), Math.Max(600, height));
        Location = new Point(area.Left + Math.Max(0, (area.Width - Width) / 2), area.Top + Math.Max(0, (area.Height - Height) / 2));
    }

    private void OnShown()
    {
        if (_session.Manifest is not null)
        {
            foreach (var button in _navButtons.Values) button.Enabled = true;
            Navigate(PageKind.Dashboard, refresh: true);
            if (_session.Manifest.Settings.TrayAutoStart) EnableTray();
        }
        else
        {
            ShowWelcome();
        }
        UpdateTopBar();
        if (_startMinimized && _session.Manifest is not null)
        {
            EnableTray();
            Hide();
            if (_trayIcon is not null) _trayIcon.ShowBalloonTip(2500, "PotluckFS", "PotluckFS 正在后台托盘运行。", ToolTipIcon.Info);
        }
    }

    public void Navigate(PageKind kind, bool refresh = true)
    {
        if (_session.Manifest is null)
        {
            ShowWelcome();
            return;
        }
        _currentPage = kind;
        if (_welcomePage is not null) _welcomePage.Visible = false;
        if (!_pages.TryGetValue(kind, out var page))
        {
            page = CreatePage(kind);
            page.Dock = DockStyle.Fill;
            page.Visible = false;
            _pages[kind] = page;
            _content.Controls.Add(page);
        }
        foreach (var (key, value) in _pages) value.Visible = key == kind;
        page.Visible = true;
        page.BringToFront();
        foreach (var (key, button) in _navButtons) button.SetSelected(key == kind);
        if (refresh) page.RefreshData();
        UpdateIdentityCombo();
    }

    private PageBase CreatePage(PageKind kind) => kind switch
    {
        PageKind.Dashboard => new DashboardPage(_session, this),
        PageKind.Members => new MembersPage(_session, this),
        PageKind.Storage => new StoragePage(_session, this),
        PageKind.Audit => new AuditPage(_session, this),
        PageKind.Recovery => new RecoveryPage(_session, this),
        PageKind.Check => new CheckPage(_session, this),
        _ => new DashboardPage(_session, this)
    };

    private void ShowWelcome()
    {
        foreach (var page in _pages.Values) page.Visible = false;
        if (_welcomePage is null)
        {
            _welcomePage = new WelcomePage(_session, this) { Dock = DockStyle.Fill };
            _content.Controls.Add(_welcomePage);
        }
        _welcomePage.Visible = true;
        _welcomePage.BringToFront();
        _welcomePage.RefreshData();
        foreach (var button in _navButtons.Values) button.Enabled = false;
    }

    private void OnSessionChanged()
    {
        if (InvokeRequired)
        {
            BeginInvoke(new Action(OnSessionChanged));
            return;
        }
        RefreshAll();
    }

    public void RefreshAll()
    {
        if (_refreshing) return;
        _refreshing = true;
        try
        {
            if (_session.Manifest is null)
            {
                ShowWelcome();
                UpdateTopBar();
                return;
            }
            foreach (var button in _navButtons.Values) button.Enabled = true;
            _welcomePage?.Visible.Equals(false);
            Navigate(_currentPage, refresh: true);
            UpdateTopBar();
        }
        finally
        {
            _refreshing = false;
        }
    }

    private void UpdateTopBar()
    {
        _updatingTopBar = true;
        try
        {
            var m = _session.Manifest;
            if (m is null)
            {
                _shareLabel.Text = "尚未加入共享";
                _pathLabel.Text = "创建新共享，或加入已有共享开始使用";
                _syncLabel.Text = "最后同步 —";
                _roleLabel.Visible = false;
                _identityCombo.Visible = false;
                return;
            }
            _shareLabel.Text = $"共享：{m.ShareName}" + (m.IsDemo ? "  ·  演示模式" : string.Empty);
            _pathLabel.Text = $"本地入口：{m.LocalEntryPath}";
            _syncLabel.Text = $"最后同步 {Formatting.Time(DateTimeOffset.Now)} · revision {m.Revision}";
            _roleLabel.Visible = _session.ActiveMember is not null && !m.IsDemo;
            if (_session.ActiveMember is not null)
            {
                _roleLabel.Text = $"{_session.ActiveMember.DisplayName} · {Formatting.Role(_session.ActiveMember.Role)}";
                _roleLabel.ForeColor = _session.ActiveMember.Role == MemberRole.Master ? Theme.Primary : _session.ActiveMember.Role == MemberRole.DeputyAdmin ? Theme.Secondary : Theme.TextSecondary;
                _roleLabel.BackColor = _session.ActiveMember.Role == MemberRole.Master ? Theme.PrimarySoft : _session.ActiveMember.Role == MemberRole.DeputyAdmin ? Theme.SecondarySoft : Color.FromArgb(0xF1, 0xF5, 0xF9);
            }
            UpdateIdentityCombo();
        }
        finally
        {
            _updatingTopBar = false;
        }
    }

    private void UpdateIdentityCombo()
    {
        var m = _session.Manifest;
        if (m is null) return;
        _identityCombo.Visible = m.IsDemo;
        if (!m.IsDemo) return;
        var active = m.Members.Where(x => x.IsActive).ToList();
        _updatingTopBar = true;
        try
        {
            _identityCombo.Items.Clear();
            foreach (var member in active)
                _identityCombo.Items.Add($"{member.DisplayName} · {Formatting.Role(member.Role)}");
            if (_session.ActiveMember is not null)
            {
                int index = active.FindIndex(x => x.Id == _session.ActiveMember.Id);
                if (index >= 0) _identityCombo.SelectedIndex = index;
            }
        }
        finally
        {
            _updatingTopBar = false;
        }
    }

    private void OnIdentityChanged()
    {
        if (_updatingTopBar) return;
        var m = _session.Manifest;
        if (m is null || !m.IsDemo || _identityCombo.SelectedIndex < 0) return;
        var active = m.Members.Where(x => x.IsActive).ToList();
        if (_identityCombo.SelectedIndex >= active.Count) return;
        var target = active[_identityCombo.SelectedIndex];
        _session.SwitchDemoIdentity(target.Id);
        ShowToast($"演示身份已切换为 {target.DisplayName}（{Formatting.Role(target.Role)}）。", "info");
    }

    public void OpenInitWizard()
    {
        using var wizard = new InitWizardForm();
        if (wizard.ShowDialog(this) != DialogResult.OK || wizard.CreatedManifest is null) return;
        _session.SetCluster(wizard.CreatedManifest, wizard.CreatedMaster);
        _currentPage = PageKind.Dashboard;
        Navigate(PageKind.Dashboard);
        if (!wizard.CreatedManifest.Backup.Enabled)
            ShowToast("共享已创建。备份已跳过：请尽快在“文件恢复中心”配置备份。", "warning");
        else
            ShowToast("共享已创建，可以开始使用。", "success");
    }

    public void OpenJoinWizard()
    {
        using var wizard = new JoinWizardForm();
        if (wizard.ShowDialog(this) != DialogResult.OK || wizard.JoinedManifest is null) return;
        _session.SetCluster(wizard.JoinedManifest, wizard.JoinedMember);
        _currentPage = PageKind.Dashboard;
        Navigate(PageKind.Dashboard);
        ShowToast("已读取共享信息并建立本机入口。", "success");
    }

    public void LoadDemo()
    {
        _session.LoadDemo();
        _currentPage = PageKind.Dashboard;
        ShowToast("已载入演示数据（仅使用通用名称，可安全体验各项功能）。", "info");
    }

    private void OpenSettings()
    {
        var m = _session.Manifest;
        if (m is null) return;
        using var dialog = new SettingsDialog(
            m,
            enabled => SetTrayAutoStartAsync(enabled),
            RegisterTasksAsync,
            () => ExportConfigQuick(),
            () => ImportConfigQuick());
        if (dialog.ShowDialog(this) == DialogResult.OK)
        {
            _session.Save();
            RefreshAll();
            ShowToast("设置已保存。", "success");
        }
    }

    private async Task<string> RegisterTasksAsync()
    {
        var exe = Environment.ProcessPath ?? Application.ExecutablePath;
        var m = _session.Manifest;
        var hour = m?.Backup.BackupTimeHour ?? 2;
        var archiveHour = m?.Settings.AuditArchiveHour ?? 1;
        var results = await Task.Run(() => ScheduledTaskService.RegisterCoreTasks(exe, hour, archiveHour));
        var lines = results.Select(r => (r.Success ? "✓ " : "✕ ") + r.TaskName + "：" + r.Detail.Replace("\r", "").Replace("\n", " "));
        if (results.Any(r => r.Success) && m is not null && _session.ActiveMember is not null)
        {
            ManifestService.AddLog(m, _session.ActiveMember, "注册计划任务", "系统任务计划程序", results.All(r => r.Success) ? "成功" : "部分成功", string.Join("；", results.Where(r => r.Success).Select(r => r.TaskName)));
            _session.Save();
        }
        return string.Join("\n", lines) + (results.Any(r => !r.Success) ? "\n\n提示：计划任务可能需要管理员权限；右键以管理员身份运行 PotluckFS 后再试。" : string.Empty);
    }

    public async Task SetTrayAutoStartAsync(bool enable, bool registerTask = true)
    {
        var m = _session.Manifest;
        if (m is null) return;
        m.Settings.TrayAutoStart = enable;
        if (enable)
        {
            if (registerTask)
            {
                var exe = Environment.ProcessPath ?? Application.ExecutablePath;
                var result = await Task.Run(() => ScheduledTaskService.RegisterLoginTask("Tray", exe, "--tray", highest: false));
                if (!result.Success)
                {
                    ShowToast("托盘已启用，但登录自启任务创建失败：" + result.Detail.Split('\n')[0], "warning");
                }
            }
            EnableTray();
        }
        else
        {
            if (registerTask)
            {
                try { await Task.Run(() => ScheduledTaskService.DeleteTask("Tray")); } catch { }
            }
            DisableTray();
        }
        _session.Save();
        RefreshAll();
        ShowToast(enable ? "已开启托盘后台运行（登录后延迟启动）。" : "已关闭托盘自启。", enable ? "success" : "info");
    }

    private void EnableTray()
    {
        if (_trayIcon is not null) return;
        try
        {
            var menu = new ContextMenuStrip();
            menu.Items.Add("打开主界面", null, (_, _) => RestoreFromTray());
            menu.Items.Add("立即同步映射", null, (_, _) => RunTrayTask("sync"));
            menu.Items.Add("立即备份", null, (_, _) => RunTrayTask("backup"));
            menu.Items.Add("运行检查修复", null, (_, _) => RunTrayTask("check"));
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("退出 PotluckFS", null, (_, _) =>
            {
                _reallyExit = true;
                DisableTray();
                Close();
            });
            _trayIcon = new NotifyIcon
            {
                Icon = Icon ?? SystemIcons.Application,
                Text = "PotluckFS — 局域网共享文件夹管理工具",
                Visible = true,
                ContextMenuStrip = menu
            };
            _trayIcon.DoubleClick += (_, _) => RestoreFromTray();
        }
        catch
        {
            _trayIcon = null;
        }
    }

    private void DisableTray()
    {
        if (_trayIcon is null) return;
        _trayIcon.Visible = false;
        _trayIcon.Dispose();
        _trayIcon = null;
    }

    private void RestoreFromTray()
    {
        Show();
        WindowState = FormWindowState.Normal;
        Activate();
        BringToFront();
    }

    private async void RunTrayTask(string task)
    {
        var m = _session.Manifest;
        if (m is null) return;
        switch (task)
        {
            case "sync":
            {
                try
                {
                    var links = SymbolicLinkService.ApplyAll(m);
                    foreach (var node in m.Nodes.Where(n => n.IsOnline)) node.PendingMappings = 0;
                    if (_session.ActiveMember is not null)
                        ManifestService.AddLog(m, _session.ActiveMember, "同步目录映射", m.ShareName, "成功", $"{links.Count(l => l.Success)}/{links.Count}");
                    _session.Save();
                    _trayIcon?.ShowBalloonTip(2000, "PotluckFS", "目录映射已同步。", ToolTipIcon.Info);
                }
                catch (Exception ex) { _trayIcon?.ShowBalloonTip(2500, "PotluckFS", "同步失败：" + ex.Message, ToolTipIcon.Warning); }
                break;
            }
            case "backup":
            {
                var result = await BackupService.RunBackupAsync(m, _session.Store, _session.ActiveMember, null);
                _trayIcon?.ShowBalloonTip(2500, "PotluckFS", result.Message, result.Success ? ToolTipIcon.Info : ToolTipIcon.Error);
                if (IsHandleCreated) RefreshAll();
                break;
            }
            case "check":
            {
                var checks = HealthCheckService.Evaluate(m);
                _session.Save();
                int issues = checks.Count(c => c.Severity != CheckSeverity.Ok);
                _trayIcon?.ShowBalloonTip(2500, "PotluckFS", issues == 0 ? "所有检查通过。" : $"检查完成：{issues} 项需要关注。", issues == 0 ? ToolTipIcon.Info : ToolTipIcon.Warning);
                break;
            }
        }
    }

    private void ExportConfigQuick()
    {
        var m = _session.Manifest;
        if (m is null) return;
        using var dialog = new SaveFileDialog { Filter = "PotluckFS 配置 (*.json)|*.json", FileName = $"potluckfs-config-{DateTime.Now:yyyyMMdd-HHmmss}.json" };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        ManifestService.ExportConfig(m, dialog.FileName);
        ShowToast("配置已导出。", "success");
    }

    private void ImportConfigQuick()
    {
        var m = _session.Manifest;
        if (m is null) return;
        using var dialog = new OpenFileDialog { Filter = "PotluckFS 配置 (*.json)|*.json" };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        try
        {
            var imported = ManifestService.ImportConfig(dialog.FileName);
            if (!Confirm("导入配置", "只恢复共享设置与清单，不覆盖任何现有文件。是否继续？")) return;
            _session.SetCluster(imported, ManifestService.GetMaster(imported));
            ShowToast("配置已导入。", "success");
        }
        catch (Exception ex)
        {
            ShowToast("导入失败：" + ex.Message, "danger");
        }
    }

    public bool Confirm(string title, string message)
    {
        return MessageBox.Show(this, message, title, MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) == DialogResult.Yes;
    }

    public void ShowToast(string message, string kind = "info")
    {
        if (!IsHandleCreated) return;
        _toastTimer?.Stop();
        _toastTimer?.Dispose();
        _toastPanel?.Dispose();
        Color back = kind switch
        {
            "success" => Theme.Success,
            "warning" => Theme.Warning,
            "danger" => Theme.Danger,
            _ => Color.FromArgb(0x1E, 0x29, 0x3B)
        };
        var label = new Label
        {
            Text = message,
            AutoSize = false,
            MaximumSize = new Size(420, 0),
            Font = Theme.Font(9.25f),
            ForeColor = Color.White,
            BackColor = back,
            Padding = new Padding(16, 10, 16, 10),
            Size = new Size(Math.Min(460, Math.Max(220, message.Length * 15 + 36)), 42),
            AutoEllipsis = true
        };
        _toastPanel = new Panel { BackColor = back, Size = label.Size, Anchor = AnchorStyles.Bottom | AnchorStyles.Right };
        _toastPanel.Region = new Region(Theme.RoundedRect(new Rectangle(0, 0, _toastPanel.Width, _toastPanel.Height), 10));
        label.Dock = DockStyle.Fill;
        _toastPanel.Controls.Add(label);
        _toastPanel.Location = new Point(ClientSize.Width - _toastPanel.Width - 28, ClientSize.Height - _toastPanel.Height - 28);
        Controls.Add(_toastPanel);
        _toastPanel.BringToFront();
        _toastTimer = new System.Windows.Forms.Timer { Interval = 3600 };
        _toastTimer.Tick += (_, _) =>
        {
            _toastTimer?.Stop();
            _toastPanel?.Dispose();
            _toastPanel = null;
        };
        _toastTimer.Start();
    }

    private void OnFormClosing(object? sender, FormClosingEventArgs e)
    {
        if (!_reallyExit && _session.Manifest?.Settings.TrayAutoStart == true && _trayIcon is not null && e.CloseReason == CloseReason.UserClosing)
        {
            e.Cancel = true;
            Hide();
            _trayIcon.ShowBalloonTip(2000, "PotluckFS", "PotluckFS 已最小化到托盘；右键托盘图标可退出。", ToolTipIcon.Info);
            return;
        }
        DisableTray();
    }
}