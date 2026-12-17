using System.Security.Cryptography;
using PotluckFS.App.UIControls;
using PotluckFS.Core.Models;
using PotluckFS.Core.Services;

namespace PotluckFS.App.Dialogs;

public abstract class BaseDialog : Form
{
    protected Panel ContentArea { get; }
    protected FlowLayoutPanel Footer { get; }

    protected BaseDialog(string title, string subtitle, int width = 560, int height = 420)
    {
        Text = title;
        Ui.EnableDpiScaling(this);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        BackColor = Color.White;
        Font = Theme.Font(9.25f);
        ClientSize = new Size(width, height);

        var header = new Panel { Dock = DockStyle.Top, Height = 78, BackColor = Color.White, Padding = new Padding(24, 18, 24, 8) };
        var titleLabel = new Label { Text = title, AutoSize = true, Font = Theme.Font(14f, FontStyle.Bold), ForeColor = Theme.TextPrimary, BackColor = Color.White, Location = new Point(24, 16) };
        var subLabel = new Label { Text = subtitle, AutoSize = true, Font = Theme.Font(8.75f), ForeColor = Theme.TextSecondary, BackColor = Color.White, Location = new Point(25, 46) };
        header.Controls.Add(titleLabel);
        header.Controls.Add(subLabel);

        Footer = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom,
            Height = 64,
            FlowDirection = FlowDirection.RightToLeft,
            WrapContents = false,
            BackColor = Color.FromArgb(0xF8, 0xFA, 0xFC),
            Padding = new Padding(20, 13, 16, 12)
        };
        ContentArea = new Panel { Dock = DockStyle.Fill, BackColor = Color.White, Padding = new Padding(24, 6, 24, 12), AutoScroll = true };

        Controls.Add(ContentArea);
        Controls.Add(header);
        Controls.Add(Footer);
    }

    protected RoundedButton AddPrimary(string text, int width = 108)
    {
        var button = Ui.PrimaryButton(text, width);
        button.Height = 36;
        button.Margin = new Padding(8, 0, 0, 0);
        Footer.Controls.Add(button);
        return button;
    }

    protected RoundedButton AddCancel(string text = "取消", int width = 92)
    {
        var button = Ui.SecondaryButton(text, width);
        button.Height = 36;
        button.Margin = new Padding(8, 0, 0, 0);
        button.Click += (_, _) => { DialogResult = DialogResult.Cancel; Close(); };
        Footer.Controls.Add(button);
        return button;
    }

    protected static TableLayoutPanel FormTable()
    {
        var table = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 2, BackColor = Color.White, Padding = new Padding(0, 8, 0, 0) };
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 118));
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        return table;
    }

    protected static Label FieldLabel(string text) => new()
    {
        Text = text,
        AutoSize = true,
        Font = Theme.Font(9.25f, FontStyle.Bold),
        ForeColor = Theme.TextSecondary,
        BackColor = Color.White,
        Anchor = AnchorStyles.Left,
        Margin = new Padding(0, 8, 8, 12)
    };
}

public sealed class MemberEditDialog : BaseDialog
{
    private readonly TextBox _nameBox;
    private readonly TextBox _accountBox;
    private readonly ComboBox _roleCombo;

    public string DisplayName => _nameBox.Text.Trim();
    public string WindowsAccount => _accountBox.Text.Trim();
    public MemberRole Role => _roleCombo.SelectedIndex <= 0 ? MemberRole.Member : MemberRole.DeputyAdmin;

