using System.Runtime.InteropServices;
using PotluckFS.App.UIControls;
using PotluckFS.Core.Models;

namespace PotluckFS.App.Pages;

public abstract class PageBase : UserControl
{
    private const int WM_SETREDRAW = 0x000B;
    protected AppSession Session { get; }
    protected MainForm Host { get; }
    private readonly FlowLayoutPanel _flow;
    private bool _refreshing;

    [DllImport("user32.dll")]
    private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

    protected PageBase(AppSession session, MainForm host)
    {
        Session = session;
        Host = host;
        Dock = DockStyle.Fill;
        BackColor = Theme.Background;
        AutoScroll = false;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        DoubleBuffered = true;

        _flow = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            AutoScroll = true,
            BackColor = Theme.Background,
            Padding = new Padding(28, 24, 28, 28)
        };
        Controls.Add(_flow);
        _flow.Resize += (_, _) => ResizeBlocks();
    }

    /// <summary>整页刷新统一入口：暂停绘制与布局，重建完成后再一次性显示，避免按钮点击时整页闪烁。</summary>
    public void RefreshData()
    {
        if (_refreshing) return;
        _refreshing = true;
        var scroll = _flow.AutoScrollPosition;
        Host.BeginBulkUpdate();
        _flow.SuspendLayout();
        SetRedraw(false);
        try
        {
            BuildData();
            ResizeBlocksCore();
        }
        finally
        {
            _flow.ResumeLayout(true);
            if (scroll.X != 0 || scroll.Y != 0) _flow.AutoScrollPosition = new Point(-scroll.X, -scroll.Y);
            SetRedraw(true);
            _flow.Invalidate(true);
            _flow.Update();
            Host.EndBulkUpdate();
            _refreshing = false;
        }
    }

    protected abstract void BuildData();

    private void SetRedraw(bool enabled)
    {
        if (IsHandleCreated) SendMessage(Handle, WM_SETREDRAW, (IntPtr)(enabled ? 1 : 0), IntPtr.Zero);
        if (_flow.IsHandleCreated) SendMessage(_flow.Handle, WM_SETREDRAW, (IntPtr)(enabled ? 1 : 0), IntPtr.Zero);
    }

    protected void ClearBlocks()
    {
        foreach (Control control in _flow.Controls.Cast<Control>().ToList())
        {
            _flow.Controls.Remove(control);
            control.Dispose();
        }
    }

    protected void AddBlock(Control control, int bottomMargin = 16)
    {
        float scale = DeviceDpi / 96f;
        if (scale > 1.001f) control.Scale(new SizeF(scale, scale));
        control.Margin = new Padding(0, 0, 0, (int)Math.Round(bottomMargin * Math.Max(1f, scale)));
        control.Width = ContentWidth;
        _flow.Controls.Add(control);
    }

    protected int ContentWidth => Math.Max(420, _flow.ClientSize.Width - _flow.Padding.Horizontal - SystemInformation.VerticalScrollBarWidth - 6);

    private void ResizeBlocks()
    {
        if (_refreshing) return;
        _flow.SuspendLayout();
        ResizeBlocksCore();
        _flow.ResumeLayout(true);
    }

    private void ResizeBlocksCore()
    {
        int width = ContentWidth;
        foreach (Control c in _flow.Controls) c.Width = width;
    }

    protected Panel Header(string title, string subtitle, params Control[] actions)
    {
        var panel = new Panel { Height = 66, BackColor = Color.Transparent };
        var left = new Panel { Dock = DockStyle.Fill, BackColor = Color.Transparent };
        var titleLabel = new Label
        {
            Text = title,
            AutoSize = true,
            Font = Theme.Font(18f, FontStyle.Bold),
            ForeColor = Theme.TextPrimary,
            Location = new Point(0, 0)
        };
        var subLabel = new Label
        {
            Text = subtitle,
            AutoSize = true,
            Font = Theme.Font(8.75f),
            ForeColor = Theme.TextSecondary,
            Location = new Point(1, 34)
        };
        left.Controls.Add(titleLabel);
        left.Controls.Add(subLabel);

        var right = new FlowLayoutPanel
        {
            Dock = DockStyle.Right,
            AutoSize = true,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            BackColor = Color.Transparent,
            Padding = new Padding(0, 12, 0, 0)
        };
        foreach (var action in actions) right.Controls.Add(action);

        panel.Controls.Add(left);
        panel.Controls.Add(right);
        return panel;
    }

    protected CardPanel AlertCard(CheckSeverity severity, string title, string detail, string? actionText = null, Action? action = null, string? action2Text = null, Action? action2 = null)
    {
        Color fill, border, fore, iconColor;
        string glyph;
        switch (severity)
        {
            case CheckSeverity.Error:
                fill = Theme.DangerSoft; border = Color.FromArgb(0xFB, 0xC8, 0xC8); fore = Color.FromArgb(0x99, 0x1B, 0x1B); iconColor = Theme.Danger; glyph = "\uE783";
                break;
            case CheckSeverity.Warning:
                fill = Theme.WarningSoft; border = Color.FromArgb(0xFD, 0xE0, 0xA8); fore = Color.FromArgb(0x92, 0x53, 0x05); iconColor = Theme.Warning; glyph = "\uE7BA";
                break;
            default:
                fill = Theme.SuccessSoft; border = Color.FromArgb(0xBF, 0xE8, 0xCD); fore = Color.FromArgb(0x14, 0x6C, 0x35); iconColor = Theme.Success; glyph = "\uE73E";
                break;
        }

        var card = new CardPanel { FillColor = fill, BackColor = fill, BorderColor = border, Padding = new Padding(16, 12, 16, 12), Height = 64 };
        var table = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 1, BackColor = fill, Margin = new Padding(0) };
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 34));
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        table.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

        var icon = new Label
        {
            Text = glyph,
            Font = new Font(Theme.IconFont, 14f, FontStyle.Regular, GraphicsUnit.Point),
            ForeColor = iconColor,
            BackColor = fill,
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleLeft
        };
        var textPanel = new Panel { Dock = DockStyle.Fill, BackColor = fill };
        var titleLabel = new Label { Text = title, AutoSize = true, Font = Theme.Font(9.5f, FontStyle.Bold), ForeColor = fore, BackColor = fill, Location = new Point(0, 2) };
        var detailLabel = new Label { Text = detail, AutoSize = true, Font = Theme.Font(8.5f), ForeColor = fore, BackColor = fill, Location = new Point(0, 23) };
        textPanel.Controls.Add(titleLabel);
        textPanel.Controls.Add(detailLabel);

        var buttons = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.LeftToRight, WrapContents = false, BackColor = fill, Dock = DockStyle.Fill };
        if (actionText is not null && action is not null)
        {
            var button = Ui.SecondaryButton(actionText, Math.Max(76, actionText.Length * 14 + 18));
            button.Height = 32;
            button.Click += (_, _) => action();
            buttons.Controls.Add(button);
        }
        if (action2Text is not null && action2 is not null)
        {
            var button2 = Ui.GhostButton(action2Text, Math.Max(70, action2Text.Length * 14 + 12));
            button2.Height = 32;
            button2.Click += (_, _) => action2();
            buttons.Controls.Add(button2);
        }

        table.Controls.Add(icon, 0, 0);
        table.Controls.Add(textPanel, 1, 0);
        table.Controls.Add(buttons, 2, 0);
        card.Controls.Add(table);
        return card;
    }

    protected static Label Cell(string text, Color? fore = null, bool bold = false) => new()
    {
        Text = text,
        AutoSize = true,
        Font = Theme.Font(9f, bold ? FontStyle.Bold : FontStyle.Regular),
        ForeColor = fore ?? Theme.TextPrimary,
        BackColor = Color.Transparent,
        Margin = new Padding(0)
    };

    protected static Panel InfoRow(string label, string value, int labelWidth = 110)
    {
        var panel = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, BackColor = Color.Transparent, Margin = new Padding(0, 0, 0, 6), Dock = DockStyle.Top };
        panel.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, labelWidth));
        panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        var l = new Label { Text = label, AutoSize = true, Font = Theme.Font(9f), ForeColor = Theme.TextSecondary, BackColor = Color.Transparent };
        var v = new Label { Text = value, AutoSize = true, Font = Theme.Font(9f), ForeColor = Theme.TextPrimary, BackColor = Color.Transparent };
        panel.Controls.Add(l, 0, 0);
        panel.Controls.Add(v, 1, 0);
        return panel;
    }
}