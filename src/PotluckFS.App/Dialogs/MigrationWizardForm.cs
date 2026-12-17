using PotluckFS.App.UIControls;
using PotluckFS.Core.Models;
using PotluckFS.Core.Services;
using PotluckFS.Windows;

namespace PotluckFS.App.Dialogs;

public sealed class MigrationWizardForm : Form
{
    private readonly AppSession _session;
    private readonly Panel _content;
    private readonly Label _stepLabel;
    private readonly Label _titleLabel;
    private readonly Label _subtitleLabel;
    private readonly RoundedButton _back;
    private readonly RoundedButton _next;
    private readonly RoundedButton _cancel;

    private readonly ComboBox _unitCombo;
    private readonly ComboBox _targetCombo;
    private readonly RadioButton _fullVerify;
    private readonly RadioButton _quickVerify;
    private readonly CheckBox _retain24;
    private readonly Label _preflightLabel;

    private readonly ProgressBar _progressBar = new() { Minimum = 0, Maximum = 100, Width = 640, Height = 16, Style = ProgressBarStyle.Continuous };
    private readonly Label _progressLabel = new() { AutoSize = true, Font = Theme.Font(9.25f, FontStyle.Bold), ForeColor = Theme.Primary };
    private readonly TextBox _progressLog = new() { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, Width = 650, Height = 170, BackColor = Color.FromArgb(0xF8, 0xFA, 0xFC), BorderStyle = BorderStyle.FixedSingle, Font = new Font("Consolas", 8.5f) };
    private readonly FlowLayoutPanel _resultPanel = new() { AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, BackColor = Color.White };

    private int _step;
    private bool _running;
    private bool _finished;
        private CancellationTokenSource? _cts;
    private MigrationResult? _result;
    private StorageUnit? _unit;
    private NodeInfo? _target;

    public MigrationWizardForm(AppSession session, string unitId)
    {
        _session = session;
        Text = "复制校验到其他电脑（不切换）— PotluckFS";
        Ui.EnableDpiScaling(this);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        BackColor = Color.White;
        Font = Theme.Font(9.25f);
        ClientSize = new Size(780, 670);

        var m = session.Manifest!;
        _unit = m.Units.FirstOrDefault(u => u.Id == unitId) ?? m.Units.FirstOrDefault();
        _unitCombo = Ui.ComboBox(m.Units.Select(u => $"{u.LogicalPath}（存放：{u.OwnerNodeId}）"), 560);
        if (_unit is not null) _unitCombo.SelectedIndex = Math.Max(0, m.Units.FindIndex(u => u.Id == _unit.Id));
        _targetCombo = Ui.ComboBox(Array.Empty<string>(), 560);
        _fullVerify = new RadioButton { Text = "完整校验（SHA-256，逐文件比对，推荐）", AutoSize = true, Checked = true, BackColor = Color.White };
        _quickVerify = new RadioButton { Text = "快速校验（文件数量、相对路径、大小）", AutoSize = true, BackColor = Color.White };
        _retain24 = new CheckBox
        {
            Text = "保留原数据 24 小时（已停用：当前版本不会自动删除源文件）",
            AutoSize = true,
            Checked = m.Settings.KeepSource24HoursDefault,
            BackColor = Color.White
        };
        _preflightLabel = new Label { AutoSize = true, MaximumSize = new Size(680, 0), BackColor = Color.FromArgb(0xF8, 0xFA, 0xFC), ForeColor = Theme.TextPrimary, Padding = new Padding(14, 12, 14, 12), Font = Theme.Font(9.25f) };

        var header = new Panel { Dock = DockStyle.Top, Height = 102, BackColor = Color.White };
        _stepLabel = new Label { AutoSize = true, Font = Theme.Font(8.5f, FontStyle.Bold), ForeColor = Theme.Primary, BackColor = Color.White, Location = new Point(28, 14) };
        _titleLabel = new Label { AutoSize = true, Font = Theme.Font(16f, FontStyle.Bold), ForeColor = Theme.TextPrimary, BackColor = Color.White, Location = new Point(28, 36) };
        _subtitleLabel = new Label { AutoSize = true, Font = Theme.Font(8.75f), ForeColor = Theme.TextSecondary, BackColor = Color.White, Location = new Point(29, 70) };
        header.Controls.Add(_stepLabel);
        header.Controls.Add(_titleLabel);
        header.Controls.Add(_subtitleLabel);

        _content = new Panel { Dock = DockStyle.Fill, BackColor = Color.White, Padding = new Padding(28, 6, 28, 12), AutoScroll = true };

        var footer = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom,
            Height = 64,
            FlowDirection = FlowDirection.RightToLeft,
            WrapContents = false,
            BackColor = Color.FromArgb(0xF8, 0xFA, 0xFC),
            Padding = new Padding(24, 13, 20, 12)
        };
        _next = Ui.PrimaryButton("下一步", 118);
        _next.Height = 36;
        _next.Click += (_, _) => _ = NextAsync();
        _back = Ui.SecondaryButton("上一步", 96);
        _back.Height = 36;
        _back.Click += async (_, _) => { if (_step > 0 && !_running) { _step--; await RenderAsync(); } };
        _cancel = Ui.SecondaryButton("取消", 92);
        _cancel.Height = 36;
        _cancel.Click += (_, _) =>
        {
            if (_running)
            {
                _cts?.Cancel();
                _cancel.Text = "正在中止…";
                _cancel.Enabled = false;
            }
            else
            {
                DialogResult = DialogResult.Cancel;
                Close();
            }
        };
        footer.Controls.Add(_next);
        footer.Controls.Add(_back);
        footer.Controls.Add(_cancel);