    public MemberEditDialog(bool canSetDeputy) : base("添加成员", "为新成员建立显示名与 Windows 账号映射；每人使用独立账号，禁止共用账号", 540, 360)
    {
        var table = FormTable();
        _nameBox = Ui.TextBox("例如 carol");
        _accountBox = Ui.TextBox("例如 pc-c\\pfs_carol");
        _roleCombo = Ui.ComboBox(canSetDeputy ? new[] { "普通成员", "副管理员（最多 2 名）" } : new[] { "普通成员" }, 240);

        table.Controls.Add(FieldLabel("显示名"), 0, 0);
        table.Controls.Add(_nameBox, 1, 0);
        table.Controls.Add(FieldLabel("Windows 账号"), 0, 1);
        table.Controls.Add(_accountBox, 1, 1);
        table.Controls.Add(FieldLabel("角色"), 0, 2);
        table.Controls.Add(_roleCombo, 1, 2);
        var note = Ui.Label("副管理员可管理成员、权限、迁移、备份恢复、操作记录与检查修复；不能改共享名、审计策略或任免副管理员。\n密码不在此处填写，由成员本人在 Windows 凭据管理器中保存。", 8.5f, FontStyle.Regular, Theme.TextMuted);
        note.MaximumSize = new Size(450, 0);
        note.Margin = new Padding(0, 16, 0, 0);
        table.Controls.Add(note, 0, 3);
        table.SetColumnSpan(note, 2);
        ContentArea.Controls.Add(table);

        var cancel = AddCancel();
        var ok = AddPrimary("添加成员");
        ok.Click += (_, _) =>
        {
            if (string.IsNullOrWhiteSpace(DisplayName))
            {
                MessageBox.Show(this, "请填写成员显示名。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            DialogResult = DialogResult.OK;
            Close();
        };
        AcceptButton = ok;
        CancelButton = cancel;
    }
}

public sealed class PermissionPreviewDialog : BaseDialog
{
    public PermissionPreviewDialog(List<PermissionChange> changes, bool applyMode = false)
        : base(applyMode ? "确认应用权限变更" : "权限变更预览", $"共 {changes.Count} 项变更 · 将按成员账号在存放电脑上重建 NTFS 权限，不照抄源机 SID", 640, 430)
    {
        var grid = new SmoothGrid { Dock = DockStyle.Fill };
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "成员", FillWeight = 20 });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "文件夹", FillWeight = 44 });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "存放电脑", FillWeight = 14 });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "权限变更", FillWeight = 22 });
        foreach (var c in changes)
            grid.Rows.Add(c.MemberName, c.LogicalPath, c.NodeId, $"{Formatting.Access(c.OldAccess)} → {Formatting.Access(c.NewAccess)}");
        ContentArea.Padding = new Padding(24, 4, 24, 12);
        ContentArea.Controls.Add(grid);

        AddCancel(applyMode ? "取消" : "关闭");
        if (applyMode)
        {
            var ok = AddPrimary("确认应用");
            ok.Click += (_, _) => { DialogResult = DialogResult.OK; Close(); };
        }
    }
}

public sealed class EventDetailDialog : BaseDialog
{
    public EventDetailDialog(AuditEvent evt)
        : base("操作记录详情", $"{evt.MemberName} · {evt.Operation} · {Formatting.FullTime(evt.Timestamp)} · 可信度：{evt.Confidence}", 760, 560)
    {
        var stack = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, BackColor = Color.White, AutoScroll = true };
        var explain = evt.Note ?? (evt.Confidence == "确定"
            ? "该记录直接来自安全日志事件，未做推测。"
            : "该记录由整理规则推断，原始日志未直接记录该操作，请以原始事件为准。");
        var note = new Label
        {
            Text = explain,
            AutoSize = true,
            MaximumSize = new Size(660, 0),
            Font = Theme.Font(9f),
            ForeColor = evt.Confidence == "确定" ? Theme.TextSecondary : Theme.Warning,
            BackColor = evt.Confidence == "确定" ? Color.White : Theme.WarningSoft,
            Padding = new Padding(10, 8, 10, 8),
            Margin = new Padding(0, 0, 0, 12)
        };
        stack.Controls.Add(note);

