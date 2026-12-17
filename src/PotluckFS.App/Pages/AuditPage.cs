using PotluckFS.App.Dialogs;
using PotluckFS.App.UIControls;
using PotluckFS.Core.Models;
using PotluckFS.Core.Services;
using PotluckFS.Windows;

namespace PotluckFS.App.Pages;

public sealed class AuditPage : PageBase
{
    private ComboBox? _memberCombo;
    private ComboBox? _nodeCombo;
    private ComboBox? _operationCombo;
    private ComboBox? _confidenceCombo;
    private TextBox? _keywordBox;
    private CheckBox? _includeReads;
    private CheckBox? _rawMode;
    private SmoothGrid? _grid;
    private Label? _summaryLabel;
    private List<AuditEvent> _current = new();
    private List<AuditEvent> _windowsEvents = new();
    private string _windowsMessage = string.Empty;

    public AuditPage(AppSession session, MainForm host) : base(session, host) { }

    protected override void BuildData()
    {
        ClearBlocks();
        var m = Session.Manifest;
        if (m is null) return;

        var header = Header("操作记录", "按人员、时间、文件和操作类型查询；记录来自存放电脑的 Windows 安全日志，读取需要有人打开 PotluckFS 或事件查看器",
            Ui.SecondaryButton("刷新本机日志", 112),
            Ui.PrimaryButton("导出 CSV", 96));
        var buttons = header.Controls.OfType<FlowLayoutPanel>().SelectMany(f => f.Controls.OfType<RoundedButton>()).ToList();
        if (buttons.Count >= 2)
        {
            buttons[0].Click += (_, _) => { LoadWindowsEvents(); RefreshData(); };
            buttons[1].Click += (_, _) => ExportCurrent();
        }
        AddBlock(header, 12);

        AddBlock(BuildFilters(m), 12);
        _summaryLabel = new Label
        {
            AutoSize = true,
            MaximumSize = new Size(1000, 0),
            Font = Theme.Font(8.75f),
            ForeColor = Theme.TextSecondary,
            BackColor = Color.FromArgb(0xF5, 0xF7, 0xFB),
            Padding = new Padding(0, 2, 0, 2)
        };
        AddBlock(_summaryLabel, 8);
        AddBlock(BuildGrid(m), 0);

        RunQuery();
    }

