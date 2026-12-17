using PotluckFS.App.UIControls;
using PotluckFS.Core.Models;
using PotluckFS.Core.Services;
using PotluckFS.Windows;

namespace PotluckFS.App.Dialogs;

public sealed class InitWizardForm : Form
{
    private readonly Panel _content;
    private readonly Label _stepLabel;
    private readonly Label _titleLabel;
    private readonly Label _subtitleLabel;
    private readonly RoundedButton _backButton;
    private readonly RoundedButton _nextButton;
    private readonly RoundedButton _cancelButton;
    private int _step;
    private bool _created;
    private bool _skipBackupConfirmed;
    private readonly List<string> _creationNotes = new();

    // Step 1
    private TextBox _nodeBox = null!;
    private TextBox _displayBox = null!;
    private TextBox _accountBox = null!;
    // Step 2
    private TextBox _shareNameBox = null!;
    private TextBox _entryPathBox = null!;
    private CheckBox _adoptExisting = null!;
    // Step 3
    private TextBox _membersBox = null!;
    // Step 4
    private CheckBox _backupEnabled = null!;
    private TextBox _backupTarget = null!;
    private NumericUpDown _backupHour = null!;
    private NumericUpDown _backupRetention = null!;
    private CheckBox _readAudit = null!;
    private Label _skipLabel = null!;
    private CheckBox _auditDelete = null!;
    private CheckBox _auditWrite = null!;
    private CheckBox _auditPermission = null!;
    // Step 5
    private Label _summaryLabel = null!;
    private FlowLayoutPanel _resultPanel = null!;

    public ClusterManifest? CreatedManifest { get; private set; }
    public Member? CreatedMaster { get; private set; }

    public InitWizardForm()
    {
        Text = "创建新共享 — PotluckFS";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        BackColor = Color.White;
        Font = Theme.Font(9.25f);
        ClientSize = new Size(780, 660);

        var header = new Panel { Dock = DockStyle.Top, Height = 104, BackColor = Color.White, Padding = new Padding(28, 18, 28, 8) };
        _stepLabel = new Label { Text = "步骤 1 / 5", AutoSize = true, Font = Theme.Font(8.5f, FontStyle.Bold), ForeColor = Theme.Primary, BackColor = Color.White, Location = new Point(29, 16) };
        _titleLabel = new Label { Text = "本机信息", AutoSize = true, Font = Theme.Font(16f, FontStyle.Bold), ForeColor = Theme.TextPrimary, BackColor = Color.White, Location = new Point(28, 38) };
        _subtitleLabel = new Label { Text = "确认这台电脑与主用户的身份信息", AutoSize = true, Font = Theme.Font(8.75f), ForeColor = Theme.TextSecondary, BackColor = Color.White, Location = new Point(29, 72) };
        header.Controls.Add(_stepLabel);
        header.Controls.Add(_titleLabel);
        header.Controls.Add(_subtitleLabel);

        _content = new Panel { Dock = DockStyle.Fill, BackColor = Color.White, Padding = new Padding(28, 4, 28, 12), AutoScroll = true };

        var footer = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom,
            Height = 64,
            FlowDirection = FlowDirection.RightToLeft,
            WrapContents = false,
            BackColor = Color.FromArgb(0xF8, 0xFA, 0xFC),
            Padding = new Padding(24, 13, 20, 12)
        };
        _nextButton = Ui.PrimaryButton("下一步", 112);
        _nextButton.Height = 36;
        _nextButton.Click += async (_, _) => await NextAsync();
        _backButton = Ui.SecondaryButton("上一步", 96);
        _backButton.Height = 36;
        _backButton.Click += async (_, _) => { if (_step > 0) { _step--; await RenderAsync(); } };
        _cancelButton = Ui.SecondaryButton("取消", 86);
        _cancelButton.Height = 36;
        _cancelButton.Click += (_, _) => { DialogResult = DialogResult.Cancel; Close(); };
        footer.Controls.Add(_nextButton);
        footer.Controls.Add(_backButton);
        footer.Controls.Add(_cancelButton);

        Controls.Add(_content);
        Controls.Add(header);
        Controls.Add(footer);