        void AddRow(string key, string value)
        {
            var row = new TableLayoutPanel { Width = 680, Height = 30, ColumnCount = 2, BackColor = Color.White, Margin = new Padding(0, 0, 0, 2) };
            row.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 130));
            row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            row.Controls.Add(new Label { Text = key, Font = Theme.Font(9f, FontStyle.Bold), ForeColor = Theme.TextSecondary, BackColor = Color.White, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft }, 0, 0);
            row.Controls.Add(new Label { Text = value, Font = Theme.Font(9f), ForeColor = Theme.TextPrimary, BackColor = Color.White, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true }, 1, 0);
            stack.Controls.Add(row);
        }
        AddRow("成员 / 账号", $"{evt.MemberName} / {evt.Account}");
        AddRow("来源电脑", evt.NodeId);
        AddRow("事件 ID", evt.EventId.ToString());
        AddRow("操作类型", evt.Operation);
        AddRow("文件路径", evt.Path);
        AddRow("进程", evt.ProcessName);
        AddRow("登录 ID / 来源 IP", $"{evt.LogonId} / {evt.SourceIp}");
        AddRow("访问掩码", evt.AccessMask);
        AddRow("是否读取", evt.IsRead ? "是（默认不显示读取记录）" : "否");
        if (!string.IsNullOrWhiteSpace(evt.Note)) AddRow("整理说明", evt.Note!);

        var rawTitle = new Label { Text = "原始事件日志", Font = Theme.Font(9.5f, FontStyle.Bold), ForeColor = Theme.TextPrimary, BackColor = Color.White, AutoSize = true, Margin = new Padding(0, 14, 0, 6) };
        var rawBox = new TextBox
        {
            Multiline = true,
            ReadOnly = true,
            ScrollBars = ScrollBars.Both,
            WordWrap = false,
            Width = 680,
            Height = 150,
            Text = evt.RawXml ?? "（该演示记录未包含原始 XML）",
            Font = new Font("Consolas", 8.5f),
            BackColor = Color.FromArgb(0xF8, 0xFA, 0xFC),
            ForeColor = Theme.TextPrimary,
            BorderStyle = BorderStyle.FixedSingle
        };
        stack.Controls.Add(rawTitle);
        stack.Controls.Add(rawBox);
        ContentArea.Controls.Add(stack);

        var copy = AddCancel("复制原始日志", 118);
        copy.Click += (_, _) =>
        {
            try { Clipboard.SetText(evt.RawXml ?? string.Empty); copy.Text = "已复制"; } catch { }
        };
        AddCancel("关闭");
    }
}

public sealed class BackupSettingsDialog : BaseDialog
{
    private readonly CheckBox _enabled;
    private readonly TextBox _target;
    private readonly NumericUpDown _frequency;
    private readonly NumericUpDown _hour;
    private readonly NumericUpDown _retention;
    private readonly NumericUpDown _cap;
    private readonly ClusterManifest _manifest;

