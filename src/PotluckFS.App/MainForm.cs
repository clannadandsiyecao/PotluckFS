using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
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
    Check,
    Guide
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
    private readonly Panel _workspacePanel;
    private readonly ComboBox _workspaceCombo;
    private readonly Label _workspaceLabel;
    private int _identityOffset;
    private bool _updatingWorkspace;
    private Label? _updateLink;
    private string? _updateUrl;
    private DiscoveryResponder? _discoveryResponder;
    private System.Windows.Forms.Timer? _presenceTimer;
    private bool _presenceBusy;
    private readonly Dictionary<string, int> _presenceMisses = new(StringComparer.OrdinalIgnoreCase);
    private readonly Label _roleLabel;
    private readonly Panel _sidebar;
    private readonly Panel _topBar;
    private WelcomePage? _welcomePage;
    private string _toastMessage = string.Empty;
    private int _bulkUpdateDepth;
    private bool _windowUpdateLocked;

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool LockWindowUpdate(IntPtr hWndLock);
    private PageKind _currentPage = PageKind.Dashboard;
    private bool _refreshing;
    private bool _refreshQueued;
    private bool _updatingTopBar;
    private bool _reallyExit;
    private NotifyIcon? _trayIcon;
    private ToastPanel? _toastPanel;
    private System.Windows.Forms.Timer? _toastTimer;

    public MainForm(AppSession session, bool startMinimized)
    {
        _session = session;
        _startMinimized = startMinimized;
        Text = "PotluckFS — 局域网共享文件夹管理工具";
        Ui.EnableDpiScaling(this);
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(1200, 760);
        MinimumSize = new Size(960, 620);
        BackColor = Theme.Background;
        Font = Theme.Font(9.25f);
        try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { Icon = SystemIcons.Application; }
        DoubleBuffered = true;
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint, true);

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
        bottom.Controls.Add(new Label { Text = "v0.2.5 · Windows 原生能力", AutoSize = true, Font = Theme.Font(8f), ForeColor = Theme.TextMuted, BackColor = Color.White, Location = new Point(18, 52) });
        bottom.Controls.Add(new Label { Text = "文件默认只存一份", AutoSize = true, Font = Theme.Font(8f), ForeColor = Theme.TextMuted, BackColor = Color.White, Location = new Point(18, 69) });
        _updateLink = new Label
        {
            Text = "检查更新",
            AutoSize = true,
            Font = Theme.Font(8f),
            ForeColor = Theme.TextMuted,
            BackColor = Color.White,
            Cursor = Cursors.Hand,
            Location = new Point(18, 88),
            Visible = true
        };
        _updateLink.Click += (_, _) =>
        {
            if (!string.IsNullOrWhiteSpace(_updateUrl))
            {
                try { Process.Start(new ProcessStartInfo(_updateUrl) { UseShellExecute = true }); } catch { }
            }
            else
            {
                _ = CheckForUpdatesAsync(manual: true);
            }
        };
        bottom.Controls.Add(_updateLink);

        _workspacePanel = new Panel { Dock = DockStyle.Top, Height = 132, BackColor = Color.White };
        _workspaceLabel = new Label
        {
            Text = "我的共享",
            AutoSize = true,
            Font = Theme.Font(8.5f, FontStyle.Bold),
            ForeColor = Theme.TextSecondary,
            BackColor = Color.White,
            Location = new Point(18, 8)
        };
        _workspaceCombo = Ui.ComboBox(Array.Empty<string>(), 190);
        _workspaceCombo.DropDownStyle = ComboBoxStyle.DropDownList;
        _workspaceCombo.Location = new Point(16, 30);
        _workspaceCombo.Width = 194;
        _workspaceCombo.SelectedIndexChanged += (_, _) => OnWorkspaceChanged();
        var newShareButton = Ui.SecondaryButton("＋ 新建共享", 94);
        newShareButton.Height = 30;
        newShareButton.Location = new Point(16, 68);
        newShareButton.Click += (_, _) => OpenInitWizard();
        var joinShareButton = Ui.SecondaryButton("加入共享", 94);
        joinShareButton.Height = 30;
        joinShareButton.Location = new Point(116, 68);
        joinShareButton.Click += (_, _) => OpenJoinWizard();
        _workspacePanel.Controls.Add(_workspaceLabel);
        _workspacePanel.Controls.Add(_workspaceCombo);
        _workspacePanel.Controls.Add(newShareButton);
        _workspacePanel.Controls.Add(joinShareButton);
        _workspacePanel.Paint += (_, e) =>
        {
            using var pen = new Pen(Theme.Border);
            e.Graphics.DrawLine(pen, 16, _workspacePanel.Height - 1, _workspacePanel.Width - 16, _workspacePanel.Height - 1);
        };
        _workspaceLabel.Text = "我的共享（可同时保留多套）";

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
        AddNav(PageKind.Guide, "使用说明", "\uE946");

        _sidebar.Controls.Add(_navPanel);
        _sidebar.Controls.Add(_workspacePanel);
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

        _toastPanel = new ToastPanel { Visible = false, BackColor = Color.FromArgb(0x1E, 0x29, 0x3B), Padding = new Padding(16, 10, 16, 10) };
        Controls.Add(_toastPanel);
        _toastTimer = new System.Windows.Forms.Timer { Interval = 3600 };
        _toastTimer.Tick += (_, _) =>
        {
            _toastTimer?.Stop();
            if (_toastPanel is not null) _toastPanel.Visible = false;
        };
        Resize += (_, _) => PositionToast();

        _session.Changed += OnSessionChanged;
        Shown += (_, _) =>
        {
            // 托盘静默启动需要隐藏窗口，等隐藏后再构建页面和托盘；其余情况已在 OnLoad 中完成首屏构建。
            if (_startMinimized && _session.Manifest is not null)
            {
                FitToScreen();
                Hide();
                BeginInvoke(new Action(() =>
                {
                    if (!IsDisposed) OnShown();
                }));
            }
        };
        FormClosing += OnFormClosing;
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        // 在窗口真正显示前完成首屏页面、顶部栏与托盘初始化，
        // 这样 WS_EX_COMPOSITED 不会让用户看到尚未绘制完成的首帧（黑框/空白壳）。
        if (!(_startMinimized && _session.Manifest is not null))
        {
            FitToScreen();
            OnShown();
        }
    }

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= 0x02000000; // WS_EX_COMPOSITED：整窗双缓冲，消除切换页面和刷新控件时的闪烁
            return cp;
        }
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
            SyncDiscoveryResponder();
        }
        else
        {
            ShowWelcome();
            if (_session.ManifestCorrupted)
                ShowToast("配置文件存在但无法解析，已保留原文件副本；为避免覆盖，请先人工处理原配置后再新建或加入共享。", "danger");
            else if (_session.IncompleteShareArchived)
                ShowToast("旧版共享未完成，已备份旧记录并回到创建流程", "warning");
        }
        UpdateTopBar();
        _ = CheckForUpdatesAsync(manual: false);
        if (_startMinimized && _session.Manifest is not null)
        {
            EnableTray();
            Hide();
            if (_trayIcon is not null) _trayIcon.ShowBalloonTip(2500, "PotluckFS", "PotluckFS 正在后台托盘运行。", ToolTipIcon.Info);
        }
        StartPresenceTimer();
    }

    private async Task CheckForUpdatesAsync(bool manual)
    {
        if (_session.IsDemo)
        {
            if (manual) ShowToast("演示模式不检查更新。", "info");
            return;
        }
        if (manual && _updateLink is not null)
        {
            _updateLink.Text = "正在检查更新…";
            _updateLink.ForeColor = Theme.TextMuted;
        }
        var current = typeof(MainForm).Assembly.GetName().Version?.ToString(3) ?? "0.0.0";
        var result = await UpdateService.CheckAsync(current);
        if (IsDisposed) return;
        if (result.Success && result.Update is not null)
        {
            _updateUrl = result.Update.ReleaseUrl;
            if (_updateLink is not null)
            {
                _updateLink.Text = $"发现新版本 v{result.Update.VersionText} · 查看下载";
                _updateLink.ForeColor = Theme.Primary;
                _updateLink.Font = Theme.Font(8f, FontStyle.Bold);
            }
            if (manual) ShowToast($"发现新版本 v{result.Update.VersionText}，点击左下角“查看下载”打开发布页。", "success");
        }
        else if (manual)
        {
            if (_updateLink is not null && string.IsNullOrWhiteSpace(_updateUrl))
            {
                _updateLink.Text = "检查更新";
                _updateLink.ForeColor = Theme.TextMuted;
            }
            ShowToast(result.Success ? result.Message : result.Message, result.Success ? "success" : "warning");
        }
        else if (_updateLink is not null && string.IsNullOrWhiteSpace(_updateUrl))
        {
            _updateLink.Text = "检查更新";
            _updateLink.ForeColor = Theme.TextMuted;
        }
    }

    private void UpdateWorkspaceCombo()
    {
        _updatingWorkspace = true;
        try
        {
            _workspaceCombo.Items.Clear();
            var workspaces = _session.Workspaces;
            foreach (var slot in workspaces)
            {
                string role = slot.Manifest is null ? "配置异常"
                    : ManifestService.GetMaster(slot.Manifest) is not null && slot.Manifest.Nodes.Any(n => n.Id == slot.Manifest.MasterNodeId && AppPaths.IsLocalNode(n)) ? "自建"
                    : "已加入";
                _workspaceCombo.Items.Add($"{slot.DisplayName}（{role}）");
            }
            var activeIndex = workspaces.ToList().FindIndex(s => s.Id == _session.ActiveWorkspaceId);
            if (activeIndex >= 0) _workspaceCombo.SelectedIndex = activeIndex;
            else _workspaceCombo.SelectedIndex = -1;
            _workspaceCombo.Enabled = workspaces.Count > 0 && !_session.IsDemo;
        }
        finally
        {
            _updatingWorkspace = false;
        }
    }

    private void OnWorkspaceChanged()
    {
        if (_updatingWorkspace || _session.IsDemo) return;
        var index = _workspaceCombo.SelectedIndex;
        if (index < 0 || index >= _session.Workspaces.Count) return;
        var target = _session.Workspaces[index];
        if (target.Id == _session.ActiveWorkspaceId) return;
        if (_session.NeedsIdentityBinding && !Confirm("切换共享", "当前共享尚未选择使用者，切换后仍会保留记录。是否继续？")) 
        {
            UpdateWorkspaceCombo();
            return;
        }
        if (!_session.SwitchWorkspace(target.Id)) return;
        _currentPage = PageKind.Dashboard;
        RefreshAll();
        ShowToast($"已切换到共享“{_session.Manifest?.ShareName}”。", "info");
    }

    public void BeginBulkUpdate()
    {
        if (Interlocked.Increment(ref _bulkUpdateDepth) == 1 && IsHandleCreated && !IsDisposed)
        {
            // LockWindowUpdate 会连同所有子控件一起冻结绘制，重建完成后一次性刷新整窗，避免逐控件重绘闪烁。
            _windowUpdateLocked = LockWindowUpdate(Handle);
        }
    }

    public void EndBulkUpdate()
    {
        if (Interlocked.Decrement(ref _bulkUpdateDepth) > 0) return;
        if (_bulkUpdateDepth < 0) Interlocked.Exchange(ref _bulkUpdateDepth, 0);
        if (_windowUpdateLocked)
        {
            LockWindowUpdate(IntPtr.Zero);
            _windowUpdateLocked = false;
        }
        if (!IsDisposed && IsHandleCreated)
        {
            Invalidate(true);
            Update();
        }
    }

    public void Navigate(PageKind kind, bool refresh = true)
    {
        if (_session.Manifest is null)
        {
            ShowWelcome();
            return;
        }
        BeginBulkUpdate();
        try
        {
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
            foreach (var (key, value) in _pages)
            {
                bool shouldShow = key == kind;
                if (value.Visible != shouldShow) value.Visible = shouldShow;
            }
            if (!page.Visible) page.Visible = true;
            if (_content.Controls.GetChildIndex(page) != 0) page.BringToFront();
            foreach (var (key, button) in _navButtons) button.SetSelected(key == kind);
            if (refresh) page.RefreshData();
            UpdateIdentityCombo();
        }
        finally
        {
            EndBulkUpdate();
        }
    }

    private PageBase CreatePage(PageKind kind) => kind switch
    {
        PageKind.Dashboard => new DashboardPage(_session, this),
        PageKind.Members => new MembersPage(_session, this),
        PageKind.Storage => new StoragePage(_session, this),
        PageKind.Audit => new AuditPage(_session, this),
        PageKind.Recovery => new RecoveryPage(_session, this),
        PageKind.Check => new CheckPage(_session, this),
        PageKind.Guide => new GuidePage(_session, this),
        _ => new DashboardPage(_session, this)
    };

    private void ShowWelcome()
    {
        BeginBulkUpdate();
        try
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
            foreach (var button in _navButtons.Values)
            {
                button.SetSelected(false);
                button.Enabled = false;
            }
        }
        finally
        {
            EndBulkUpdate();
        }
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
        if (_refreshing || _refreshQueued) return;
        // 按钮点击里的 Session.Save() 和随后的 RefreshAll() 合并为一次消息循环末尾的刷新，
        // 既避免同一操作刷新两遍，也避免在按钮 Click 事件中销毁当前页面控件造成闪烁或异常。
        if (IsHandleCreated && !InvokeRequired)
        {
            _refreshQueued = true;
            BeginInvoke(new Action(() =>
            {
                _refreshQueued = false;
                if (IsDisposed) return;
                PerformRefreshAll();
            }));
            return;
        }
        if (InvokeRequired)
        {
            BeginInvoke(new Action(RefreshAll));
            return;
        }
        PerformRefreshAll();
    }

    private void PerformRefreshAll()
    {
        if (_refreshing) return;
        _refreshing = true;
        BeginBulkUpdate();
        try
        {
            if (_session.Manifest is null)
            {
                SyncDiscoveryResponder();
                ShowWelcome();
                UpdateTopBar();
                return;
            }
            foreach (var button in _navButtons.Values) button.Enabled = true;
            if (_welcomePage is not null && _welcomePage.Visible) _welcomePage.Visible = false;
            Navigate(_currentPage, refresh: true);
            UpdateTopBar();
            SyncDiscoveryResponder();
        }
        finally
        {
            EndBulkUpdate();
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
                _shareLabel.Text = _session.ManifestCorrupted ? "配置文件异常" : "尚未加入共享";
                _pathLabel.Text = _session.ManifestCorrupted ? "原配置未被覆盖，请人工处理后重启" : "创建新共享，或加入已有共享开始使用";
                _syncLabel.Text = "最后同步 —";
                _roleLabel.Visible = false;
                _identityCombo.Visible = false;
                UpdateWorkspaceCombo();
                return;
            }
            _shareLabel.Text = $"共享：{m.ShareName}" + (m.IsDemo ? "  ·  演示模式" : string.Empty);
            _pathLabel.Text = $"统一访问入口：{m.LocalEntryPath}";
            _syncLabel.Text = m.LastMappingSyncAt is null
                ? $"入口映射 未刷新 · revision {m.Revision}"
                : $"入口映射 {Formatting.Time(m.LastMappingSyncAt)} · revision {m.Revision}";
            _roleLabel.Visible = !m.IsDemo;
            if (_session.ActiveMember is not null)
            {
                _roleLabel.Text = _session.ActiveMember is not null
                    ? $"{_session.ActiveMember.DisplayName} · {Formatting.Role(_session.ActiveMember.Role)}"
                    : "未绑定当前使用者";
                if (_session.ActiveMember is not null)
                {
                    _roleLabel.ForeColor = _session.ActiveMember.Role == MemberRole.Master ? Theme.Primary : _session.ActiveMember.Role == MemberRole.DeputyAdmin ? Theme.Secondary : Theme.TextSecondary;
                    _roleLabel.BackColor = _session.ActiveMember.Role == MemberRole.Master ? Theme.PrimarySoft : _session.ActiveMember.Role == MemberRole.DeputyAdmin ? Theme.SecondarySoft : Color.FromArgb(0xF1, 0xF5, 0xF9);
                }
                else
                {
                    _roleLabel.ForeColor = Theme.Warning;
                    _roleLabel.BackColor = Color.FromArgb(0xFF, 0xF4, 0xE5);
                }
            }
            UpdateIdentityCombo();
            UpdateWorkspaceCombo();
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
        var active = m.Members.Where(x => x.IsActive).ToList();
        _identityCombo.Visible = active.Count > 0;
        _updatingTopBar = true;
        try
        {
            _identityCombo.Items.Clear();
            _identityOffset = 0;
            if (!m.IsDemo)
            {
                if (_session.ActiveMember is null)
                {
                    _identityCombo.Items.Add("选择当前使用者…");
                    _identityOffset = 1;
                }
            }
            foreach (var member in active)
                _identityCombo.Items.Add($"{member.DisplayName} · {Formatting.Role(member.Role)}");
            if (_session.ActiveMember is not null)
            {
                int index = active.FindIndex(x => x.Id == _session.ActiveMember.Id);
                if (index >= 0) _identityCombo.SelectedIndex = index + _identityOffset;
            }
            else
            {
                _identityCombo.SelectedIndex = m.IsDemo ? -1 : 0;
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
        if (m is null || _identityCombo.SelectedIndex < _identityOffset) return;
        var active = m.Members.Where(x => x.IsActive).ToList();
        int index = _identityCombo.SelectedIndex - _identityOffset;
        if (index < 0 || index >= active.Count) return;
        var target = active[index];
        if (_session.ActiveMember?.Id == target.Id) return;
        _session.SwitchIdentity(target.Id);
        ShowToast(m.IsDemo
            ? $"演示身份已切换为 {target.DisplayName}（{Formatting.Role(target.Role)}）。"
            : $"当前使用者已设为 {target.DisplayName}（{Formatting.Role(target.Role)}）。", "info");
    }

    public async void OpenInitWizard()
    {
        ClusterManifest manifest;
        Member master;
        bool deferredPrivileged;
        bool auditSelected;
        bool registerTasks;
        try
        {
            _session.BeginDraftWorkspace();
            using var wizard = new InitWizardForm();
            if (wizard.ShowDialog(this) != DialogResult.OK || wizard.CreatedManifest is null || wizard.CreatedMaster is null)
            {
                _session.CancelDraftWorkspace();
                return;
            }
            manifest = wizard.CreatedManifest;
            master = wizard.CreatedMaster;
            var conflict = FindWorkspaceConflict(manifest, checkClusterId: false);
            if (conflict is not null)
            {
                _session.CancelDraftWorkspace();
                ShowToast(conflict, "warning");
                return;
            }
            deferredPrivileged = wizard.DeferredPrivilegedSetup;
            auditSelected = wizard.CreatedAuditSelected;
            registerTasks = wizard.CreatedRegisterTasks;
            _session.CommitDraftWorkspace(manifest, master);
        }
        catch (Exception ex)
        {
            _session.CancelDraftWorkspace();
            ShowToast("创建共享失败：" + ex.Message, "danger");
            return;
        }
        _currentPage = PageKind.Dashboard;
        Navigate(PageKind.Dashboard);
        var setupNote = string.Empty;
        if (deferredPrivileged)
        {
            ShowToast("共享已创建，正在等待管理员授权以完成共享发布与系统配置…", "warning");
            Cursor = Cursors.WaitCursor;
            try
            {
                var req = new ElevatedRequest
                {
                    Op = "apply-init",
                    AuditSelected = auditSelected,
                    RegisterTasks = registerTasks,
                    WorkspaceRoot = _session.ActiveWorkspaceRoot
                };
                var elevatedOk = ElevatedHelper.RunElevated(req, out var elevatedResp, out var elevatedErr);
                var updated = _session.Store.Load();
                if (updated is not null)
                {
                    manifest = updated;
                    _session.SetCluster(updated, ManifestService.GetMaster(updated));
                }
                if (!elevatedOk)
                    setupNote = elevatedErr + (string.IsNullOrWhiteSpace(elevatedResp?.Message) ? string.Empty : "：" + elevatedResp.Message);
            }
            catch (Exception ex)
            {
                setupNote = ex.Message;
            }
            finally
            {
                Cursor = Cursors.Default;
            }
            RefreshAll();
            if (!string.IsNullOrEmpty(setupNote))
                ShowToast("共享已创建，但系统配置未完成：" + setupNote + "。可在“检查与修复”中点击修复重试。", "warning");
        }
        if (!manifest.Backup.Enabled)
        {
            if (setupNote.Length == 0) ShowToast("共享已创建。备份已跳过：请尽快在“文件恢复中心”配置备份。", "warning");
            return;
        }
        if (setupNote.Length == 0) ShowToast("共享已创建，正在执行首次备份并校验…", "success");
        Cursor = Cursors.WaitCursor;
        try
        {
            var backup = await BackupService.RunBackupAsync(manifest, _session.Store, master);
            _session.Save();
            if (setupNote.Length == 0)
            {
                if (backup.Success) ShowToast("共享已创建，首次备份完成并已逐文件校验。", "success");
                else ShowToast("共享已创建，但首次备份未完成：" + backup.Message, "warning");
            }
        }
        catch (Exception ex)
        {
            _session.Save();
            if (setupNote.Length == 0) ShowToast("共享已创建，但首次备份失败：" + ex.Message, "warning");
        }
        finally
        {
            Cursor = Cursors.Default;
        }
    }

    public void OpenJoinWizard()
    {
        ClusterManifest joined;
        Member? joinedMember;
        List<string> warnings;
        try
        {
            _session.BeginDraftWorkspace();
            using var wizard = new JoinWizardForm();
            if (wizard.ShowDialog(this) != DialogResult.OK || wizard.JoinedManifest is null)
            {
                _session.CancelDraftWorkspace();
                return;
            }
            joined = wizard.JoinedManifest;
            joinedMember = wizard.JoinedMember;
            var conflict = FindWorkspaceConflict(joined, checkClusterId: true);
            if (conflict is not null)
            {
                _session.CancelDraftWorkspace();
                ShowToast(conflict, "warning");
                return;
            }
            warnings = wizard.Warnings.ToList();
            _session.CommitDraftWorkspace(joined, joinedMember);
        }
        catch (Exception ex)
        {
            _session.CancelDraftWorkspace();
            ShowToast("加入共享失败：" + ex.Message, "danger");
            return;
        }
        _currentPage = PageKind.Dashboard;
        Navigate(PageKind.Dashboard);
        var committed = _session.Manifest;
        if (committed is not null)
        {
            // 提交工作区后再次确认桌面快捷方式存在（部分系统在向导阶段创建可能受临时状态影响）。
            try
            {
                var entry = string.IsNullOrWhiteSpace(committed.LocalEntryPath)
                    ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "PotluckFS_共享入口", committed.ShareName)
                    : committed.LocalEntryPath;
                var lnk = DesktopShortcutService.CreateForShare(
                    DesktopShortcutService.ResolveShortcutName(committed),
                    DesktopShortcutService.ResolveShareTarget(committed, entry));
                if (warnings.Count == 0)
                    ShowToast($"已加入共享，桌面快捷方式已创建：{Path.GetFileName(lnk)}。", "success");
            }
            catch (Exception ex)
            {
                warnings.Add("桌面快捷方式创建失败：" + ex.Message);
            }
        }
        if (warnings.Count > 0)
            ShowToast($"已保存加入配置，但有 {warnings.Count} 项未完成（如入口映射、凭据或共享未发布）：{warnings[0]}。可在“检查与修复”查看详情。", "warning");
        else if (committed is null)
            ShowToast("已加入共享，统一访问入口已建立。", "success");
    }

    private string? FindWorkspaceConflict(ClusterManifest candidate, bool checkClusterId)
    {
        static string Norm(string? path)
        {
            if (string.IsNullOrWhiteSpace(path)) return string.Empty;
            try { return Path.GetFullPath(path).TrimEnd('\\', '/').ToLowerInvariant(); } catch { return path.Trim().ToLowerInvariant(); }
        }
        var entry = Norm(candidate.LocalEntryPath);
        var storagePaths = candidate.Units.Select(u => Norm(u.PhysicalPath)).Where(p => p.Length > 0).ToList();
        foreach (var slot in _session.Workspaces)
        {
            var em = slot.Manifest;
            if (em is null) continue;
            if (checkClusterId && !string.IsNullOrWhiteSpace(em.ClusterId) && string.Equals(em.ClusterId, candidate.ClusterId, StringComparison.OrdinalIgnoreCase))
                return $"本机已经加入过共享“{em.ShareName}”，无需重复加入；可在左侧“我的共享”切换查看。";
            if (entry.Length > 0 && string.Equals(entry, Norm(em.LocalEntryPath), StringComparison.OrdinalIgnoreCase))
                return $"统一访问入口与现有共享“{em.ShareName}”相同，请为新共享选择不同的入口文件夹。";
            foreach (var existingUnit in em.Units)
            {
                var ep = Norm(existingUnit.PhysicalPath);
                if (ep.Length > 0 && storagePaths.Contains(ep, StringComparer.OrdinalIgnoreCase))
                    return $"所选共享文件夹与现有共享“{em.ShareName}”的文件夹重复，请为新共享选择不同的实际存储文件夹。";
            }
        }
        return null;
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
        var results = await Task.Run(() => ScheduledTaskService.RegisterCoreTasks(exe, hour, archiveHour,
            includeSync: true,
            includeBackup: m?.Backup.Enabled ?? true,
            includeArchive: m?.Settings.AuditArchiveEnabled ?? true,
            includeCleanup: false));
        var lines = results.Select(r => (r.Success ? "✓ " : "✕ ") + r.TaskName + "：" + r.Detail.Replace("\r", "").Replace("\n", " "));
        if (m is not null && _session.ActiveMember is not null)
        {
            var localNode = m.Nodes.FirstOrDefault(n => !string.IsNullOrWhiteSpace(n.HostName)
                && n.HostName.Equals(Environment.MachineName, StringComparison.OrdinalIgnoreCase));
            if (localNode is not null)
            {
                localNode.SyncTaskOk = results.FirstOrDefault(r => r.TaskName.EndsWith("\\Sync", StringComparison.OrdinalIgnoreCase))?.Success == true;
                localNode.BackupTaskOk = !m.Backup.Enabled || results.FirstOrDefault(r => r.TaskName.EndsWith("\\Backup", StringComparison.OrdinalIgnoreCase))?.Success == true;
            }
            ManifestService.AddLog(m, _session.ActiveMember, "注册计划任务", localNode?.DisplayName ?? "系统任务计划程序", results.All(r => r.Success) ? "成功" : "部分成功", string.Join("；", results.Select(r => $"{r.TaskName}:{(r.Success ? "成功" : "失败")}")));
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
                var otherTrayEnabled = _session.Workspaces.Any(s => s.Id != _session.ActiveWorkspaceId && s.Manifest?.Settings.TrayAutoStart == true);
                if (!otherTrayEnabled)
                {
                    try { await Task.Run(() => ScheduledTaskService.DeleteTask("Tray")); } catch { }
                }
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
            menu.Items.Add("立即修复入口映射", null, (_, _) => RunTrayTask("sync"));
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
                    int failed = links.Count(l => !l.Success);
                    var localNode = m.Nodes.FirstOrDefault(n => !string.IsNullOrWhiteSpace(n.HostName)
                        && n.HostName.Equals(Environment.MachineName, StringComparison.OrdinalIgnoreCase));
                    if (localNode is not null) localNode.PendingMappings = failed;
                    if (_session.ActiveMember is not null)
                        ManifestService.AddLog(m, _session.ActiveMember, "刷新入口映射", localNode?.DisplayName ?? m.ShareName,
                            failed == 0 ? "成功" : (links.Count > 0 && failed < links.Count ? "部分成功" : "失败"),
                            $"{links.Count(l => l.Success)}/{links.Count}");
                    _session.Save();
                    _trayIcon?.ShowBalloonTip(2500, "PotluckFS",
                        failed == 0 ? "入口映射已刷新。" : $"{failed} 个入口未更新，请查看“检查与修复”。",
                        failed == 0 ? ToolTipIcon.Info : ToolTipIcon.Warning);
                }
                catch (Exception ex) { _trayIcon?.ShowBalloonTip(2500, "PotluckFS", "刷新入口映射失败：" + ex.Message, ToolTipIcon.Warning); }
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
        if (!IsHandleCreated || _toastPanel is null) return;
        Color back = kind switch
        {
            "success" => Theme.Success,
            "warning" => Theme.Warning,
            "danger" => Theme.Danger,
            _ => Color.FromArgb(0x1E, 0x29, 0x3B)
        };
        _toastMessage = message ?? string.Empty;
        _toastPanel.Message = _toastMessage;
        _toastPanel.BackColor = back;
        var font = Theme.Font(9.25f);
        int maxTextWidth = Math.Min(620, Math.Max(220, ClientSize.Width - 160));
        var measured = TextRenderer.MeasureText(_toastMessage, font, new Size(maxTextWidth, 0),
            TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl);
        int textWidth = Math.Min(maxTextWidth, Math.Max(40, measured.Width));
        int textHeight = Math.Max(18, measured.Height);
        _toastPanel.Size = new Size(textWidth + 32, textHeight + 20);
        using var path = Theme.RoundedRect(new Rectangle(0, 0, _toastPanel.Width, _toastPanel.Height), 10);
        _toastPanel.Region?.Dispose();
        _toastPanel.Region = new Region(path);
        PositionToast();
        _toastPanel.Visible = true;
        _toastPanel.BringToFront();
        _toastPanel.Invalidate();
        _toastTimer?.Stop();
        _toastTimer?.Start();
    }

    private void PositionToast()
    {
        if (_toastPanel is null) return;
        _toastPanel.Location = new Point(Math.Max(12, ClientSize.Width - _toastPanel.Width - 28),
            Math.Max(12, ClientSize.Height - _toastPanel.Height - 28));
    }

    private bool AnyWorkspaceTrayEnabled() => _session.Workspaces.Any(s => s.Manifest?.Settings.TrayAutoStart == true)
                                               || _session.Manifest?.Settings.TrayAutoStart == true;

    private void OnFormClosing(object? sender, FormClosingEventArgs e)
    {
        if (!_reallyExit && AnyWorkspaceTrayEnabled() && _trayIcon is not null && e.CloseReason == CloseReason.UserClosing)
        {
            e.Cancel = true;
            Hide();
            _trayIcon.ShowBalloonTip(2000, "PotluckFS", "PotluckFS 已最小化到托盘；右键托盘图标可退出。", ToolTipIcon.Info);
            return;
        }
        DisableTray();
        try { _presenceTimer?.Stop(); _presenceTimer?.Dispose(); } catch { }
        _presenceTimer = null;
        try { _discoveryResponder?.Dispose(); } catch { }
        _discoveryResponder = null;
    }

    private DiscoveryResponse HandleDiscoveryJoin(DiscoveryProbe probe, IPAddress remote)
    {
        if (IsDisposed || !IsHandleCreated)
            return new DiscoveryResponse { Ok = false, Message = "主用户程序当前不可用。" };
        if (InvokeRequired)
        {
            try
            {
                return (DiscoveryResponse)Invoke(new Func<DiscoveryProbe, IPAddress, DiscoveryResponse>(HandleDiscoveryJoin), probe, remote);
            }
            catch (Exception ex)
            {
                return new DiscoveryResponse { Ok = false, Message = "主用户程序未能处理申请：" + ex.Message };
            }
        }
        try
        {
            return HandleDiscoveryJoinOnUi(probe);
        }
        catch (Exception ex)
        {
            return new DiscoveryResponse { Ok = false, Message = "主用户程序处理申请失败：" + ex.Message };
        }
    }

    private DiscoveryResponse HandleDiscoveryJoinOnUi(DiscoveryProbe probe)
    {
        if (string.Equals(probe.Request, "presence", StringComparison.OrdinalIgnoreCase))
            return HandlePresenceOnUi(probe);

        var clusterId = (probe.ClusterId ?? string.Empty).Trim();
        var slot = _session.Workspaces.FirstOrDefault(s =>
            s.Manifest is { IsDemo: false, Settings.DiscoveryEnabled: true } m
            && string.Equals(m.ClusterId, clusterId, StringComparison.OrdinalIgnoreCase)
            && m.Nodes.Any(n => n.Id == m.MasterNodeId && AppPaths.IsLocalNode(n)));
        var manifest = slot?.Manifest;
        if (slot is null || manifest is null)
            return new DiscoveryResponse { Ok = false, Message = "找不到对应的共享，可能该共享未开启局域网发现或当前不是主用户电脑。" };

        var code = (probe.JoinCode ?? string.Empty).Trim();
        var expected = manifest.Settings.JoinCode?.Trim() ?? string.Empty;
        if (expected.Length != 6 || !string.Equals(expected, code, StringComparison.Ordinal))
            return new DiscoveryResponse { Ok = false, Message = "加入码不正确。请查看主用户电脑“设置 → 局域网发现与加入码”中的 6 位加入码。" };

        if (string.Equals(probe.Request, "join-status", StringComparison.OrdinalIgnoreCase))
        {
            var requestId = (probe.RequestId ?? string.Empty).Trim();
            var req = manifest.JoinRequests.FirstOrDefault(x => string.Equals(x.Id, requestId, StringComparison.OrdinalIgnoreCase));
            if (req is null)
                return new DiscoveryResponse { Ok = false, Message = "加入申请已不存在（可能主用户已重新打开共享或清理了申请记录），请重新提交申请。" };
            if (req.Status == "已批准")
            {
                return new DiscoveryResponse
                {
                    Ok = true,
                    RequestId = req.Id,
                    RequestStatus = req.Status,
                    MemberId = req.MemberId,
                    PackageJson = JoinPackageService.Export(manifest),
                    Message = "主用户已批准加入。"
                };
            }
            if (req.Status == "已拒绝")
                return new DiscoveryResponse { Ok = true, RequestId = req.Id, RequestStatus = req.Status, Message = "主用户已拒绝本次加入申请。" };
            return new DiscoveryResponse { Ok = true, RequestId = req.Id, RequestStatus = "待处理", Message = "等待主用户处理。" };
        }

        // join-request：新成员无需主用户预先在成员列表中添加，直接提交申请，由主用户批准或拒绝。
        static string Clean(string? value, int max) => ((value ?? string.Empty).Trim().Length > max ? (value ?? string.Empty).Trim()[..max] : (value ?? string.Empty).Trim());
        var display = Clean(probe.DisplayName, 40);
        var nodeName = Clean(probe.NodeName, 64);
        var account = Clean(probe.WindowsAccount, 120);
        if (string.IsNullOrWhiteSpace(display)) display = "新成员";
        if (string.IsNullOrWhiteSpace(nodeName))
            return new DiscoveryResponse { Ok = false, Message = "申请中缺少本机电脑名。" };
        if (string.IsNullOrWhiteSpace(account)) account = $"{nodeName}\\{display}";

        // 已存在相同 Windows 账号的正式成员：直接返回配置，不重复建成员。
        var existing = manifest.Members.FirstOrDefault(x => x.IsActive && x.Role != MemberRole.Master
            && !string.IsNullOrWhiteSpace(x.WindowsAccount)
            && string.Equals(x.WindowsAccount.Trim(), account, StringComparison.OrdinalIgnoreCase));
        if (existing is not null)
        {
            return new DiscoveryResponse
            {
                Ok = true, RequestStatus = "已批准", MemberId = existing.Id, RequestId = "existing-" + existing.Id,
                PackageJson = JoinPackageService.Export(manifest), Message = "你已是该共享成员，已直接返回配置。"
            };
        }

        var pending = manifest.JoinRequests.FirstOrDefault(x => x.Status == "待处理"
            && string.Equals(x.NodeName, nodeName, StringComparison.OrdinalIgnoreCase)
            && string.Equals(x.WindowsAccount, account, StringComparison.OrdinalIgnoreCase));
        if (pending is not null)
            return new DiscoveryResponse { Ok = true, RequestId = pending.Id, RequestStatus = "待处理", Message = "申请已提交，等待主用户批准。" };

        // 显示名避免与现有成员或待处理申请重名，保证主用户批准时可以直接创建成员。
        var baseDisplay = display;
        var candidateName = baseDisplay;
        var suffix = 1;
        while (manifest.Members.Any(x => x.IsActive && x.DisplayName.Equals(candidateName, StringComparison.OrdinalIgnoreCase))
               || manifest.JoinRequests.Any(x => x.Status == "待处理" && x.DisplayName.Equals(candidateName, StringComparison.OrdinalIgnoreCase)))
        {
            candidateName = $"{baseDisplay}@{nodeName}" + (suffix > 1 ? "-" + suffix : string.Empty);
            if (candidateName.Length > 60) candidateName = candidateName[..60];
            suffix++;
        }

        // 只保留最近的处理记录，避免申请记录无限增长。
        manifest.JoinRequests.RemoveAll(x => x.Status != "待处理" && x.ProcessedAt is { } t && t < DateTimeOffset.Now.AddHours(-6));
        var request = new JoinRequest
        {
            Id = "jr-" + Guid.NewGuid().ToString("N")[..12],
            DisplayName = candidateName,
            NodeName = nodeName,
            WindowsAccount = account,
            RequestedAt = DateTimeOffset.Now,
            InviteCode = string.Empty,
            Status = "待处理"
        };
        manifest.JoinRequests.Add(request);
        _session.SaveWorkspace(slot);
        ShowToast($"收到来自“{request.DisplayName}”的加入申请，请到“成员与权限”中批准或拒绝。", "info");
        return new DiscoveryResponse { Ok = true, RequestId = request.Id, RequestStatus = "待处理", Message = "申请已提交，等待主用户批准。" };
    }

    private DiscoveryResponse HandlePresenceOnUi(DiscoveryProbe probe)
    {
        var clusterId = (probe.ClusterId ?? string.Empty).Trim();
        var nodeName = (probe.NodeName ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(clusterId) || string.IsNullOrWhiteSpace(nodeName))
            return new DiscoveryResponse { Ok = false, Message = "在线心跳缺少共享标识或电脑标识。" };

        var slot = _session.Workspaces.FirstOrDefault(s =>
            s.Manifest is { IsDemo: false } m && string.Equals(m.ClusterId, clusterId, StringComparison.OrdinalIgnoreCase));
        var manifest = slot?.Manifest;
        if (slot is null || manifest is null)
            return new DiscoveryResponse { Ok = false, Message = "不属于本机登记的共享。" };

        var masterNode = manifest.Nodes.FirstOrDefault(n => n.Id == manifest.MasterNodeId);
        if (masterNode is null || !AppPaths.IsLocalNode(masterNode))
            return new DiscoveryResponse { Ok = false, Message = "当前电脑不是该共享主节点，不能接收在线心跳。" };

        var remote = manifest.Nodes.FirstOrDefault(n => !AppPaths.IsLocalNode(n)
            && (n.Id.Equals(nodeName, StringComparison.OrdinalIgnoreCase)
                || (!string.IsNullOrWhiteSpace(n.HostName) && n.HostName.Equals(nodeName, StringComparison.OrdinalIgnoreCase))));
        if (remote is null)
        {
            // 即使主用户清单里暂时没有匹配到这台电脑（例如通过配置包加入或节点 ID 不一致），
            // 也要回复“主节点在线”，避免成员端仅因节点匹配失败就把主用户误判为离线。
            return new DiscoveryResponse
            {
                Ok = true,
                RequestStatus = "presence",
                NodeName = masterNode.Id,
                Message = "主节点在线；该电脑尚未登记到主节点清单，未更新其在线状态。"
            };
        }

        var now = DateTimeOffset.Now;
        var changed = !remote.IsOnline;
        remote.IsOnline = true;
        remote.LastSeenAt = now;
        remote.LastPresenceAt = now;
        if (changed)
            _session.SaveWorkspace(slot);

        return new DiscoveryResponse
        {
            Ok = true,
            RequestStatus = "presence",
            NodeName = masterNode.Id,
            Message = "在线心跳已确认。"
        };
    }

    private void StartPresenceTimer()
    {
        if (_presenceTimer is not null || IsDisposed) return;
        _presenceTimer = new System.Windows.Forms.Timer { Interval = 6000 };
        _presenceTimer.Tick += (_, _) => _ = PresenceTickAsync();
        _presenceTimer.Start();
        _ = PresenceTickAsync();
    }

    private async Task PresenceTickAsync()
    {
        if (_presenceBusy || IsDisposed) return;
        _presenceBusy = true;
        try
        {
            var slots = _session.Workspaces.Where(s => s.Manifest is { IsDemo: false }).ToList();
            foreach (var slot in slots)
            {
                if (IsDisposed) return;
                var manifest = slot.Manifest;
                if (manifest is null) continue;
                var localNode = manifest.Nodes.FirstOrDefault(AppPaths.IsLocalNode);
                if (localNode is null) continue;

                bool dirty = false;
                if (!localNode.IsOnline) { localNode.IsOnline = true; dirty = true; }
                var now = DateTimeOffset.Now;
                localNode.LastSeenAt = now;
                var masterNode = manifest.Nodes.FirstOrDefault(n => n.Id == manifest.MasterNodeId);
                bool localIsMaster = masterNode is not null && AppPaths.IsLocalNode(masterNode);

                if (localIsMaster)
                {
                    // 只清理曾经启用实时心跳的节点；旧版客户端没有心跳字段时保持原状态，避免误报离线。
                    // 90 秒（约 15 次心跳）无响应才置离线，避免成员端短暂卡顿/网络抖动造成误判。
                    foreach (var node in manifest.Nodes.Where(n => !AppPaths.IsLocalNode(n) && n.IsOnline
                        && n.LastPresenceAt is { } seen && now - seen > TimeSpan.FromSeconds(90)))
                    {
                        node.IsOnline = false;
                        dirty = true;
                    }
                }
                else if (masterNode is not null)
                {
                    var response = await DiscoveryService.SendPresenceAsync(manifest.ClusterId, localNode.Id, 1500, masterNode.HostName);
                    if (IsDisposed) return;
                    if (response.Ok)
                    {
                        _presenceMisses.Remove(slot.Id);
                        var target = manifest.Nodes.FirstOrDefault(n => !string.IsNullOrWhiteSpace(response.NodeName)
                            && n.Id.Equals(response.NodeName, StringComparison.OrdinalIgnoreCase)) ?? masterNode;
                        if (!target.IsOnline) { target.IsOnline = true; dirty = true; }
                        if (target.LastPresenceAt is null) dirty = true;
                        target.LastSeenAt = DateTimeOffset.Now;
                        target.LastPresenceAt = DateTimeOffset.Now;
                    }
                    else
                    {
                        // UDP 心跳可能被防火墙/多网卡/虚拟网卡丢弃，不能仅凭一次心跳失败就把主用户标离线。
                        // 连续约 36 秒无心跳后，再用主电脑 445 端口（SMB 共享端口）确认；能连通就仍显示在线。
                        var misses = _presenceMisses.TryGetValue(slot.Id, out var count) ? count + 1 : 1;
                        _presenceMisses[slot.Id] = misses;
                        if (misses >= 6 && masterNode.IsOnline)
                        {
                            var reachable = await IsHostSmbPortReachableAsync(masterNode.HostName);
                            if (reachable)
                            {
                                masterNode.LastSeenAt = DateTimeOffset.Now;
                            }
                            else
                            {
                                masterNode.IsOnline = false;
                                dirty = true;
                                _presenceMisses.Remove(slot.Id);
                            }
                        }
                    }
                }

                if (dirty) _session.SaveWorkspace(slot);
            }
        }
        catch
        {
            // 在线心跳只做状态提示，网络波动不能影响主流程。
        }
        finally
        {
            _presenceBusy = false;
        }
    }

    private static async Task<bool> IsHostSmbPortReachableAsync(string? host)
    {
        var target = (host ?? string.Empty).Trim();
        if (target.Length == 0) return false;
        try
        {
            using var tcp = new TcpClient();
            var connect = tcp.ConnectAsync(target, 445);
            var completed = await Task.WhenAny(connect, Task.Delay(2000));
            if (completed != connect) return false;
            try { await connect; } catch { return false; }
            return tcp.Connected;
        }
        catch
        {
            return false;
        }
    }

    private void SyncDiscoveryResponder()
    {
        var hosting = _session.Workspaces
            .Select(s => s.Manifest)
            .Where(m => m is not null && !m.IsDemo)
            .Where(m => m!.Nodes.Any(n => n.Id == m.MasterNodeId && AppPaths.IsLocalNode(n)))
            .ToList();
        var shouldRun = hosting.Count > 0;
        if (!shouldRun)
        {
            if (_discoveryResponder is not null)
            {
                try { _discoveryResponder.Dispose(); } catch { }
                _discoveryResponder = null;
            }
            return;
        }
        if (_discoveryResponder is not null) return;
        try
        {
            _discoveryResponder = new DiscoveryResponder(() => _session.Workspaces
                .Where(s => s.Manifest is not null && !s.Manifest.IsDemo)
                .Select(s => s.Manifest!)
                .ToList(), HandleDiscoveryJoin);
            _discoveryResponder.Start();
        }
        catch
        {
            _discoveryResponder = null;
        }
    }
}