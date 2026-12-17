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
    private TextBox _storageFolderBox = null!;
    private TextBox _entryPathBox = null!;
    private bool _confirmedExistingStorage;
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
    private CheckBox _auditArchiveEnabled = null!;
    private CheckBox _registerTasks = null!;
    // Step 5
    private Label _summaryLabel = null!;
    private FlowLayoutPanel _resultPanel = null!;

    public ClusterManifest? CreatedManifest { get; private set; }
    public Member? CreatedMaster { get; private set; }

    public InitWizardForm()
    {
        Text = "创建新共享 — PotluckFS";
        Ui.EnableDpiScaling(this);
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
        var defaultStorage = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "PotluckFS共享", "共享资料");
        _storageFolderBox = Ui.TextBox("例如 D:\\团队共享（不要选 C:\\ 或 D:\\ 根目录）", defaultStorage);
        _entryPathBox = Ui.TextBox("统一访问入口路径", Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "PotluckFS_共享入口"));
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
        _auditArchiveEnabled = new CheckBox { Text = "启用操作记录每日归档（仅在上方勾选审核事件且勾选注册计划任务时安装归档任务）", AutoSize = true, Checked = true, BackColor = Color.White };
        _registerTasks = new CheckBox { Text = "在本机注册计划任务（需要管理员权限；同步必选，备份/归档按已启用项注册）", AutoSize = true, Checked = false, BackColor = Color.White };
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
                _titleLabel.Text = "共享名称与文件夹";
                _subtitleLabel.Text = "选择本机实际保存共享文件的文件夹；统一访问入口只是访问位置，不会共享整个 C 盘或 D 盘";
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
        _content.ResumeLayout(true);
        await Task.CompletedTask;
    }

    private void BuildStep1()
    {
        var stack = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, BackColor = Color.White };
        _nodeBox.Width = 320;
        _displayBox.Width = 320;
        _accountBox.Width = 380;
        stack.Controls.Add(FieldRow("电脑名称（节点 ID）", _nodeBox));
        stack.Controls.Add(FieldRow("主用户显示名", _displayBox));
        stack.Controls.Add(FieldRow("Windows 账号", _accountBox));
        var note = Ui.Label("前提条件：所有成员电脑已经接入同一个局域网，可通过 IP 或主机名互相访问。PotluckFS 不负责创建局域网。\n不需要 Windows Server 域环境；无域时使用各机本地独立账号 + Windows 凭据管理器。", 8.75f, FontStyle.Regular, Theme.TextSecondary);
        note.MaximumSize = new Size(690, 0);
        note.Margin = new Padding(0, 20, 0, 0);
        stack.Controls.Add(note);
        _content.Controls.Add(stack);
    }

    private void BuildStep2()
    {
        var stack = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, BackColor = Color.White };
        _shareNameBox.Width = 320;
        _storageFolderBox.Width = 410;
        _entryPathBox.Width = 410;

        var storageRow = new FlowLayoutPanel { AutoSize = false, Width = 510, Height = 34, WrapContents = false, BackColor = Color.White, Margin = new Padding(0) };
        var storageBrowse = Ui.SecondaryButton("选择…", 74);
        storageBrowse.Click += (_, _) =>
        {
            using var dialog = new FolderBrowserDialog { Description = "选择本机用来实际保存共享文件的文件夹（不要选择磁盘根目录）" };
            if (dialog.ShowDialog(this) == DialogResult.OK)
            {
                _storageFolderBox.Text = dialog.SelectedPath;
                _confirmedExistingStorage = false;
            }
        };
        storageRow.Controls.Add(_storageFolderBox);
        storageRow.Controls.Add(storageBrowse);

        var entryRow = new FlowLayoutPanel { AutoSize = false, Width = 510, Height = 34, WrapContents = false, BackColor = Color.White, Margin = new Padding(0) };
        var entryBrowse = Ui.SecondaryButton("选择…", 74);
        entryBrowse.Click += (_, _) =>
        {
            using var dialog = new FolderBrowserDialog { Description = "选择统一访问入口所在文件夹（仅作为访问入口，不存放实际文件）" };
            if (dialog.ShowDialog(this) == DialogResult.OK) _entryPathBox.Text = dialog.SelectedPath;
        };
        entryRow.Controls.Add(_entryPathBox);
        entryRow.Controls.Add(entryBrowse);

        stack.Controls.Add(FieldRow("共享名称", _shareNameBox));
        stack.Controls.Add(FieldRow("本机共享文件夹", storageRow));
        stack.Controls.Add(FieldRow("统一访问入口", entryRow));

        var note1 = Ui.Label("本机共享文件夹：实际保存共享文件的位置，可自由选择（例如 D:\\团队共享）。不能选择 C:\\、D:\\ 等磁盘根目录或 Windows、Program Files 等系统目录。", 8.75f, FontStyle.Regular, Theme.TextSecondary);
        note1.MaximumSize = new Size(680, 0);
        note1.Margin = new Padding(0, 16, 0, 0);
        var note2 = Ui.Label("统一访问入口：每台电脑打开共享内容的统一位置，里面是按文件夹指向真实存储位置的映射（类似快捷方式），不是实际存储位置，也不会把整个磁盘共享出去。默认在“文档\\PotluckFS_共享入口”，一般不用改。", 8.75f, FontStyle.Regular, Theme.TextSecondary);
        note2.MaximumSize = new Size(680, 0);
        note2.Margin = new Padding(0, 8, 0, 0);
        var note3 = Ui.Label("如果所选的本机共享文件夹里已有文件或子文件夹，软件不会删除或覆盖，它们会直接出现在共享入口中。", 8.5f, FontStyle.Regular, Theme.TextMuted);
        note3.MaximumSize = new Size(680, 0);
        note3.Margin = new Padding(0, 8, 0, 0);
        stack.Controls.Add(note1);
        stack.Controls.Add(note2);
        stack.Controls.Add(note3);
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

        var auditCard = new CardPanel { Width = 690, Height = 212, Padding = new Padding(18, 14, 18, 12), Margin = new Padding(0, 0, 0, 14) };
        var auditStack = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, BackColor = Color.White };
        auditStack.Controls.Add(Ui.Label("操作记录（Windows 高级审核策略 + 文件夹 SACL）", 10f, FontStyle.Bold));
        var checkRow = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.LeftToRight, BackColor = Color.White, Margin = new Padding(0, 4, 0, 2) };
        checkRow.Controls.Add(_auditDelete);
        checkRow.Controls.Add(_auditWrite);
        checkRow.Controls.Add(_auditPermission);
        auditStack.Controls.Add(checkRow);
        auditStack.Controls.Add(_readAudit);
        auditStack.Controls.Add(_auditArchiveEnabled);
        var auditNote = Ui.Label("记录由存放电脑的 Windows 内核写入本地安全日志，不依赖 PotluckFS 进程是否运行；但节点离线、日志轮转或权限不足时可能缺失。", 8.5f, FontStyle.Regular, Theme.TextMuted);
        auditNote.MaximumSize = new Size(650, 0);
        auditStack.Controls.Add(auditNote);
        auditCard.Controls.Add(auditStack);
        stack.Controls.Add(auditCard);

        var backupCard = new CardPanel { Width = 690, Height = 286, Padding = new Padding(18, 14, 18, 12), Margin = new Padding(0, 0, 0, 12) };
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

        var taskCard = new CardPanel { Width = 690, Height = 78, Padding = new Padding(16, 12, 16, 10), Margin = new Padding(0, 0, 0, 8) };
        var taskStack = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, BackColor = Color.White };
        taskStack.Controls.Add(Ui.Label("计划任务（按需注册，不默认安装）", 9.5f, FontStyle.Bold));
        taskStack.Controls.Add(_registerTasks);
        taskCard.Controls.Add(taskStack);
        stack.Controls.Add(taskCard);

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
        var card = new CardPanel { Width = 690, Height = 286, Padding = new Padding(20, 16, 20, 12), Margin = new Padding(0, 0, 0, 14) };
        var inner = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, BackColor = Color.White };
        inner.Controls.Add(Ui.Label("即将创建", 10.5f, FontStyle.Bold));
        string backupSummary = _backupEnabled.Checked
            ? $"备份：已启用，目标 {_backupTarget.Text.Trim()}，每天 {_backupHour.Value:00}:00，保留 {_backupRetention.Value} 天"
            : "备份：已跳过（将强提醒，误删/损坏无法恢复）";
        var taskText = _registerTasks.Checked
            ? "计划任务：按明确勾选注册（本机同步任务；备份启用时注册备份任务；审核与归档启用时注册归档任务）"
            : "计划任务：不注册（可在创建后到“文件恢复中心/设置”按需开启）";
        _summaryLabel.Text =
            $"共享名称：{_shareNameBox.Text.Trim()}\n" +
            $"本机共享文件夹（实际存储）：{_storageFolderBox.Text.Trim()}\n" +
            $"统一访问入口（类似快捷方式）：{_entryPathBox.Text.Trim()}\n" +
            $"节点 / 主用户：{_nodeBox.Text.Trim()} / {_displayBox.Text.Trim()}（{_accountBox.Text.Trim()}）\n" +
            $"成员：{CountMemberLines()} 名（副管理员最多 2 名）\n" +
            $"审计：{( _auditDelete.Checked || _auditWrite.Checked || _auditPermission.Checked ? "新建/修改/删除/改权限" : "未勾选任何事件")}{(_readAudit.Checked ? " + 读取" : string.Empty)}\n" +
            backupSummary + "\n" +
            taskText + "\n" +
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

    private static FlowLayoutPanel FieldRow(string label, Control input)
    {
        var row = new FlowLayoutPanel
        {
            Width = 700,
            Height = 42,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            BackColor = Color.White,
            Margin = new Padding(0, 0, 0, 4)
        };
        var caption = new Label
        {
            Text = label,
            Width = 190,
            Height = 28,
            TextAlign = ContentAlignment.MiddleLeft,
            Font = Theme.Font(9.25f, FontStyle.Bold),
            ForeColor = Theme.TextSecondary,
            BackColor = Color.White,
            Margin = new Padding(0, 4, 6, 0)
        };
        input.Margin = new Padding(0, 4, 0, 0);
        row.Controls.Add(caption);
        row.Controls.Add(input);
        return row;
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
            var storage = _storageFolderBox.Text.Trim();
            if (string.IsNullOrWhiteSpace(path))
            {
                MessageBox.Show(this, "请选择统一访问入口路径。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            if (string.IsNullOrWhiteSpace(storage))
            {
                MessageBox.Show(this, "请选择本机共享文件夹（实际存储共享文件的文件夹）。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            if (!ValidateStorageFolder(storage, out var storageError))
            {
                MessageBox.Show(this, storageError, "本机共享文件夹不可用", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            if (!ValidateEntryPath(path, storage, out var entryError))
            {
                MessageBox.Show(this, entryError, "统一访问入口不可用", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            try
            {
                storage = Path.GetFullPath(storage);
                path = Path.GetFullPath(path);
                _storageFolderBox.Text = storage;
                _entryPathBox.Text = path;
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "路径格式不正确：" + ex.Message, "提示", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            if (Directory.Exists(storage) && Directory.EnumerateFileSystemEntries(storage).Any() && !_confirmedExistingStorage)
            {
                var answer = MessageBox.Show(this,
                    "所选的本机共享文件夹中已有文件或子文件夹。\n软件不会删除或覆盖其中现有内容，它们会直接出现在共享入口中。\n是否继续使用这个文件夹？",
                    "文件夹已有内容", MessageBoxButtons.YesNo, MessageBoxIcon.Information);
                if (answer != DialogResult.Yes) return;
                _confirmedExistingStorage = true;
            }
        }

        if (_step == 3 && _backupEnabled.Checked && string.IsNullOrWhiteSpace(_backupTarget.Text))
        {
            MessageBox.Show(this, "请填写备份目标目录，或点击“跳过备份”。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        if (_step == 3 && !_registerTasks.Checked)
        {
            var auditSelected = _auditDelete.Checked || _auditWrite.Checked || _auditPermission.Checked || _readAudit.Checked;
            if (_backupEnabled.Checked || (_auditArchiveEnabled.Checked && auditSelected))
            {
                var choice = MessageBox.Show(this,
                    "已启用定时备份或操作记录归档，但尚未勾选“在本机注册计划任务”。\n\n" +
                    "不注册计划任务时，创建后不会自动定时备份或归档（本次创建会先执行一次备份并校验）。\n\n" +
                    "点击“是”：勾选注册计划任务并继续；\n点击“否”：不注册并继续。",
                    "计划任务未勾选", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
                if (choice == DialogResult.Yes) _registerTasks.Checked = true;
            }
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

    private static bool ValidateStorageFolder(string rawPath, out string error)
    {
        error = string.Empty;
        string full;
        try { full = Path.GetFullPath(rawPath); }
        catch { error = "路径格式不正确。"; return false; }
        if (File.Exists(full)) { error = "所选路径是一个文件，请选择文件夹。"; return false; }
        var root = Path.GetPathRoot(full) ?? string.Empty;
        if (string.Equals(full.TrimEnd('\\', '/'), root.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase))
        {
            error = "不能直接选择整个磁盘根目录（例如 C:\\ 或 D:\\）。请选择或新建一个专用子文件夹，例如 D:\\PotluckFS共享。";
            return false;
        }
        var protectedDirs = new List<string>();
        void AddProtected(Environment.SpecialFolder folder)
        {
            var p = Environment.GetFolderPath(folder);
            if (!string.IsNullOrWhiteSpace(p)) protectedDirs.Add(p);
        }
        AddProtected(Environment.SpecialFolder.Windows);
        AddProtected(Environment.SpecialFolder.ProgramFiles);
        AddProtected(Environment.SpecialFolder.ProgramFilesX86);
        AddProtected(Environment.SpecialFolder.CommonApplicationData);
        foreach (var dir in protectedDirs.Where(d => !string.IsNullOrWhiteSpace(d)))
        {
            if (IsSameOrUnder(full, dir))
            {
                error = $"不能选择系统目录：{dir}\n请在“文档”或工作盘中新建一个专用子文件夹，例如 D:\\团队共享。";
                return false;
            }
        }
        var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (!string.IsNullOrWhiteSpace(userProfile) &&
            string.Equals(full.TrimEnd('\\', '/'), userProfile.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase))
        {
            error = "不能直接共享整个用户目录，请选择其下的专用子文件夹，例如“文档\\PotluckFS共享”。";
            return false;
        }
        return true;
    }

    private static bool ValidateEntryPath(string rawPath, string storagePath, out string error)
    {
        error = string.Empty;
        string full;
        try { full = Path.GetFullPath(rawPath); }
        catch { error = "路径格式不正确。"; return false; }
        if (File.Exists(full)) { error = "统一访问入口路径已存在同名文件，请选择文件夹路径。"; return false; }
        var root = Path.GetPathRoot(full) ?? string.Empty;
        if (string.Equals(full.TrimEnd('\\', '/'), root.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase))
        {
            error = "统一访问入口不能设置为磁盘根目录，请选择专用子文件夹。";
            return false;
        }
        string storageFull;
        try { storageFull = Path.GetFullPath(storagePath); }
        catch { return true; }
        if (IsSameOrUnder(full, storageFull) || IsSameOrUnder(storageFull, full))
        {
            error = "统一访问入口和本机共享文件夹不能相同，也不能互相包含。请分别选择两个独立文件夹。";
            return false;
        }
        return true;
    }

    private static bool IsSameOrUnder(string path, string parent)
    {
        var p = Path.GetFullPath(path).TrimEnd('\\', '/');
        var q = Path.GetFullPath(parent).TrimEnd('\\', '/');
        if (p.Equals(q, StringComparison.OrdinalIgnoreCase)) return true;
        return p.StartsWith(q + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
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
        var storageFolder = Path.GetFullPath(_storageFolderBox.Text.Trim());
        var entryPath = Path.GetFullPath(_entryPathBox.Text.Trim());
        var node = _nodeBox.Text.Trim();
        var manifest = ManifestService.CreateInitialManifest(shareName, entryPath, node, _displayBox.Text.Trim(), _accountBox.Text.Trim(), storageFolder);
        var master = ManifestService.GetMaster(manifest)!;

        var auditSelected = _auditDelete.Checked || _auditWrite.Checked || _auditPermission.Checked || _readAudit.Checked;
        manifest.Settings.EnableReadAudit = _readAudit.Checked;
        manifest.Settings.AuditArchiveEnabled = _auditArchiveEnabled.Checked && auditSelected && _registerTasks.Checked;
        manifest.Settings.AuditConfigured = false;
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

        Directory.CreateDirectory(storageFolder);
        Directory.CreateDirectory(entryPath);
        manifest.Nodes[0].StorageRoot = storageFolder;
        // 未实际完成前一律按“未配置”记录，避免假正常。
        manifest.Nodes[0].SyncTaskOk = false;
        manifest.Nodes[0].BackupTaskOk = false;
        manifest.Nodes[0].AuditConfigured = false;

        // 将用户选择的本机共享文件夹直接登记为初始存储单元，入口中建立同名映射；已有文件保持原位不移动。
        var stats = FileOps.GetStats(storageFolder);
        var folderName = new DirectoryInfo(storageFolder).Name;
        if (string.IsNullOrWhiteSpace(folderName)) folderName = shareName;
        var unit = ManifestService.AddStorageUnit(manifest, folderName, manifest.MasterNodeId, stats.TotalBytes, stats.FileCount, master);
        unit.PhysicalPath = storageFolder;
        manifest.Nodes[0].UsedBytes = stats.TotalBytes;

        var checksums = new List<string>();
        checksums.Add($"✓ 本机共享文件夹已就绪：{storageFolder}");
        checksums.Add($"✓ 已登记共享文件夹“{unit.LogicalPath}”（{stats.FileCount} 个文件，{Formatting.Bytes(stats.TotalBytes)}）");
        checksums.Add($"✓ 统一访问入口已就绪：{entryPath}");

        // 符号链接、共享、ACL 与计划任务为系统级操作，失败不阻断创建，但如实报告
        try
        {
            var links = SymbolicLinkService.ApplyAll(manifest);
            var failed = links.Count(l => !l.Success);
            checksums.Add(failed == 0 ? "✓ 本地目录映射已建立" : $"! 目录映射 {links.Count - failed}/{links.Count} 成功：{links.First(l => !l.Success).Message}");
            manifest.Nodes[0].PendingMappings = failed;
        }
        catch (Exception ex)
        {
            manifest.Nodes[0].PendingMappings = manifest.Units.Count;
            checksums.Add("! 目录映射未完成：" + ex.Message);
        }

        if (WindowsProcess.IsAdministrator())
        {
            var masterAccount = string.IsNullOrWhiteSpace(master.WindowsAccount) ? WindowsProcess.CurrentUserAccount() : master.WindowsAccount;
            var acl = SecurityService.ApplyFolderAcl(storageFolder, manifest, unit.Id);
            checksums.Add(acl.Success ? "✓ 共享文件夹 NTFS 权限已按成员配置" : "! NTFS 权限配置失败：" + acl.Detail);

            // 发布“实际存储文件夹”，不再把统一访问入口或整盘共享出去。
            var publishName = $"PotluckFS-{unit.Id}";
            var share = SecurityService.ConfigureSmbShare(publishName, storageFolder, masterAccount);
            if (share.Success)
            {
                unit.ShareName = publishName;
                checksums.Add($"✓ 已发布文件夹共享：\\\\这台电脑\\{publishName}");
            }
            else
            {
                checksums.Add("! 文件夹共享发布失败（其他电脑暂时无法访问该文件夹）：" + share.Detail);
            }

            if (auditSelected)
            {
                var audit = SecurityService.EnableAuditPolicy(_readAudit.Checked);
                var storageSacl = SecurityService.ApplyFolderAudit(storageFolder);
                bool auditOk = audit.Success && storageSacl.Success;
                manifest.Settings.AuditConfigured = auditOk;
                manifest.Nodes[0].AuditConfigured = auditOk;
                checksums.Add(auditOk
                    ? "✓ 文件系统审核策略与文件夹 SACL 已启用"
                    : "! 审核配置未完全生效：" + (!audit.Success ? audit.Detail : storageSacl.Detail));
            }
            else
            {
                checksums.Add("! 未勾选任何审核事件：未启用审核策略与文件夹 SACL");
            }

            if (_registerTasks.Checked)
            {
                var exe = Environment.ProcessPath ?? Application.ExecutablePath;
                var includeArchive = manifest.Settings.AuditArchiveEnabled;
                var tasks = ScheduledTaskService.RegisterCoreTasks(exe, manifest.Backup.BackupTimeHour, manifest.Settings.AuditArchiveHour,
                    includeSync: true,
                    includeBackup: manifest.Backup.Enabled,
                    includeArchive: includeArchive,
                    includeCleanup: false);
                var syncOk = tasks.FirstOrDefault(r => r.TaskName.EndsWith("\\Sync", StringComparison.OrdinalIgnoreCase))?.Success == true;
                var backupOk = !manifest.Backup.Enabled || tasks.FirstOrDefault(r => r.TaskName.EndsWith("\\Backup", StringComparison.OrdinalIgnoreCase))?.Success == true;
                manifest.Nodes[0].SyncTaskOk = syncOk;
                manifest.Nodes[0].BackupTaskOk = backupOk;
                var taskOk = tasks.Count(t => t.Success);
                var names = string.Join("/", tasks.Select(t => t.TaskName.Split('\\').Last()));
                checksums.Add(taskOk == tasks.Count
                    ? $"✓ 已按勾选注册计划任务：{names}"
                    : $"! 计划任务 {taskOk}/{tasks.Count} 成功（{names}）：{tasks.First(t => !t.Success).Detail.Split('\n')[0]}");
            }
            else
            {
                checksums.Add("! 未勾选注册计划任务：本机同步/备份/归档任务未安装，可在设置中按需开启");
            }
        }
        else
        {
            checksums.Add("! 当前未以管理员身份运行：未发布文件夹共享、未配置 ACL/审核策略、未注册计划任务；其他电脑暂时无法访问本机文件夹。请以管理员身份重新运行并完成共享，或在检查与修复中补做");
        }
        checksums.Add("! 普通成员账号映射与凭据需在各成员电脑上配置，软件不保存明文密码；加入时请导出加入配置包");

        manifest.LocalEntryPath = entryPath;
        manifest.LastChecks = HealthCheckService.Evaluate(manifest);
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