    public BackupSettingsDialog(ClusterManifest manifest)
        : base("备份设置", "备份用于误删或误改恢复；不配置备份时文件无法从本软件恢复", 600, 500)
    {
        _manifest = manifest;
        var table = FormTable();
        _enabled = new CheckBox { Text = "启用定时备份（由 Windows 计划任务调用）", AutoSize = true, Checked = manifest.Backup.Enabled, BackColor = Color.White, ForeColor = Theme.TextPrimary, Margin = new Padding(0, 8, 0, 12) };
        _target = Ui.TextBox("例如 E:\\PotluckFS-Backup 或另外一台电脑的共享目录", manifest.Backup.TargetPath);
        _frequency = new NumericUpDown { Minimum = 1, Maximum = 168, Value = Math.Clamp(manifest.Backup.FrequencyHours, 1, 168), Width = 90, BorderStyle = BorderStyle.FixedSingle };
        _hour = new NumericUpDown { Minimum = 0, Maximum = 23, Value = Math.Clamp(manifest.Backup.BackupTimeHour, 0, 23), Width = 90, BorderStyle = BorderStyle.FixedSingle };
        _retention = new NumericUpDown { Minimum = 1, Maximum = 365, Value = Math.Clamp(manifest.Backup.RetentionDays, 1, 365), Width = 90, BorderStyle = BorderStyle.FixedSingle };
        _cap = new NumericUpDown { Minimum = 1, Maximum = 100000, Value = Math.Clamp(manifest.Backup.SpaceCapGb, 1, 100000), Width = 110, BorderStyle = BorderStyle.FixedSingle };

        int row = 0;
        table.Controls.Add(FieldLabel("启用"), 0, row); table.Controls.Add(_enabled, 1, row++);
        table.Controls.Add(FieldLabel("备份目标"), 0, row);
        var targetRow = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.LeftToRight, BackColor = Color.White };
        _target.Width = 290;
        var browse = Ui.SecondaryButton("选择…", 74);
        browse.Click += (_, _) => { using var d = new FolderBrowserDialog(); if (d.ShowDialog(this) == DialogResult.OK) _target.Text = d.SelectedPath; };
        targetRow.Controls.Add(_target);
        targetRow.Controls.Add(browse);
        table.Controls.Add(targetRow, 1, row++);
        table.Controls.Add(FieldLabel("每隔几小时"), 0, row); table.Controls.Add(_frequency, 1, row++);
        table.Controls.Add(FieldLabel("每日备份时间"), 0, row);
        var hourRow = new FlowLayoutPanel { AutoSize = true, BackColor = Color.White };
        hourRow.Controls.Add(_hour);
        hourRow.Controls.Add(Ui.Label("时（0–23）", 8.75f, FontStyle.Regular, Theme.TextSecondary));
        table.Controls.Add(hourRow, 1, row++);
        table.Controls.Add(FieldLabel("保留天数"), 0, row); table.Controls.Add(_retention, 1, row++);
        table.Controls.Add(FieldLabel("空间上限"), 0, row);
        var capRow = new FlowLayoutPanel { AutoSize = true, BackColor = Color.White };
        capRow.Controls.Add(_cap);
        capRow.Controls.Add(Ui.Label("GB", 8.75f, FontStyle.Regular, Theme.TextSecondary));
        table.Controls.Add(capRow, 1, row++);
        var info = Ui.Label($"最近成功：{Formatting.FullTime(manifest.Backup.LastSuccessAt)} · 状态：{manifest.Backup.LastRunStatus}\n备份是普通目录副本 + 定时计划任务；首版不做 VSS 卷影复制。", 8.5f, FontStyle.Regular, Theme.TextMuted);
        info.MaximumSize = new Size(500, 0);
        info.Margin = new Padding(0, 14, 0, 0);
        table.Controls.Add(info, 0, row);
        table.SetColumnSpan(info, 2);
        ContentArea.Controls.Add(table);

        var cancel = AddCancel();
        var ok = AddPrimary("保存设置");
        ok.Click += (_, _) =>
        {
            if (_enabled.Checked && string.IsNullOrWhiteSpace(_target.Text))
            {
                MessageBox.Show(this, "请填写备份目标目录。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            if (!_enabled.Checked && manifest.Backup.Enabled)
            {
                var answer = MessageBox.Show(this,
                    "关闭备份后，误删或文件损坏将无法通过 PotluckFS 恢复。\n确定要关闭备份吗？",
                    "强提醒：关闭备份", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2);
                if (answer != DialogResult.Yes) return;
            }
            manifest.Backup.Enabled = _enabled.Checked;
            manifest.Backup.TargetPath = _target.Text.Trim();
            manifest.Backup.FrequencyHours = (int)_frequency.Value;
            manifest.Backup.BackupTimeHour = (int)_hour.Value;
            manifest.Backup.RetentionDays = (int)_retention.Value;
            manifest.Backup.SpaceCapGb = (int)_cap.Value;
            manifest.Backup.SkippedAtInit = !_enabled.Checked;
            if (!_enabled.Checked)
            {
                manifest.Backup.LastRunStatus = "已关闭";
            }
            DialogResult = DialogResult.OK;
            Close();
        };
        CancelButton = cancel;
    }
}

public sealed class SettingsDialog : BaseDialog
{
    private readonly ClusterManifest _manifest;
    private readonly Func<bool, Task> _setTray;
    private readonly Func<Task<string>> _registerTasks;
    private readonly Action _exportConfig;
    private readonly Action _importConfig;
    private readonly CheckBox _tray;
    private readonly CheckBox _archive;
    private readonly CheckBox _readAudit;
    private readonly NumericUpDown _retention;
    private readonly TextBox _archivePath;
    private readonly bool _originalTray;
    private readonly CheckBox _discovery;
    private readonly Label _joinCodeLabel;
    private readonly RoundedButton _saveButton;
    private readonly RoundedButton _cancelButton;
    private readonly FlowLayoutPanel _busyPanel;
    private readonly Label _busyLabel;
    private bool _saving;
    private string _joinCode;