        Controls.Add(_content);
        Controls.Add(header);
        Controls.Add(footer);

        Shown += async (_, _) => await RenderAsync();
    }

    private async Task RenderAsync()
    {
        _content.SuspendLayout();
        _content.Controls.Clear();
        _content.AutoScrollPosition = new Point(0, 0);
        bool startMigration = false;
        _stepLabel.Text = $"步骤 {_step + 1} / 5";
        _back.Visible = _step > 0 && !_running && !_finished;
        _back.Enabled = !_running;
        _cancel.Text = _running ? "中止迁移" : "取消";
        _cancel.Enabled = !_finished;
        _next.Enabled = !_running;

        switch (_step)
        {
            case 0:
                _titleLabel.Text = "选择文件夹";
                _subtitleLabel.Text = "选择一个存储单元（文件夹）整体搬迁；不能只移动单个文件";
                _next.Text = "下一步";
                BuildStep0();
                break;
            case 1:
                _titleLabel.Text = "选择目标电脑";
                _subtitleLabel.Text = "只列出在线电脑；空间不足将禁止选择并说明差额";
                _next.Text = "下一步";
                BuildStep1();
                break;
            case 2:
                _titleLabel.Text = "预检与选项";
                _subtitleLabel.Text = "失败保留原文件与原映射；保持原文件夹名称与逻辑路径不变";
                _next.Text = "开始迁移";
                BuildStep2();
                break;
            case 3:
                _titleLabel.Text = "执行迁移";
                _subtitleLabel.Text = "预检 → 复制到目标位置 → 校验 → 结束（仅复制校验：不切换映射、不删除源文件）";
                _next.Text = "查看结果";
                BuildStep3();
                startMigration = !_finished && !_running;
                break;
            case 4:
                _titleLabel.Text = _result?.Success == true ? "复制校验完成（尚未切换）" : "复制校验未完成";
                _subtitleLabel.Text = _result?.Success == true ? "结果与映射状态如下" : "源数据与原映射保持不变";
                _next.Text = "完成";
                _next.Enabled = true;
                _back.Visible = false;
                BuildStep4();
                break;
        }
        _content.ResumeLayout(true);
        if (startMigration) await RunMigrationAsync();
    }

    private void BuildStep0()
    {
        var stack = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, BackColor = Color.White };
        stack.Controls.Add(Ui.Label("要移动的文件夹", 10f, FontStyle.Bold));
        var comboRow = new FlowLayoutPanel { AutoSize = true, BackColor = Color.White, Margin = new Padding(0, 6, 0, 14) };
        comboRow.Controls.Add(_unitCombo);
        stack.Controls.Add(comboRow);
        var m = _session.Manifest!;
        _unit = m.Units.FirstOrDefault(u => u.Id == _unit?.Id) ?? m.Units.FirstOrDefault();
        if (_unit is not null)
        {
            var node = m.Nodes.FirstOrDefault(n => n.Id == _unit.OwnerNodeId);
            var info = new CardPanel { Width = 680, Height = 170, Padding = new Padding(18, 14, 18, 12) };
            var inner = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, BackColor = Color.White };
            inner.Controls.Add(Ui.Label(_unit.LogicalPath, 11.5f, FontStyle.Bold));
            inner.Controls.Add(Ui.Label($"当前存放电脑：{_unit.OwnerNodeId}（{(node?.IsOnline == true ? "在线" : "离线")}）", 9.25f, FontStyle.Regular, Theme.TextSecondary));
            inner.Controls.Add(Ui.Label($"大小：{Formatting.Bytes(_unit.SizeBytes)} · 文件数：{_unit.FileCount:N0} · 存储单元编号：{_unit.Id} · 版本：v{_unit.Generation}", 9.25f, FontStyle.Regular, Theme.TextSecondary));
            inner.Controls.Add(Ui.Label("当前版本只做复制校验：原统一访问入口与路径保持不变，源文件不会被删除；确认副本无误后再人工安排后续切换。", 9f, FontStyle.Regular, Theme.TextSecondary));
            var perm = m.Permissions.FirstOrDefault(p => p.UnitId == _unit.Id);
            if (perm is not null)
            {
                var parts = perm.Entries.Select(e => $"{m.Members.FirstOrDefault(x => x.Id == e.MemberId)?.DisplayName ?? e.MemberId}:{Formatting.Access(e.Access)}");
                inner.Controls.Add(Ui.Label("当前权限：" + string.Join(" · ", parts), 8.75f, FontStyle.Regular, Theme.TextMuted));
            }
            cardPadding(inner);
            info.Controls.Add(inner);
            stack.Controls.Add(info);
        }
        _content.Controls.Add(stack);
    }

    private static void cardPadding(Control c) { }

    private void BuildStep1()
    {
        var m = _session.Manifest!;
        _unit = m.Units.FirstOrDefault(u => u.Id == _unit?.Id) ?? m.Units.FirstOrDefault();
        var stack = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, BackColor = Color.White };
        stack.Controls.Add(Ui.Label($"源文件夹：{_unit?.LogicalPath}", 10f, FontStyle.Bold));
        stack.Controls.Add(Ui.Label("选择目标电脑", 9f, FontStyle.Regular, Theme.TextSecondary));
        _targetCombo.Items.Clear();
        _target = null;
        foreach (var node in m.Nodes)
        {
            bool isOwner = node.Id == _unit?.OwnerNodeId;
            bool enough = node.FreeBytes >= (_unit?.SizeBytes ?? 0);
            string status = isOwner ? "当前存放电脑" : !node.IsOnline ? "离线，不可选" : enough ? "在线，空间充足" : $"空间不足（差 {Formatting.Bytes((_unit?.SizeBytes ?? 0) - node.FreeBytes)}）";
            _targetCombo.Items.Add($"{node.Id} · {status} · 剩余 {Formatting.Bytes(node.FreeBytes)}");
            if (_target is null && !isOwner && node.IsOnline && enough) _target = node;
        }
        if (_targetCombo.Items.Count > 0 && _target is not null)
        {
            for (int i = 0; i < m.Nodes.Count; i++)
                if (m.Nodes[i].Id == _target.Id) { _targetCombo.SelectedIndex = i; break; }
        }
        else if (_targetCombo.Items.Count > 0)
        {
            _targetCombo.SelectedIndex = 0;
        }
        _targetCombo.SelectedIndexChanged -= TargetChanged;
        _targetCombo.SelectedIndexChanged += TargetChanged;
        _targetCombo.Width = 640;
        var row = new FlowLayoutPanel { AutoSize = true, BackColor = Color.White, Margin = new Padding(0, 8, 0, 14) };
        row.Controls.Add(_targetCombo);
        stack.Controls.Add(row);

        var note = Ui.Label("目标位置会先做预检：在线状态、空间、目标目录是否已有同名数据。\n本版本只复制到目标位置并校验，不会切换映射或删除源文件；目标文件夹内容不会被删除。", 8.75f, FontStyle.Regular, Theme.TextSecondary);
        note.MaximumSize = new Size(680, 0);
        stack.Controls.Add(note);
        _content.Controls.Add(stack);
    }

    private void TargetChanged(object? sender, EventArgs e)
    {
        var m = _session.Manifest!;
        if (_targetCombo.SelectedIndex >= 0 && _targetCombo.SelectedIndex < m.Nodes.Count)
            _target = m.Nodes[_targetCombo.SelectedIndex];
    }

    private void BuildStep2()
    {
        var m = _session.Manifest!;
        _unit = m.Units.FirstOrDefault(u => u.Id == _unit?.Id) ?? m.Units.FirstOrDefault();
        if (_target is null) TargetChanged(null, EventArgs.Empty);
        var stack = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, BackColor = Color.White };

        var lines = new List<string>();
        if (_unit is null) lines.Add("✕ 未选择存储单元");
        else
        {
            var source = m.Nodes.FirstOrDefault(n => n.Id == _unit.OwnerNodeId);
            var sourceDir = source is null ? null : AppPaths.ResolveUnitPath(source, _unit);
            string? targetDir = null;
            string? targetResolveError = null;
            if (_target is not null)
            {
                try { targetDir = Path.Combine(AppPaths.ResolveNodeRoot(m, _target), _unit.Id); }
                catch (Exception ex) { targetResolveError = ex.Message; }
            }
            lines.Add(_target is not null && targetResolveError is null ? "✓ 目标电脑在线" : "✕ 目标电脑不可作为复制目标：" + (targetResolveError ?? "未选择有效的目标电脑"));
            lines.Add(sourceDir is not null && Directory.Exists(sourceDir) ? "✓ 源文件夹可读取" : "! 源文件夹当前不可读取（请检查存放电脑或目录是否可用）");
            lines.Add(targetDir is null ? "✕ 无法解析目标位置" :
                Directory.Exists(targetDir) && Directory.EnumerateFileSystemEntries(targetDir).Any() ? "✕ 目标位置已存在同名且非空目录" : "✓ 目标位置无同名数据目录");
            lines.Add(_target is not null && _target.FreeBytes >= (_unit.SizeBytes) ? "✓ 目标电脑空间充足（按逻辑大小预估）" : "✕ 目标电脑空间不足");
        }
        lines.Add("• 校验方式：逐文件校验（完整 SHA-256 或快速）；校验不一致立即中止并保留源数据");
        lines.Add("• 安全模式：只复制到目标位置并校验，不切换统一访问入口映射、不删除源文件");
        lines.Add("• 失败或取消：源数据保持原样，已复制的部分保留在目标位置供人工核对");
        lines.Add("• 跨机复制：目标电脑需已发布存储共享（管理员），否则会如实提示失败");
        _preflightLabel.Text = string.Join("\n", lines);
        _preflightLabel.Width = 680;

        var preflightTitle = Ui.Label("预检结果", 10f, FontStyle.Bold);
        var card = new CardPanel { Width = 690, Height = 196, Padding = new Padding(16, 12, 16, 12), Margin = new Padding(0, 4, 0, 12) };
        card.Controls.Add(_preflightLabel);
        stack.Controls.Add(preflightTitle);
        stack.Controls.Add(card);

        var verifyCard = new CardPanel { Width = 690, Height = 92, Padding = new Padding(16, 12, 16, 10), Margin = new Padding(0, 0, 0, 10) };
        var verifyStack = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, BackColor = Color.White };
        verifyStack.Controls.Add(Ui.Label("校验方式", 9.5f, FontStyle.Bold));
        verifyStack.Controls.Add(_fullVerify);
        verifyStack.Controls.Add(_quickVerify);
        verifyCard.Controls.Add(verifyStack);
        stack.Controls.Add(verifyCard);

        var releaseCard = new CardPanel { Width = 690, Height = 86, Padding = new Padding(16, 12, 16, 10), Margin = new Padding(0, 0, 0, 8) };
        var releaseStack = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, BackColor = Color.White };
        releaseStack.Controls.Add(Ui.Label("安全模式：仅复制并校验到目标位置", 9.5f, FontStyle.Bold));
        releaseStack.Controls.Add(Ui.Label("不会切换统一访问入口，不会删除源文件，也不会删除目标目录。", 8.75f, FontStyle.Regular, Theme.TextSecondary));
        releaseCard.Controls.Add(releaseStack);
        stack.Controls.Add(releaseCard);

        var warning = Ui.Label("提示：复制过程中若有人继续修改源文件，校验可能失败；此时源文件与已复制内容都会保留，可重新核对后再执行。", 8.75f, FontStyle.Regular, Theme.Warning);
        warning.MaximumSize = new Size(680, 0);
        stack.Controls.Add(warning);
        _content.Controls.Add(stack);
    }

    private void BuildStep3()
    {
        _progressBar.Value = 0;
        _progressLabel.Text = "准备开始…";
        _progressLog.Text = string.Empty;
        var stack = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, BackColor = Color.White };
        stack.Controls.Add(_progressLabel);
        var barRow = new FlowLayoutPanel { AutoSize = true, BackColor = Color.White, Margin = new Padding(0, 4, 0, 6) };
        barRow.Controls.Add(_progressBar);
        stack.Controls.Add(barRow);
        stack.Controls.Add(new Label { Text = "执行日志（Robocopy 输出与步骤记录）", AutoSize = true, Font = Theme.Font(9f, FontStyle.Bold), ForeColor = Theme.TextSecondary, BackColor = Color.White, Margin = new Padding(0, 6, 0, 4) });
        stack.Controls.Add(_progressLog);
        var note = Ui.Label("复制过程中不要修改源文件夹内文件；若失败或取消，源数据与原映射保持不变，已复制的部分也会保留。", 8.75f, FontStyle.Regular, Theme.TextMuted);
        note.MaximumSize = new Size(680, 0);
        note.Margin = new Padding(0, 8, 0, 0);
        stack.Controls.Add(note);
        _content.Controls.Add(stack);
    }

    private async Task RunMigrationAsync()
    {
        var m = _session.Manifest!;
        _unit = m.Units.FirstOrDefault(u => u.Id == _unit?.Id) ?? m.Units.FirstOrDefault();
        if (_target is null) TargetChanged(null, EventArgs.Empty);
        if (_unit is null || _target is null)
        {
            _result = new MigrationResult(false, "未能选择有效的目标电脑。", null);
            _finished = true;
            _step = 4;
            await RenderAsync();
            return;
        }

        _running = true;
        _cts = new CancellationTokenSource();
        _next.Enabled = false;
        _back.Enabled = false;
        _cancel.Enabled = true;
        _cancel.Text = "中止复制";

        var progress = new Progress<MigrationProgress>(p =>
        {
            _progressBar.Value = Math.Clamp(p.Percent, 0, 100);
            _progressLabel.Text = $"{p.Step} · {p.Percent}%";
            _progressLog.AppendText($"[{DateTime.Now:HH:mm:ss}] {p.Step}：{p.Message}{Environment.NewLine}");
        });

        try
        {
            var result = await MigrationExecutor.ExecuteAsync(
                m, _session.Store, _unit, _target, _session.ActiveMember!, _fullVerify.Checked, 0, progress, _cts.Token);
            _result = result;
        }
        catch (Exception ex)
        {
            _result = new MigrationResult(false, ex.Message, null);
        }
        finally
        {
            _running = false;
            _finished = true;
            _cts.Dispose();
            _cts = null;
            _session.Save();
        }

        if (_result?.Record?.LogPath is { } logPath && File.Exists(logPath))
        {
            try { _progressLog.AppendText(Environment.NewLine + "—— Robocopy 日志 ——" + Environment.NewLine + File.ReadAllText(logPath)); } catch { }
        }

        _step = 4;
        await RenderAsync();
    }

    private void BuildStep4()
    {
        _resultPanel.Controls.Clear();
        var stack = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, BackColor = Color.White };
        bool success = _result?.Success == true;
        var record = _result?.Record;

        var card = new CardPanel
        {
            Width = 690,
            Height = 150,
            Padding = new Padding(20, 16, 20, 12),
            FillColor = success ? Theme.SuccessSoft : Theme.DangerSoft,
            BackColor = success ? Theme.SuccessSoft : Theme.DangerSoft,
            BorderColor = success ? Color.FromArgb(0xBF, 0xE8, 0xCD) : Color.FromArgb(0xFB, 0xC8, 0xC8)
        };
        var inner = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, BackColor = success ? Theme.SuccessSoft : Theme.DangerSoft };
        var head = new Label
        {
            Text = success ? "✓ 复制校验完成（未切换）" : "✕ 复制校验未完成",
            AutoSize = true,
            Font = Theme.Font(12f, FontStyle.Bold),
            ForeColor = success ? Theme.Success : Theme.Danger,
            BackColor = card.FillColor
        };
        var msg = new Label
        {
            Text = _result?.Message ?? "没有结果",
            AutoSize = true,
            MaximumSize = new Size(630, 0),
            Font = Theme.Font(9.25f),
            ForeColor = Theme.TextPrimary,
            BackColor = card.FillColor,
            Margin = new Padding(0, 8, 0, 0)
        };
        inner.Controls.Add(head);
        inner.Controls.Add(msg);
        card.Controls.Add(inner);
        stack.Controls.Add(card);
        stack.Controls.Add(new Panel { Height = 12, BackColor = Color.White });

        if (record is not null)
        {
            var rows = new[]
            {
                ("文件夹", record.LogicalPath),
                ("路径变化", $"{record.FromNodeId} → {record.ToNodeId}（逻辑路径不变）"),
                ("状态", Formatting.MigrationState(record.State)),
                ("校验方式", record.FullVerify ? "SHA-256 完整校验" : "快速校验"),
                ("文件 / 大小", $"{record.CopiedFiles:N0} 个文件 · {Formatting.Bytes(record.CopiedBytes)}"),
                ("处理模式", "仅复制校验：原映射未切换，源文件已保留"),
                ("操作人", record.Actor)
            };
            var infoCard = new CardPanel { Width = 690, Height = 238, Padding = new Padding(18, 12, 18, 10) };
            var infoStack = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, BackColor = Color.White };
            foreach (var (key, value) in rows)
            {
                var row = new FlowLayoutPanel { AutoSize = true, WrapContents = false, BackColor = Color.White, Margin = new Padding(0, 2, 0, 2) };
                row.Controls.Add(new Label { Text = key + "：", AutoSize = true, Width = 92, Font = Theme.Font(9f, FontStyle.Bold), ForeColor = Theme.TextSecondary, BackColor = Color.White });
                row.Controls.Add(new Label { Text = value, AutoSize = true, MaximumSize = new Size(540, 0), Font = Theme.Font(9f), ForeColor = Theme.TextPrimary, BackColor = Color.White });
                infoStack.Controls.Add(row);
            }
            infoCard.Controls.Add(infoStack);
            stack.Controls.Add(infoCard);
            if (success)
            {
                var note = Ui.Label("原始文件夹仍由原电脑保存并可继续使用；请人工核对目标副本后再做后续安排。本版本未切换映射，也未删除任何源文件。", 8.75f, FontStyle.Regular, Theme.TextSecondary);
                note.MaximumSize = new Size(680, 0);
                note.Margin = new Padding(0, 12, 0, 0);
                stack.Controls.Add(note);
            }
        }
        _content.Controls.Add(stack);
    }

    private async Task NextAsync()
    {
        if (_step == 4)
        {
            DialogResult = DialogResult.OK;
            Close();
            return;
        }
        if (_step == 0)
        {
            var m = _session.Manifest!;
            if (_unitCombo.SelectedIndex >= 0 && _unitCombo.SelectedIndex < m.Units.Count)
                _unit = m.Units[_unitCombo.SelectedIndex];
            if (_unit is null)
            {
                MessageBox.Show(this, "请选择文件夹。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
        }
        if (_step == 1)
        {
            TargetChanged(null, EventArgs.Empty);
            var m = _session.Manifest!;
            if (_target is null || _target.Id == _unit?.OwnerNodeId || !_target.IsOnline || _target.FreeBytes < (_unit?.SizeBytes ?? 0))
            {
                MessageBox.Show(this, "请选择一台在线、不是当前存放电脑且空间充足的目标电脑。", "无法继续", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
        }
        if (_step == 2)
        {
            var m = _session.Manifest!;
            try
            {
                var source = m.Nodes.FirstOrDefault(n => n.Id == _unit!.OwnerNodeId);
                var sourceDir = source is null ? null : AppPaths.ResolveUnitPath(source, _unit!);
                if (sourceDir is null || !Directory.Exists(sourceDir))
                {
                    MessageBox.Show(this, "源文件夹当前不可读取，无法复制。请确认存放电脑在线且目录可访问。", "预检失败", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
                var targetDir = Path.Combine(AppPaths.ResolveNodeRoot(m, _target!), _unit!.Id);
                if (Directory.Exists(targetDir) && Directory.EnumerateFileSystemEntries(targetDir).Any())
                {
                    MessageBox.Show(this, "目标位置已存在同名且非空的目录，未做任何修改。请先人工核对。", "预检失败", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "预检失败：" + ex.Message, "无法继续", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            _step = 3;
            await RenderAsync();
            return;
        }
        if (_step < 4)
        {
            _step++;
            await RenderAsync();
        }
    }
}