        _nodeBox = Ui.TextBox("例如 pc-a", Environment.MachineName.ToLowerInvariant());
        _displayBox = Ui.TextBox("例如 alice", WindowsProcess.CurrentUserDisplayName());
        _accountBox = Ui.TextBox("例如 pc-a\\pfs_alice", WindowsProcess.CurrentUserAccount());
        _shareNameBox = Ui.TextBox("例如 团队共享资料", "共享资料");
        _entryPathBox = Ui.TextBox("本地入口路径", Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "PotluckFS_共享入口"));
        _adoptExisting = new CheckBox { Text = "接管已有文件夹（保留其中已有文件，不删除不覆盖；已有子目录登记为初始存储单元）", AutoSize = true, BackColor = Color.White, ForeColor = Theme.TextPrimary };
        _membersBox = new TextBox
        {
            Multiline = true,
            AcceptsReturn = true,
            ScrollBars = ScrollBars.Vertical,
            Font = Theme.Font(9.25f),
            BorderStyle = BorderStyle.FixedSingle,
            PlaceholderText = "可选。每行一个成员：显示名,Windows账号,角色（成员/副管理员）\n例如：bob,pc-b\\pfs_bob,副管理员\ncarol,pc-c\\pfs_carol,成员",
            Height = 190
        };
        _backupEnabled = new CheckBox { Text = "现在配置定时备份", AutoSize = true, Checked = true, BackColor = Color.White, ForeColor = Theme.TextPrimary };
        _backupTarget = Ui.TextBox("备份目标目录", Path.Combine(AppPaths.DataRoot, "backups"));
        _backupHour = new NumericUpDown { Minimum = 0, Maximum = 23, Value = 2, Width = 80 };
        _backupRetention = new NumericUpDown { Minimum = 1, Maximum = 365, Value = 14, Width = 80 };
        _readAudit = new CheckBox { Text = "同时记录读取/浏览事件（事件量大，默认不勾选）", AutoSize = true, BackColor = Color.White };
        _auditDelete = new CheckBox { Text = "删除", AutoSize = true, Checked = true, BackColor = Color.White, Margin = new Padding(0, 0, 18, 0) };
        _auditWrite = new CheckBox { Text = "新建 / 修改", AutoSize = true, Checked = true, BackColor = Color.White, Margin = new Padding(0, 0, 18, 0) };
        _auditPermission = new CheckBox { Text = "改权限 / 拒绝访问", AutoSize = true, Checked = true, BackColor = Color.White };
        _skipLabel = new Label { Text = string.Empty, AutoSize = true, Font = Theme.Font(8.75f, FontStyle.Bold), ForeColor = Theme.Danger, BackColor = Theme.DangerSoft, Padding = new Padding(8, 5, 8, 5), Visible = false };
        _summaryLabel = new Label { AutoSize = true, Font = Theme.Font(9.5f), ForeColor = Theme.TextPrimary, BackColor = Color.White };
        _resultPanel = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, BackColor = Color.White };

        Shown += async (_, _) => await RenderAsync();
    }

    private async Task RenderAsync()
    {
        _content.SuspendLayout();
        _content.Controls.Clear();
        _content.AutoScrollPosition = new Point(0, 0);

        _stepLabel.Text = $"步骤 {_step + 1} / 5";
        _backButton.Enabled = _step > 0 && !_created;
        _backButton.Visible = _step > 0 && !_created;
        _cancelButton.Visible = !_created;
        _nextButton.Text = _step == 4 ? (_created ? "完成" : "创建共享") : "下一步";

        switch (_step)
        {
            case 0:
                _titleLabel.Text = "本机信息";
                _subtitleLabel.Text = "确认这台电脑与主用户的身份；主用户负责初始化、成员管理、存储调度与元数据维护";
                BuildStep1();
                break;
            case 1:
                _titleLabel.Text = "共享名称与本地文件夹";
                _subtitleLabel.Text = "共享名称由主用户自由命名，成员端继承同名入口；所有电脑看到同一套业务目录";
                BuildStep2();
                break;
            case 2:
                _titleLabel.Text = "成员";
                _subtitleLabel.Text = "可先跳过稍后添加；每人使用独立 Windows 账号，不能用 Everyone 或共享账号";
                BuildStep3();
                break;
            case 3:
                _titleLabel.Text = "保护与审计";
                _subtitleLabel.Text = "备份允许跳过但会持续强提醒；审计依赖 Windows 审核策略与文件夹 SACL";
                BuildStep4();
                break;
            case 4:
                _titleLabel.Text = "执行";
                _subtitleLabel.Text = "PotluckFS 只改共享、映射、ACL/SACL 与计划任务，不删除业务文件";
                BuildStep5();
                break;
        }
        await Task.CompletedTask;
    }

    private void BuildStep1()
    {
        var stack = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, BackColor = Color.White };
        var table = new TableLayoutPanel { Width = 680, AutoSize = true, ColumnCount = 2, BackColor = Color.White };
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 110));
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        _nodeBox.Width = 300;
        _displayBox.Width = 300;
        _accountBox.Width = 360;
        table.Controls.Add(LabelFor("电脑名称（节点 ID）"), 0, 0); table.Controls.Add(_nodeBox, 1, 0);
        table.Controls.Add(LabelFor("主用户显示名"), 0, 1); table.Controls.Add(_displayBox, 1, 1);
        table.Controls.Add(LabelFor("Windows 账号"), 0, 2); table.Controls.Add(_accountBox, 1, 2);
        stack.Controls.Add(table);
        var note = Ui.Label("前提条件：所有成员电脑已经接入同一个局域网，可通过 IP 或主机名互相访问。PotluckFS 不负责创建局域网。\n不需要 Windows Server 域环境；无域时使用各机本地独立账号 + Windows 凭据管理器。", 8.75f, FontStyle.Regular, Theme.TextSecondary);
        note.MaximumSize = new Size(690, 0);
        note.Margin = new Padding(0, 20, 0, 0);
        stack.Controls.Add(note);
        _content.Controls.Add(stack);
    }

    private void BuildStep2()
    {
        var stack = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, BackColor = Color.White };
        var table = new TableLayoutPanel { Width = 690, AutoSize = true, ColumnCount = 2, BackColor = Color.White };
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 110));
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        _shareNameBox.Width = 280;
        _entryPathBox.Width = 390;
        var pathRow = new FlowLayoutPanel { AutoSize = true, WrapContents = false, BackColor = Color.White };
        var browse = Ui.SecondaryButton("选择…", 74);
        browse.Click += (_, _) =>
        {
            using var dialog = new FolderBrowserDialog { Description = "选择本地同名入口所在目录（根目录下不放业务文件）" };
            if (dialog.ShowDialog(this) == DialogResult.OK) _entryPathBox.Text = dialog.SelectedPath;
        };
        pathRow.Controls.Add(_entryPathBox);
        pathRow.Controls.Add(browse);
        table.Controls.Add(LabelFor("共享名称"), 0, 0); table.Controls.Add(_shareNameBox, 1, 0);
        table.Controls.Add(LabelFor("本地入口路径"), 0, 1); table.Controls.Add(pathRow, 1, 1);
        table.Controls.Add(LabelFor("已有文件夹"), 0, 2); table.Controls.Add(_adoptExisting, 1, 2);
        stack.Controls.Add(table);
        var note1 = Ui.Label("共享名称不写死，可随时由主用户重命名（重命名向导会同步各在线电脑入口并保留成员配置）。", 8.75f, FontStyle.Regular, Theme.TextSecondary);
        note1.MaximumSize = new Size(680, 0);
        note1.Margin = new Padding(0, 16, 0, 0);
        var note2 = Ui.Label("接管已有文件夹时：软件不会删除或覆盖现有文件；已有子目录登记为初始存储单元，权限变更前会显示影响范围。\n若路径不存在，将自动创建空文件夹。", 8.75f, FontStyle.Regular, Theme.TextSecondary);
        note2.MaximumSize = new Size(680, 0);
        note2.Margin = new Padding(0, 8, 0, 0);
        stack.Controls.Add(note1);
        stack.Controls.Add(note2);
        _content.Controls.Add(stack);
    }

    private void BuildStep3()
    {
        var stack = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, BackColor = Color.White };
        stack.Controls.Add(Ui.Label("添加成员（可选）", 10f, FontStyle.Bold));
        var note = Ui.Label("每行一个成员：显示名,Windows账号(可选),角色(成员/副管理员)。副管理员最多 2 名。\n可留空；创建完成后也能在“成员与权限”里添加并生成一次性邀请码。", 8.75f, FontStyle.Regular, Theme.TextSecondary);
        note.MaximumSize = new Size(690, 0);
        note.Margin = new Padding(0, 4, 0, 10);
        stack.Controls.Add(note);
        _membersBox.Width = 690;
        stack.Controls.Add(_membersBox);
        var example = Ui.Label("示例：\nbob,pc-b\\pfs_bob,副管理员\ncarol,pc-c\\pfs_carol,成员\ndave,pc-d\\pfs_dave,成员", 8.5f, FontStyle.Regular, Theme.TextMuted);
        example.Margin = new Padding(0, 12, 0, 0);
        stack.Controls.Add(example);
        _content.Controls.Add(stack);
    }

    private void BuildStep4()
    {
        var stack = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, BackColor = Color.White };

        var auditCard = new CardPanel { Width = 690, Height = 154, Padding = new Padding(18, 14, 18, 12), Margin = new Padding(0, 0, 0, 14) };
        var auditStack = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, BackColor = Color.White };
        auditStack.Controls.Add(Ui.Label("操作记录（Windows 高级审核策略 + 文件夹 SACL）", 10f, FontStyle.Bold));
        var checkRow = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.LeftToRight, BackColor = Color.White, Margin = new Padding(0, 4, 0, 2) };
        checkRow.Controls.Add(_auditDelete);
        checkRow.Controls.Add(_auditWrite);
        checkRow.Controls.Add(_auditPermission);
        auditStack.Controls.Add(checkRow);
        auditStack.Controls.Add(_readAudit);
        var auditNote = Ui.Label("记录由存放电脑的 Windows 内核写入本地安全日志，不依赖 PotluckFS 进程是否运行；但节点离线、日志轮转或权限不足时可能缺失。", 8.5f, FontStyle.Regular, Theme.TextMuted);
        auditNote.MaximumSize = new Size(650, 0);
        auditStack.Controls.Add(auditNote);
        auditCard.Controls.Add(auditStack);
        stack.Controls.Add(auditCard);

        var backupCard = new CardPanel { Width = 690, Height = 230, Padding = new Padding(18, 14, 18, 12), Margin = new Padding(0, 0, 0, 12) };
        var backupStack = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, BackColor = Color.White };
        var titleRow = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.LeftToRight, BackColor = Color.White };
        titleRow.Controls.Add(_backupEnabled);
        var skipButton = Ui.GhostButton("跳过备份…", 100);
        skipButton.Margin = new Padding(18, 0, 0, 0);
        skipButton.Click += (_, _) =>
        {
            using var confirm = new SkipBackupConfirmDialog();
            if (confirm.ShowDialog(this) == DialogResult.OK)
            {
                _skipBackupConfirmed = true;
                _backupEnabled.Checked = false;
                UpdateBackupState();
            }
        };
        titleRow.Controls.Add(skipButton);
        backupStack.Controls.Add(titleRow);

        var targetRow = new FlowLayoutPanel { AutoSize = true, WrapContents = false, BackColor = Color.White, Margin = new Padding(0, 6, 0, 4) };
        targetRow.Controls.Add(new Label { Text = "备份目标：", AutoSize = true, ForeColor = Theme.TextSecondary, BackColor = Color.White, Margin = new Padding(0, 7, 4, 0) });
        _backupTarget.Width = 360;
        var browse = Ui.SecondaryButton("选择…", 74);
        browse.Click += (_, _) => { using var d = new FolderBrowserDialog(); if (d.ShowDialog(this) == DialogResult.OK) _backupTarget.Text = d.SelectedPath; };
        targetRow.Controls.Add(_backupTarget);
        targetRow.Controls.Add(browse);
        backupStack.Controls.Add(targetRow);

        var optionRow = new FlowLayoutPanel { AutoSize = true, WrapContents = false, BackColor = Color.White, Margin = new Padding(0, 2, 0, 2) };
        optionRow.Controls.Add(new Label { Text = "每日备份时间：", AutoSize = true, ForeColor = Theme.TextSecondary, BackColor = Color.White, Margin = new Padding(0, 6, 2, 0) });
        optionRow.Controls.Add(_backupHour);
        optionRow.Controls.Add(new Label { Text = "时    保留：", AutoSize = true, ForeColor = Theme.TextSecondary, BackColor = Color.White, Margin = new Padding(4, 6, 2, 0) });
        optionRow.Controls.Add(_backupRetention);
        optionRow.Controls.Add(new Label { Text = "天", AutoSize = true, ForeColor = Theme.TextSecondary, BackColor = Color.White, Margin = new Padding(4, 6, 0, 0) });
        backupStack.Controls.Add(optionRow);
        backupStack.Controls.Add(_skipLabel);
        var backupNote = Ui.Label("备份是普通目录副本；首版不依赖 VSS。共享文件夹中的普通删除不会进入桌面回收站，未配置备份时误删或损坏无法恢复。", 8.5f, FontStyle.Regular, Theme.TextMuted);
        backupNote.MaximumSize = new Size(650, 0);
        backupNote.Margin = new Padding(0, 6, 0, 0);
        backupStack.Controls.Add(backupNote);
        backupCard.Controls.Add(backupStack);
        stack.Controls.Add(backupCard);

        _backupEnabled.CheckedChanged += (_, _) =>
        {
            if (!_backupEnabled.Checked && !_skipBackupConfirmed)
            {
                using var confirm = new SkipBackupConfirmDialog();
                if (confirm.ShowDialog(this) != DialogResult.OK)
                {
                    _backupEnabled.Checked = true;
                }
                else _skipBackupConfirmed = true;
            }
            UpdateBackupState();
        };
        UpdateBackupState();
        _content.Controls.Add(stack);
    }

    private void UpdateBackupState()
    {
        bool enabled = _backupEnabled.Checked;
        _backupTarget.Enabled = enabled;
        _backupHour.Enabled = enabled;
        _backupRetention.Enabled = enabled;
        _skipLabel.Visible = !enabled && _skipBackupConfirmed;
        _skipLabel.Text = "已选择跳过备份：创建后将持续显示红色告警，直到在“文件恢复中心”配置并首次备份成功。";
    }

    private void BuildStep5()
    {
        var stack = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, BackColor = Color.White };
        var card = new CardPanel { Width = 690, Height = 232, Padding = new Padding(20, 16, 20, 12), Margin = new Padding(0, 0, 0, 14) };
        var inner = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, BackColor = Color.White };
        inner.Controls.Add(Ui.Label("即将创建", 10.5f, FontStyle.Bold));
        string backupSummary = _backupEnabled.Checked
            ? $"备份：已启用，目标 {_backupTarget.Text.Trim()}，每天 {_backupHour.Value:00}:00，保留 {_backupRetention.Value} 天"
            : "备份：已跳过（将强提醒，误删/损坏无法恢复）";
        _summaryLabel.Text =
            $"共享名称：{_shareNameBox.Text.Trim()}\n" +
            $"本地入口：{_entryPathBox.Text.Trim()}\n" +
            $"节点 / 主用户：{_nodeBox.Text.Trim()} / {_displayBox.Text.Trim()}（{_accountBox.Text.Trim()}）\n" +
            $"成员：{CountMemberLines()} 名（副管理员最多 2 名）\n" +
            $"审计：{( _auditDelete.Checked || _auditWrite.Checked || _auditPermission.Checked ? "新建/修改/删除/改权限" : "未勾选任何事件")}{(_readAudit.Checked ? " + 读取" : string.Empty)}\n" +
            backupSummary + "\n" +
            "托盘：主用户默认不开启（完成后可自行开启）；普通成员不弹托盘。";
        _summaryLabel.MaximumSize = new Size(640, 0);
        _summaryLabel.Margin = new Padding(0, 8, 0, 0);
        inner.Controls.Add(_summaryLabel);
        card.Controls.Add(inner);
        stack.Controls.Add(card);

        stack.Controls.Add(Ui.Label("执行结果", 10.5f, FontStyle.Bold));
        _resultPanel.Margin = new Padding(0, 6, 0, 0);
        _resultPanel.MaximumSize = new Size(680, 0);
        stack.Controls.Add(_resultPanel);
        _content.Controls.Add(stack);
    }

    private int CountMemberLines()
    {
        if (string.IsNullOrWhiteSpace(_membersBox.Text)) return 0;
        return _membersBox.Text.Split('\n', StringSplitOptions.RemoveEmptyEntries).Count(l => !string.IsNullOrWhiteSpace(l));
    }

    private static Label LabelFor(string text) => new()
    {
        Text = text,
        AutoSize = true,
        Font = Theme.Font(9.25f, FontStyle.Bold),
        ForeColor = Theme.TextSecondary,
        BackColor = Color.White,
        Margin = new Padding(0, 8, 8, 14)
    };

    private async Task NextAsync()
    {
        if (_step == 4)
        {
            if (_created)
            {
                DialogResult = DialogResult.OK;
                Close();
                return;
            }
            await CreateAsync();
            return;
        }

        if (_step == 1)
        {
            if (string.IsNullOrWhiteSpace(_shareNameBox.Text))
            {
                MessageBox.Show(this, "请填写共享名称。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            var path = _entryPathBox.Text.Trim();
            if (string.IsNullOrWhiteSpace(path))
            {
                MessageBox.Show(this, "请选择本地入口路径。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            if (Directory.Exists(path) && Directory.EnumerateFileSystemEntries(path).Any() && !_adoptExisting.Checked)
            {
                var answer = MessageBox.Show(this,
                    "所选本地入口目录不是空目录。\n如果继续且未勾选“接管已有文件夹”，软件不会删除其中文件，但可能无法在该位置建立符号链接。\n是否改为接管已有文件夹？",
                    "目录非空", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Warning);
                if (answer == DialogResult.Cancel) return;
                if (answer == DialogResult.Yes) _adoptExisting.Checked = true;
            }
        }

        if (_step == 3 && _backupEnabled.Checked && string.IsNullOrWhiteSpace(_backupTarget.Text))
        {
            MessageBox.Show(this, "请填写备份目标目录，或点击“跳过备份”。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        if (_step == 2)
        {
            var parseError = ValidateMemberLines(out _);
            if (parseError is not null)
            {
                MessageBox.Show(this, parseError, "成员格式有误", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
        }

        _step++;
        await RenderAsync();
    }

    private string? ValidateMemberLines(out List<(string Name, string Account, MemberRole Role)> members)
    {
        members = new List<(string, string, MemberRole)>();
        if (string.IsNullOrWhiteSpace(_membersBox.Text)) return null;
        int deputies = 0;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var raw in _membersBox.Text.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var line = raw.Trim();
            if (line.Length == 0) continue;
            var parts = line.Split(',', StringSplitOptions.TrimEntries);
            if (parts.Length == 0 || string.IsNullOrWhiteSpace(parts[0])) return $"无法解析成员行：{line}";
            var name = parts[0];
            if (name.Equals(_displayBox.Text.Trim(), StringComparison.OrdinalIgnoreCase) || !seen.Add(name)) return $"成员显示名重复或与主用户相同：{name}";
            var account = parts.Length > 1 ? parts[1] : string.Empty;
            var roleText = parts.Length > 2 ? parts[2] : "成员";
            var role = roleText.Contains("副") ? MemberRole.DeputyAdmin : MemberRole.Member;
            if (role == MemberRole.DeputyAdmin) deputies++;
            members.Add((name, account, role));
        }
        if (deputies > ManifestService.MaxDeputyAdmins) return "副管理员最多 2 名，请调整后继续。";
        return null;
    }

    private async Task CreateAsync()
    {
        if (ValidateMemberLines(out var memberSpecs) is { } error)
        {
            MessageBox.Show(this, error, "无法创建", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        _nextButton.Enabled = false;
        _nextButton.Text = "正在创建…";
        _resultPanel.Controls.Clear();
        Cursor = Cursors.WaitCursor;
        try
        {
            await Task.Run(() => BuildCluster(memberSpecs));
            foreach (var note in _creationNotes)
            {
                var ok = note.StartsWith("✓");
                var label = new Label
                {
                    Text = note,
                    AutoSize = true,
                    MaximumSize = new Size(660, 0),
                    Font = Theme.Font(9f),
                    ForeColor = ok ? Theme.Success : Theme.Warning,
                    BackColor = Color.White,
                    Margin = new Padding(0, 2, 0, 2)
                };
                _resultPanel.Controls.Add(label);
            }
            _created = true;
            _nextButton.Text = "完成";
            _nextButton.Enabled = true;
            _cancelButton.Visible = false;
        }
        catch (Exception ex)
        {
            _creationNotes.Add("✕ 创建失败：" + ex.Message);
            _resultPanel.Controls.Add(new Label { Text = "✕ 创建失败：" + ex.Message, AutoSize = true, MaximumSize = new Size(660, 0), ForeColor = Theme.Danger, BackColor = Color.White });
            _nextButton.Text = "创建共享";
            _nextButton.Enabled = true;
        }
        finally
        {
            Cursor = Cursors.Default;
        }
    }

    private void BuildCluster(List<(string Name, string Account, MemberRole Role)> memberSpecs)
    {
        var shareName = _shareNameBox.Text.Trim();
        var entryPath = _entryPathBox.Text.Trim();
        var node = _nodeBox.Text.Trim();
        var manifest = ManifestService.CreateInitialManifest(shareName, entryPath, node, _displayBox.Text.Trim(), _accountBox.Text.Trim());
        var master = ManifestService.GetMaster(manifest)!;

        manifest.Settings.EnableReadAudit = _readAudit.Checked;
        manifest.Settings.AuditArchiveEnabled = true;
        manifest.Settings.TrayAutoStart = false;
        manifest.Settings.AuditArchivePath = Path.Combine(AppPaths.DataRoot, "audit-archive");

        manifest.Backup.Enabled = _backupEnabled.Checked;
        manifest.Backup.TargetPath = _backupTarget.Text.Trim();
        manifest.Backup.BackupTimeHour = (int)_backupHour.Value;
        manifest.Backup.RetentionDays = (int)_backupRetention.Value;
        manifest.Backup.SkippedAtInit = !_backupEnabled.Checked;
        manifest.Backup.LastRunStatus = _backupEnabled.Checked ? "尚未运行" : "未配置（已跳过）";

        foreach (var spec in memberSpecs)
        {
            ManifestService.AddMember(manifest, spec.Name, spec.Account, spec.Role, master);
        }

        Directory.CreateDirectory(entryPath);
        var nodeRoot = Path.Combine(AppPaths.NodesRoot, manifest.MasterNodeId);
        Directory.CreateDirectory(nodeRoot);
        manifest.Nodes[0].StorageRoot = nodeRoot;

        // 接管已有文件夹：把已有的一级子目录登记为初始存储单元
        if (_adoptExisting.Checked && Directory.Exists(entryPath))
        {
            foreach (var dir in Directory.GetDirectories(entryPath))
            {
                var name = Path.GetFileName(dir);
                var stats = FileOps.GetStats(dir);
                var unit = ManifestService.AddStorageUnit(manifest, name, manifest.MasterNodeId, stats.TotalBytes, stats.FileCount, master);
                var target = Path.Combine(nodeRoot, unit.Id);
                if (!Directory.Exists(target))
                {
                    Directory.CreateDirectory(target);
                }
            }
        }

        var checksums = new List<string>();
        checksums.Add("✓ 本地入口目录已就绪");
        checksums.Add(manifest.Units.Count > 0 ? $"✓ 已登记 {manifest.Units.Count} 个已有子目录为存储单元" : "✓ 初始共享目录为空，可在“存储与迁移”登记存储单元");

        // 符号链接、共享、ACL 与计划任务为系统级操作，失败不阻断创建，但如实报告
        try
        {
            var links = SymbolicLinkService.ApplyAll(manifest);
            var failed = links.Count(l => !l.Success);
            checksums.Add(failed == 0 ? "✓ 本地目录映射已建立" : $"! 符号链接 {links.Count - failed}/{links.Count} 成功：{links.First(l => !l.Success).Message}");
        }
        catch (Exception ex)
        {
            checksums.Add("! 目录映射未完成：" + ex.Message);
        }

        if (WindowsProcess.IsAdministrator())
        {
            var share = SecurityService.ConfigureSmbShare(shareName, entryPath, string.IsNullOrWhiteSpace(master.WindowsAccount) ? WindowsProcess.CurrentUserAccount() : master.WindowsAccount);
            checksums.Add(share.Success ? "✓ Windows 共享已配置" : "! Windows 共享配置失败：" + share.Detail);
            var audit = SecurityService.EnableAuditPolicy(_readAudit.Checked);
            checksums.Add(audit.Success ? "✓ 文件系统审核策略已启用" : "! 审核策略配置失败：" + audit.Detail);
            var sacl = SecurityService.ApplyFolderAudit(entryPath);
            checksums.Add(sacl.Success ? "✓ 入口目录 SACL 已写入" : "! SACL 写入失败：" + sacl.Detail);
            var exe = Environment.ProcessPath ?? Application.ExecutablePath;
            var tasks = ScheduledTaskService.RegisterCoreTasks(exe, manifest.Backup.BackupTimeHour, manifest.Settings.AuditArchiveHour);
            var taskOk = tasks.Count(t => t.Success);
            checksums.Add(taskOk == tasks.Count ? "✓ 同步/备份/归档/清理计划任务已注册" : $"! 计划任务 {taskOk}/{tasks.Count} 成功：{tasks.First(t => !t.Success).Detail.Split('\n')[0]}");
        }
        else
        {
            checksums.Add("! 当前未以管理员身份运行：共享、ACL/SACL 与计划任务尚未写入系统；可在设置或检查与修复中补做");
        }
        checksums.Add("! 普通成员账号映射与凭据需在各成员电脑上配置，软件不保存明文密码");

        manifest.LocalEntryPath = entryPath;
        CreatedManifest = manifest;
        CreatedMaster = master;
        _creationNotes.Clear();
        _creationNotes.AddRange(checksums);
    }
}

public sealed class SkipBackupConfirmDialog : BaseDialog
{
    private readonly CheckBox _ack;

    public SkipBackupConfirmDialog() : base("强提醒：尚未配置备份", "误删或文件损坏将无法恢复", 560, 390)
    {
        var stack = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, BackColor = Color.White };
        var icon = new Label { Text = "⚠", AutoSize = true, Font = Theme.Font(20f, FontStyle.Bold), ForeColor = Theme.Danger, BackColor = Color.White, Margin = new Padding(0, 0, 0, 6) };
        var headline = new Label { Text = "未配置备份，误删或文件损坏将无法恢复。", AutoSize = true, Font = Theme.Font(12f, FontStyle.Bold), ForeColor = Theme.Danger, BackColor = Color.White };
        var body = new Label
        {
            Text = "• 共享文件夹里的删除不会进入桌面回收站；\n• 系统快照/定时备份也未启用，无法把误改文件恢复到旧版本；\n• 跳过之后，共享概况顶部和文件恢复中心会持续显示红色告警，直到配置备份并首次成功。\n\n可以稍后在“文件恢复中心 → 备份设置”中配置备份。",
            AutoSize = true,
            MaximumSize = new Size(480, 0),
            Font = Theme.Font(9.25f),
            ForeColor = Theme.TextPrimary,
            BackColor = Color.White,
            Margin = new Padding(0, 6, 0, 12)
        };
        _ack = new CheckBox { Text = "我已知晓风险，先跳过备份", AutoSize = true, BackColor = Color.White, ForeColor = Theme.TextPrimary, Font = Theme.Font(9.25f, FontStyle.Bold) };
        stack.Controls.Add(icon);
        stack.Controls.Add(headline);
        stack.Controls.Add(body);
        stack.Controls.Add(_ack);
        ContentArea.Controls.Add(stack);

        var back = AddPrimary("返回配置备份", 124);
        var skip = Ui.SecondaryButton("仍然跳过", 104, Theme.Danger);
        skip.Height = 36;
        skip.Margin = new Padding(8, 0, 0, 0);
        skip.Enabled = false;
        Footer.Controls.Add(skip);
        _ack.CheckedChanged += (_, _) => skip.Enabled = _ack.Checked;
        back.Click += (_, _) => { DialogResult = DialogResult.Cancel; Close(); };
        skip.Click += (_, _) => { DialogResult = DialogResult.OK; Close(); };
        CancelButton = back;
    }
}