    public SettingsDialog(ClusterManifest manifest, Func<bool, Task> setTray, Func<Task<string>> registerTasks, Action exportConfig, Action importConfig)
        : base("设置", $"数据目录：{AppPaths.ActiveRoot}", 640, 680)
    {
        _manifest = manifest;
        _setTray = setTray;
        _registerTasks = registerTasks;
        _exportConfig = exportConfig;
        _importConfig = importConfig;
        _originalTray = manifest.Settings.TrayAutoStart;
        _joinCode = string.IsNullOrWhiteSpace(manifest.Settings.JoinCode) ? GenerateJoinCode() : manifest.Settings.JoinCode;

        var stack = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, BackColor = Color.White, AutoScroll = true };

        var trayCard = new CardPanel { Width = 560, Height = 112, Padding = new Padding(16, 12, 16, 10), Margin = new Padding(0, 0, 0, 12) };
        var trayStack = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, BackColor = Color.White };
        _tray = new CheckBox { Text = "允许主用户托盘随 Windows 登录自动启动（默认不开启）", AutoSize = true, Checked = manifest.Settings.TrayAutoStart, BackColor = Color.White, ForeColor = Theme.TextPrimary, Font = Theme.Font(9.25f, FontStyle.Bold) };
        trayStack.Controls.Add(_tray);
        var trayNote = Ui.Label("只对当前 Windows 用户生效；托盘以普通权限运行，只做提醒、触发同步/备份与菜单，不监听文件系统。\n普通成员默认只安装计划任务、不弹托盘；如需可自行开启。", 8.5f, FontStyle.Regular, Theme.TextMuted);
        trayNote.MaximumSize = new Size(520, 0);
        trayStack.Controls.Add(trayNote);
        trayCard.Controls.Add(trayStack);
        stack.Controls.Add(trayCard);

