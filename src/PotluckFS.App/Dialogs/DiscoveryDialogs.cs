using PotluckFS.App.UIControls;
using PotluckFS.Windows;

namespace PotluckFS.App.Dialogs;

public sealed class DiscoveryPickDialog : BaseDialog
{
    private readonly List<DiscoveryAnnouncement> _items;
    private readonly ListBox _list;

    public DiscoveryAnnouncement? Selected { get; private set; }

    public DiscoveryPickDialog(List<DiscoveryAnnouncement> items)
        : base("发现局域网共享", "选择要加入的共享（同一局域网/网段）", 560, 380)
    {
        _items = items;
        _list = new ListBox
        {
            Dock = DockStyle.Fill,
            Font = Theme.Font(9.25f),
            BorderStyle = BorderStyle.FixedSingle,
            IntegralHeight = false
        };
        foreach (var item in items)
            _list.Items.Add($"{item.ShareName} · 主电脑 {item.MasterDisplayName}（{item.MasterHostName} / {item.Address}）· 指纹 {item.Fingerprint}");
        if (items.Count > 0) _list.SelectedIndex = 0;
        ContentArea.Controls.Add(_list);

        AddCancel();
        var ok = AddPrimary("下一步");
        ok.Click += (_, _) =>
        {
            if (_list.SelectedIndex < 0 || _list.SelectedIndex >= _items.Count) return;
            Selected = _items[_list.SelectedIndex];
            DialogResult = DialogResult.OK;
            Close();
        };
    }
}

public sealed class JoinCodeDialog : BaseDialog
{
    private readonly TextBox _code;

    public string JoinCode => _code.Text.Trim();

    public JoinCodeDialog(DiscoveryAnnouncement announcement)
        : base("输入加入码", $"向 {announcement.MasterDisplayName}（{announcement.Address}）请求加入", 480, 270)
    {
        var stack = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, BackColor = Color.White };
        stack.Controls.Add(Ui.Label("请输入主用户电脑屏幕上显示的 6 位数字加入码：", 9.25f, FontStyle.Bold));
        _code = new TextBox
        {
            Width = 220,
            Font = Theme.Font(13f, FontStyle.Bold),
            MaxLength = 6,
            TextAlign = HorizontalAlignment.Center,
            PlaceholderText = "6 位数字",
            Margin = new Padding(0, 8, 0, 6)
        };
        stack.Controls.Add(_code);
        stack.Controls.Add(Ui.Label("加入码在主用户电脑：“设置 → 局域网发现与加入码”。\n输入错误不会返回任何共享信息。", 8.75f, FontStyle.Regular, Theme.TextMuted));
        ContentArea.Controls.Add(stack);

        AddCancel();
        var ok = AddPrimary("连接并读取");
        ok.Click += (_, _) =>
        {
            var text = _code.Text.Trim();
            if (text.Length != 6 || !text.All(char.IsDigit))
            {
                MessageBox.Show(this, "请输入 6 位数字加入码。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            DialogResult = DialogResult.OK;
            Close();
        };
        Shown += (_, _) => _code.Focus();
    }
}