    private CardPanel BuildFilters(ClusterManifest m)
    {
        var card = new CardPanel { Height = 148, Padding = new Padding(18, 12, 18, 10) };
        var table = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2, BackColor = Color.White };
        table.RowStyles.Add(new RowStyle(SizeType.Absolute, 44));
        table.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        var row1 = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.LeftToRight, WrapContents = false, BackColor = Color.White };
        row1.Controls.Add(InlineLabel("成员"));
        _memberCombo = Ui.ComboBox(new[] { "全部" }.Concat(m.Members.Select(x => x.DisplayName)), 110);
        row1.Controls.Add(_memberCombo);
        row1.Controls.Add(InlineLabel("电脑"));
        _nodeCombo = Ui.ComboBox(new[] { "全部" }.Concat(m.Nodes.Select(x => x.Id)), 100);
        row1.Controls.Add(_nodeCombo);
        row1.Controls.Add(InlineLabel("类型"));
        _operationCombo = Ui.ComboBox(new[] { "全部", "新建", "修改", "删除", "重命名", "改权限", "访问", "读取", "管理操作", "写入失败" }, 110);
        row1.Controls.Add(_operationCombo);
        row1.Controls.Add(InlineLabel("可信度"));
        _confidenceCombo = Ui.ComboBox(new[] { "全部", "确定", "疑似", "无法确定" }, 96);
        row1.Controls.Add(_confidenceCombo);

        var row2 = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.LeftToRight, WrapContents = false, BackColor = Color.White };
        row2.Controls.Add(InlineLabel("文件路径"));
        _keywordBox = Ui.TextBox("文件名或路径关键字");
        _keywordBox.Width = 210;
        row2.Controls.Add(_keywordBox);
        _includeReads = new CheckBox { Text = "包含读取/访问", AutoSize = true, BackColor = Color.White, ForeColor = Theme.TextSecondary, Margin = new Padding(2, 6, 10, 0) };
        row2.Controls.Add(_includeReads);
        _rawMode = new CheckBox { Text = "原始事件视图", AutoSize = true, BackColor = Color.White, ForeColor = Theme.TextSecondary, Margin = new Padding(0, 6, 10, 0) };
        row2.Controls.Add(_rawMode);
        var queryButton = Ui.PrimaryButton("查询", 80);
        queryButton.Height = 32;
        queryButton.Margin = new Padding(0, 2, 6, 0);
        queryButton.Click += (_, _) =>
        {
            if (_rawMode?.Checked == true && _windowsEvents.Count == 0) LoadWindowsEvents();
            RunQuery();
        };
        var resetButton = Ui.SecondaryButton("重置", 72);
        resetButton.Height = 32;
        resetButton.Margin = new Padding(0, 2, 0, 0);
        resetButton.Click += (_, _) =>
        {
            if (_memberCombo is not null) _memberCombo.SelectedIndex = 0;
            if (_nodeCombo is not null) _nodeCombo.SelectedIndex = 0;
            if (_operationCombo is not null) _operationCombo.SelectedIndex = 0;
            if (_confidenceCombo is not null) _confidenceCombo.SelectedIndex = 0;
            if (_keywordBox is not null) _keywordBox.Text = string.Empty;
            if (_includeReads is not null) _includeReads.Checked = false;
            if (_rawMode is not null) _rawMode.Checked = false;
            RunQuery();
        };
        row2.Controls.Add(queryButton);
        row2.Controls.Add(resetButton);

        _keywordBox.KeyDown += (_, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; RunQuery(); } };
        _rawMode.CheckedChanged += (_, _) =>
        {
            if (_rawMode.Checked && _windowsEvents.Count == 0) LoadWindowsEvents();
            RunQuery();
        };
        _includeReads.CheckedChanged += (_, _) => RunQuery();
        foreach (var combo in new[] { _memberCombo, _nodeCombo, _operationCombo, _confidenceCombo })
            combo.SelectedIndexChanged += (_, _) => RunQuery();

        table.Controls.Add(row1, 0, 0);
        table.Controls.Add(row2, 0, 1);
        card.Controls.Add(table);
        return card;
    }

    private static Label InlineLabel(string text) => new()
    {
        Text = text,
        AutoSize = true,
        Font = Theme.Font(8.75f, FontStyle.Bold),
        ForeColor = Theme.TextSecondary,
        BackColor = Color.White,
        Margin = new Padding(0, 7, 4, 0)
    };

    private CardPanel BuildGrid(ClusterManifest m)
    {
        var card = new CardPanel { Height = 420, Padding = new Padding(16, 12, 16, 10) };
        _grid = new SmoothGrid { Dock = DockStyle.Fill };
        _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "时间", FillWeight = 16 });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "成员（账号）", FillWeight = 16 });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "来源电脑", FillWeight = 10 });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "操作", FillWeight = 10 });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "文件路径", FillWeight = 38 });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "可信度", FillWeight = 10 });
        _grid.CellDoubleClick += (_, e) =>
        {
            if (e.RowIndex < 0) return;
            if (_grid.Rows[e.RowIndex].Tag is AuditEvent evt)
            {
                using var dialog = new EventDetailDialog(evt);
                dialog.ShowDialog(Host);
            }
        };
        _grid.SelectionChanged += (_, _) => { };
        card.Controls.Add(_grid);
        return card;
    }

    private void LoadWindowsEvents()
    {
        var (events, message) = AuditWindowsService.QuerySecurityLog(120);
        _windowsEvents = events;
        _windowsMessage = message;
    }

    private void RunQuery()
    {
        var m = Session.Manifest;
        if (m is null || _grid is null) return;
        bool raw = _rawMode?.Checked == true;
        var source = raw ? _windowsEvents : (m.AuditEvents.Count > 0 ? m.AuditEvents : _windowsEvents);
        var events = AuditQueryService.Query(
            source,
            member: _memberCombo?.SelectedItem?.ToString(),
            node: _nodeCombo?.SelectedItem?.ToString(),
            operation: _operationCombo?.SelectedItem?.ToString(),
            keyword: _keywordBox?.Text,
            confidence: _confidenceCombo?.SelectedItem?.ToString(),
            includeReads: _includeReads?.Checked == true);

        _current = events;
        _grid.Rows.Clear();
        foreach (var evt in events)
        {
            int row = _grid.Rows.Add(
                Formatting.FullTime(evt.Timestamp),
                $"{evt.MemberName}（{evt.Account}）",
                evt.NodeId,
                evt.Operation,
                evt.Path,
                evt.Confidence);
            _grid.Rows[row].Tag = evt;
            _grid.Rows[row].Cells[3].Style.ForeColor = evt.Operation.Contains("删除") ? Theme.Danger : evt.Operation.Contains("改权限") || evt.Operation.Contains("重命名") ? Theme.Warning : Theme.TextPrimary;
            _grid.Rows[row].Cells[5].Style.ForeColor = evt.Confidence == "确定" ? Theme.Success : evt.Confidence == "疑似" ? Theme.Warning : Theme.TextMuted;
        }

        if (_summaryLabel is not null)
        {
            _summaryLabel.Text = raw
                ? $"原始事件视图：{(_windowsMessage.Length > 0 ? _windowsMessage : "尚未读取")} · 当前筛选 {events.Count} 条。原始事件可能导致同一保存出现多条临时文件操作。"
                : $"整理后事件：当前筛选 {events.Count} 条（原始群组 {m.AuditEvents.Count} 条）· 节点离线或日志轮转期间可能缺失记录 · 读取/浏览事件默认不显示；“重命名”等操作可能标记为“疑似”，点行可查看原始事件。";
        }
    }

    private void ExportCurrent()
    {
        if (_current.Count == 0)
        {
            Host.ShowToast("当前筛选没有可导出的记录。", "warning");
            return;
        }
        using var dialog = new SaveFileDialog
        {
            Filter = "CSV 文件 (*.csv)|*.csv",
            FileName = $"PotluckFS-操作记录-{DateTime.Now:yyyyMMdd-HHmmss}.csv"
        };
        if (dialog.ShowDialog(Host) != DialogResult.OK) return;
        try
        {
            AuditQueryService.ExportCsvToFile(_current, dialog.FileName);
            if (Session.ActiveMember is not null && Session.Manifest is not null)
            {
                ManifestService.AddLog(Session.Manifest, Session.ActiveMember, "导出操作记录", $"{_current.Count} 条", "成功", Path.GetFileName(dialog.FileName));
                Session.Save();
            }
            Host.ShowToast($"已导出 {_current.Count} 条记录。", "success");
        }
        catch (Exception ex)
        {
            Host.ShowToast("导出失败：" + ex.Message, "danger");
        }
    }
}