        var auditCard = new CardPanel { Width = 560, Height = 236, Padding = new Padding(16, 12, 16, 10), Margin = new Padding(0, 0, 0, 12) };
        var auditStack = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, BackColor = Color.White };
        auditStack.Controls.Add(Ui.Label("操作记录与审计", 10f, FontStyle.Bold));
        _archive = new CheckBox { Text = "启用每日操作记录归档（task audit-archive）", AutoSize = true, Checked = manifest.Settings.AuditArchiveEnabled, BackColor = Color.White, Margin = new Padding(0, 3, 0, 3) };
        _readAudit = new CheckBox { Text = "同时记录读取/浏览事件（事件量大，默认不勾选）", AutoSize = true, Checked = manifest.Settings.EnableReadAudit, BackColor = Color.White, Margin = new Padding(0, 0, 0, 5) };
        var retentionRow = new FlowLayoutPanel { AutoSize = true, WrapContents = false, BackColor = Color.White, Margin = new Padding(0, 0, 0, 5) };
        retentionRow.Controls.Add(new Label { Text = "本地日志保留天数：", AutoSize = true, ForeColor = Theme.TextSecondary, BackColor = Color.White, Margin = new Padding(0, 6, 4, 0) });
        _retention = new NumericUpDown { Minimum = 1, Maximum = 365, Value = Math.Clamp(manifest.Settings.AuditRetentionDays, 1, 365), Width = 80 };
        retentionRow.Controls.Add(_retention);
        var pathRow = new FlowLayoutPanel { AutoSize = true, WrapContents = false, BackColor = Color.White, Margin = new Padding(0, 0, 0, 4) };
        pathRow.Controls.Add(new Label { Text = "归档目录：", AutoSize = true, ForeColor = Theme.TextSecondary, BackColor = Color.White, Margin = new Padding(0, 6, 4, 0) });
        _archivePath = Ui.TextBox("默认数据目录下的 audit-archive", manifest.Settings.AuditArchivePath);
        _archivePath.Width = 300;
        pathRow.Controls.Add(_archivePath);
        auditStack.Controls.Add(_archive);
        auditStack.Controls.Add(_readAudit);
        auditStack.Controls.Add(retentionRow);
        auditStack.Controls.Add(pathRow);
        var auditNote = Ui.Label("记录依赖 Windows 审核策略与文件夹 SACL；节点离线、日志轮转或权限不足时可能缺失记录。\n修改审计策略需主用户权限。", 8.5f, FontStyle.Regular, Theme.TextMuted);
        auditNote.MaximumSize = new Size(520, 0);
        auditStack.Controls.Add(auditNote);
        auditCard.Controls.Add(auditStack);
        stack.Controls.Add(auditCard);

        var sysCard = new CardPanel { Width = 560, Height = 150, Padding = new Padding(16, 12, 16, 10), Margin = new Padding(0, 0, 0, 12) };
        var sysStack = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, BackColor = Color.White };
        sysStack.Controls.Add(Ui.Label("Windows 系统集成", 10f, FontStyle.Bold));
        var sysButtons = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.LeftToRight, BackColor = Color.White, Margin = new Padding(0, 4, 0, 4) };
        var regTasks = Ui.SecondaryButton("注册计划任务", 114);
        regTasks.Click += async (_, _) =>
        {
            var msg = await _registerTasks();
            MessageBox.Show(this, msg, "计划任务", MessageBoxButtons.OK, MessageBoxIcon.Information);
        };
        var auditFix = Ui.SecondaryButton("启用文件系统审核策略", 160);
        auditFix.Click += async (_, _) =>
        {
            auditFix.Enabled = false;
            var oldText = auditFix.Text;
            auditFix.Text = "正在启用…";
            try
            {
                var result = await Task.Run(() => PotluckFS.Windows.SecurityService.EnableAuditPolicy(_readAudit.Checked));
                MessageBox.Show(this, result.Detail, result.Title, MessageBoxButtons.OK, result.Success ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "启用审核策略失败：" + ex.Message, "启用失败", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            finally
            {
                auditFix.Text = oldText;
                auditFix.Enabled = true;
            }
        };
        sysButtons.Controls.Add(regTasks);
        sysButtons.Controls.Add(auditFix);
        sysStack.Controls.Add(sysButtons);
        var sysNote = Ui.Label("计划任务只执行 --task sync / backup / audit-archive / cleanup 子命令，执行完即退出；不做 Windows 服务。\n修改其他电脑的共享、ACL、SACL 需该节点管理员账号与权限。", 8.5f, FontStyle.Regular, Theme.TextMuted);
        sysNote.MaximumSize = new Size(520, 0);
        sysStack.Controls.Add(sysNote);
        sysCard.Controls.Add(sysStack);
        stack.Controls.Add(sysCard);

        var discoveryCard = new CardPanel { Width = 560, Height = 132, Padding = new Padding(16, 12, 16, 10), Margin = new Padding(0, 0, 0, 12) };
        var discoveryStack = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, BackColor = Color.White };
        discoveryStack.Controls.Add(Ui.Label("局域网发现与加入码", 10f, FontStyle.Bold));
        _discovery = new CheckBox { Text = "允许局域网内的其他电脑搜索并加入此共享", AutoSize = true, Checked = manifest.Settings.DiscoveryEnabled, BackColor = Color.White, Margin = new Padding(0, 2, 0, 2) };
        var codeRow = new FlowLayoutPanel { AutoSize = true, WrapContents = false, BackColor = Color.White, Margin = new Padding(0, 0, 0, 2) };
        _joinCodeLabel = new Label { Text = $"加入码：{_joinCode}", AutoSize = true, Font = Theme.Font(10f, FontStyle.Bold), ForeColor = Theme.TextPrimary, BackColor = Color.White, Margin = new Padding(0, 4, 8, 0) };
        var rotateCode = Ui.SecondaryButton("刷新加入码", 96);
        rotateCode.Click += (_, _) => { _joinCode = GenerateJoinCode(); _joinCodeLabel.Text = $"加入码：{_joinCode}"; };
        codeRow.Controls.Add(_joinCodeLabel);
        codeRow.Controls.Add(rotateCode);
        discoveryStack.Controls.Add(_discovery);
        discoveryStack.Controls.Add(codeRow);
        var discoveryNote = Ui.Label("开启后本机作为主节点时监听 UDP 45889 并添加入站防火墙规则；加入者需输入上面的 6 位加入码。\n保存设置时会检查并配置该防火墙规则（可能需要管理员授权），请稍候；仅同一局域网/同一网段可发现；主电脑休眠、关闭或防火墙拦截时请改用加入配置包。", 8.5f, FontStyle.Regular, Theme.TextMuted);
        discoveryNote.MaximumSize = new Size(520, 0);
        discoveryStack.Controls.Add(discoveryNote);
        discoveryCard.Controls.Add(discoveryStack);
        discoveryCard.Height = 150;
        stack.Controls.Add(discoveryCard);

        var configCard = new CardPanel { Width = 560, Height = 98, Padding = new Padding(16, 12, 16, 10), Margin = new Padding(0, 0, 0, 0) };
        var configStack = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, BackColor = Color.White };
        configStack.Controls.Add(Ui.Label("配置备份与换机恢复", 10f, FontStyle.Bold));
        var configButtons = new FlowLayoutPanel { AutoSize = true, BackColor = Color.White };
        var exportBtn = Ui.SecondaryButton("导出配置", 100);
        exportBtn.Click += (_, _) => _exportConfig();
        var importBtn = Ui.SecondaryButton("导入配置（不覆盖文件）", 168);
        importBtn.Click += (_, _) => _importConfig();
        configButtons.Controls.Add(exportBtn);
        configButtons.Controls.Add(importBtn);
        configStack.Controls.Add(configButtons);
        configCard.Controls.Add(configStack);
        stack.Controls.Add(configCard);

        var about = Ui.Label("PotluckFS v0.2.5 · 局域网共享文件夹管理工具\n各出一份空间，共享一套目录。界面遵循品牌指南，示例数据仅使用通用名称。", 8.5f, FontStyle.Regular, Theme.TextMuted);
        about.Margin = new Padding(2, 12, 0, 0);
        stack.Controls.Add(about);
        ContentArea.Controls.Add(stack);

        var cancel = AddCancel();
        _cancelButton = cancel;
        var ok = AddPrimary("保存设置");
        _saveButton = ok;
        ok.Click += async (_, _) => await SaveAsync();

        // 保存期间在底部按钮左侧显示进度条和当前步骤，避免界面看起来无响应。
        Footer.Height = 70;
        _busyPanel = new FlowLayoutPanel { Width = 370, Height = 36, FlowDirection = FlowDirection.LeftToRight, WrapContents = false, BackColor = Color.Transparent, Visible = false, Margin = new Padding(0, 2, 12, 0) };
        _busyLabel = new Label { Text = "正在保存设置…", AutoSize = false, Width = 250, Height = 30, TextAlign = ContentAlignment.MiddleLeft, Font = Theme.Font(8.75f, FontStyle.Bold), ForeColor = Theme.Primary, BackColor = Color.Transparent };
        var busyBar = new ProgressBar { Style = ProgressBarStyle.Marquee, Width = 100, Height = 14, MarqueeAnimationSpeed = 30, Margin = new Padding(0, 6, 0, 0) };
        _busyPanel.Controls.Add(_busyLabel);
        _busyPanel.Controls.Add(busyBar);
        Footer.Controls.Add(_busyPanel);
        FormClosing += (_, e) => { if (_saving) e.Cancel = true; };
        CancelButton = cancel;
    }

    private void BeginBusy(string detail)
    {
        _saving = true;
        _saveButton.Enabled = false;
        _cancelButton.Enabled = false;
        if (AcceptButton is Button accept) accept.Enabled = false;
        ContentArea.Enabled = false;
        _busyLabel.Text = detail;
        _busyPanel.Visible = true;
        _busyLabel.Refresh();
        Application.DoEvents();
    }

    private void UpdateBusy(string detail)
    {
        _busyLabel.Text = detail;
        _busyLabel.Refresh();
        Application.DoEvents();
    }

    private void EndBusy()
    {
        _saving = false;
        _busyPanel.Visible = false;
        ContentArea.Enabled = true;
        _saveButton.Enabled = true;
        _cancelButton.Enabled = true;
        if (AcceptButton is Button accept) accept.Enabled = true;
    }

    private async Task SaveAsync()
    {
        if (_saving) return;
        var manifest = _manifest;
        if (_tray.Checked != _originalTray && !manifest.Settings.TrayAutoStart)
        {
            var answer = MessageBox.Show(this,
                "开启后将在 Windows 登录时延迟约 20 秒启动托盘程序（普通权限）。\n是否创建当前用户的登录任务？",
                "启用托盘自启", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
            if (answer != DialogResult.Yes)
                _tray.Checked = false;
        }

        BeginBusy("正在保存设置，请稍候…");
        try
        {
            manifest.Settings.AuditArchiveEnabled = _archive.Checked;
            manifest.Settings.EnableReadAudit = _readAudit.Checked;
            manifest.Settings.AuditRetentionDays = (int)_retention.Value;
            manifest.Settings.AuditArchivePath = _archivePath.Text.Trim();
            manifest.Settings.TrayAutoStart = _tray.Checked;

            if (_discovery.Checked)
            {
                UpdateBusy("正在检查局域网发现防火墙规则…");
                using var firewallCts = new CancellationTokenSource();
                PotluckFS.Windows.SecurityOperationResult st;
                try
                {
                    st = await Task.Run(() => PotluckFS.Windows.DiscoveryService.EnsureFirewallRule(), firewallCts.Token);
                }
                catch (Exception ex)
                {
                    EndBusy();
                    MessageBox.Show(this, "检查局域网发现防火墙规则失败：" + ex.Message, "开启发现失败", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
                if (!st.Success && !PotluckFS.Windows.WindowsProcess.IsAdministrator())
                {
                    UpdateBusy("需要管理员授权，请在系统窗口点“是”…");
                    var req = new ElevatedRequest { Op = "discovery-firewall" };
                    var elevResult = await Task.Run(() =>
                    {
                        var okElev = ElevatedHelper.RunElevated(req, out var resp, out var err);
                        return (Success: okElev, Message: string.IsNullOrWhiteSpace(err) ? (resp?.Message ?? string.Empty) : err);
                    });
                    if (!elevResult.Success)
                    {
                        EndBusy();
                        MessageBox.Show(this, "无法添加局域网发现所需的防火墙规则：" + elevResult.Message, "开启发现失败", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                        return;
                    }
                }
                else if (!st.Success)
                {
                    EndBusy();
                    MessageBox.Show(this, "无法添加局域网发现所需的防火墙规则：" + st.Detail, "开启发现失败", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
                if (_joinCode.Length != 6) _joinCode = GenerateJoinCode();
                manifest.Settings.DiscoveryEnabled = true;
                manifest.Settings.JoinCode = _joinCode;
            }
            else
            {
                manifest.Settings.DiscoveryEnabled = false;
            }

            UpdateBusy("正在应用设置（托盘与计划任务）…");
            await _setTray(_tray.Checked);
            DialogResult = DialogResult.OK;
            _saving = false;
            _busyPanel.Visible = false;
            Close();
        }
        catch (Exception ex)
        {
            EndBusy();
            MessageBox.Show(this, "保存设置失败：" + ex.Message, "保存失败", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        finally
        {
            if (_saving) EndBusy();
        }
    }

    private static string GenerateJoinCode() => RandomNumberGenerator.GetInt32(100000, 1000000).ToString();
}