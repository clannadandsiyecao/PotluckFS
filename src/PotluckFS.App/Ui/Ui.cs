using System.Drawing.Drawing2D;

namespace PotluckFS.App.UIControls;

public class CardPanel : Panel
{
    public int Radius { get; set; } = 12;
    public Color FillColor { get; set; } = Theme.Surface;
    public Color BorderColor { get; set; } = Theme.Border;
    public bool SubtleShadow { get; set; } = true;

    public CardPanel()
    {
        BackColor = Theme.Surface;
        FillColor = Theme.Surface;
        Padding = new Padding(20);
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
    }

    protected override void OnBackColorChanged(EventArgs e)
    {
        base.OnBackColorChanged(e);
        FillColor = BackColor;
    }

    protected override void OnResize(EventArgs eventargs)
    {
        base.OnResize(eventargs);
        if (Width > 0 && Height > 0)
        {
            using var path = Theme.RoundedRect(new Rectangle(0, 0, Width, Height), Radius);
            Region?.Dispose();
            Region = new Region(path);
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        e.Graphics.Clear(FillColor);
        using var pen = new Pen(BorderColor, 1);
        using var path = Theme.RoundedRect(new Rectangle(0, 0, Width - 1, Height - 1), Radius);
        e.Graphics.DrawPath(pen, path);
    }
}

public sealed class ToastPanel : Panel
{
    public string Message { get; set; } = string.Empty;

    public ToastPanel()
    {
        DoubleBuffered = true;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        e.Graphics.Clear(BackColor);
        var rect = ClientRectangle;
        rect.Inflate(-16, -10);
        TextRenderer.DrawText(e.Graphics, Message, Theme.Font(9.25f), rect, Color.White,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl);
    }
}

public class RoundedButton : Button
{
    private bool _hover;
    private bool _pressed;

    public Color BaseColor { get; set; } = Theme.Primary;
    public Color HoverColor { get; set; } = Theme.PrimaryHover;
    public Color PressedColor { get; set; } = Theme.PrimaryHover;
    public Color TextColor { get; set; } = Color.White;
    public Color BorderColor { get; set; } = Color.Transparent;
    public int Radius { get; set; } = 8;

    public RoundedButton()
    {
        FlatStyle = FlatStyle.Flat;
        FlatAppearance.BorderSize = 0;
        FlatAppearance.MouseOverBackColor = Color.Transparent;
        FlatAppearance.MouseDownBackColor = Color.Transparent;
        BackColor = Color.Transparent;
        ForeColor = TextColor;
        Font = Theme.Font(9.25f);
        Cursor = Cursors.Hand;
        Height = 36;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
    }

    protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hover = false; _pressed = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnMouseDown(MouseEventArgs mevent) { _pressed = true; Invalidate(); base.OnMouseDown(mevent); }
    protected override void OnMouseUp(MouseEventArgs mevent) { _pressed = false; Invalidate(); base.OnMouseUp(mevent); }

    protected override void OnPaint(PaintEventArgs pevent)
    {
        var g = pevent.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var parent = Parent;
        var parentColor = parent?.BackColor ?? Theme.Background;
        while (parent is not null && parentColor.A < 255)
        {
            parent = parent.Parent;
            parentColor = parent?.BackColor ?? Theme.Background;
        }
        if (parentColor.A < 255) parentColor = Theme.Background;
        g.Clear(parentColor);

        var color = !Enabled ? Color.FromArgb(0xC7, 0xD2, 0xE0) : _pressed ? PressedColor : _hover ? HoverColor : BaseColor;
        using var path = Theme.RoundedRect(new Rectangle(0, 0, Width - 1, Height - 1), Radius);
        using var brush = new SolidBrush(color);
        g.FillPath(brush, path);
        if (BorderColor != Color.Transparent)
        {
            using var pen = new Pen(BorderColor, 1);
            g.DrawPath(pen, path);
        }
        TextRenderer.DrawText(g, Text, Font, ClientRectangle, Enabled ? TextColor : Color.White, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
    }
}

public class NavButton : Button
{
    public bool Selected { get; private set; }
    public string IconGlyph { get; set; } = string.Empty;

    public NavButton(string text, string icon)
    {
        Text = text;
        IconGlyph = icon;
        Height = 44;
        TextAlign = ContentAlignment.MiddleLeft;
        Padding = new Padding(48, 0, 8, 0);
        FlatStyle = FlatStyle.Flat;
        FlatAppearance.BorderSize = 0;
        FlatAppearance.MouseOverBackColor = Theme.Hover;
        FlatAppearance.MouseDownBackColor = Theme.PrimarySoft;
        BackColor = Color.White;
        ForeColor = Theme.TextSecondary;
        Font = Theme.Font(9.5f);
        Cursor = Cursors.Hand;
        Margin = new Padding(10, 2, 10, 2);
    }

    public void SetSelected(bool selected)
    {
        Selected = selected;
        BackColor = selected ? Theme.PrimarySoft : Color.White;
        ForeColor = selected ? Theme.Primary : Theme.TextSecondary;
        Font = Theme.Font(9.5f, selected ? FontStyle.Bold : FontStyle.Regular);
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs pevent)
    {
        base.OnPaint(pevent);
        using var iconFont = new Font(Theme.IconFont, 11F, FontStyle.Regular, GraphicsUnit.Point);
        var color = Selected ? Theme.Primary : Theme.TextSecondary;
        TextRenderer.DrawText(pevent.Graphics, IconGlyph, iconFont, new Rectangle(16, 0, 28, Height), color, TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter);
    }
}

public class Pill : Label
{
    public Pill(string text, Color back, Color fore)
    {
        Text = text;
        AutoSize = true;
        BackColor = back;
        ForeColor = fore;
        Font = Theme.Font(8.5f, FontStyle.Bold);
        Padding = new Padding(8, 4, 8, 4);
        Margin = new Padding(0, 0, 6, 0);
    }
}

public class SmoothGrid : DataGridView
{
    public SmoothGrid()
    {
        DoubleBuffered = true;
        AllowUserToAddRows = false;
        AllowUserToDeleteRows = false;
        AllowUserToResizeRows = false;
        ReadOnly = true;
        RowHeadersVisible = false;
        AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
        BackgroundColor = Theme.Surface;
        BorderStyle = BorderStyle.None;
        GridColor = Color.FromArgb(0xEE, 0xF2, 0xF7);
        EnableHeadersVisualStyles = false;
        SelectionMode = DataGridViewSelectionMode.FullRowSelect;
        MultiSelect = false;
        AutoGenerateColumns = false;
        RowTemplate.Height = 40;
        ColumnHeadersHeight = 38;
        ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing;
        ColumnHeadersDefaultCellStyle = new DataGridViewCellStyle
        {
            BackColor = Color.FromArgb(0xF8, 0xFA, 0xFC),
            ForeColor = Theme.TextSecondary,
            Font = Theme.Font(8.5f, FontStyle.Bold),
            SelectionBackColor = Color.FromArgb(0xF8, 0xFA, 0xFC),
            SelectionForeColor = Theme.TextSecondary,
            Padding = new Padding(4, 0, 4, 0),
            Alignment = DataGridViewContentAlignment.MiddleLeft
        };
        DefaultCellStyle = new DataGridViewCellStyle
        {
            BackColor = Theme.Surface,
            ForeColor = Theme.TextPrimary,
            Font = Theme.Font(9f),
            SelectionBackColor = Theme.PrimarySoft,
            SelectionForeColor = Theme.TextPrimary,
            Padding = new Padding(4, 0, 4, 0),
            Alignment = DataGridViewContentAlignment.MiddleLeft
        };
        AlternatingRowsDefaultCellStyle = new DataGridViewCellStyle
        {
            BackColor = Color.FromArgb(0xFB, 0xFC, 0xFE),
            ForeColor = Theme.TextPrimary,
            SelectionBackColor = Theme.PrimarySoft,
            SelectionForeColor = Theme.TextPrimary,
            Padding = new Padding(4, 0, 4, 0)
        };
        CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal;
        AdvancedCellBorderStyle.Bottom = DataGridViewAdvancedCellBorderStyle.Single;
    }
}

public static class Ui
{
    public static Label Label(string text, float size = 9f, FontStyle style = FontStyle.Regular, Color? color = null, int maxWidth = 0)
    {
        var label = new Label
        {
            Text = text,
            AutoSize = maxWidth <= 0,
            ForeColor = color ?? Theme.TextPrimary,
            Font = Theme.Font(size, style),
            BackColor = Color.Transparent,
            Margin = new Padding(0, 0, 0, 4)
        };
        if (maxWidth > 0)
        {
            label.AutoSize = false;
            label.Width = maxWidth;
            label.Height = 0;
        }
        return label;
    }

    public static Label PageTitle(string text) => Label(text, 17f, FontStyle.Bold, Theme.TextPrimary);
    public static Label SectionTitle(string text) => Label(text, 11.5f, FontStyle.Bold, Theme.TextPrimary);
    public static Label Muted(string text) => Label(text, 8.75f, FontStyle.Regular, Theme.TextSecondary);

    public static RoundedButton PrimaryButton(string text, int width = 120)
    {
        return new RoundedButton
        {
            Text = text,
            Width = width,
            BaseColor = Theme.Primary,
            HoverColor = Theme.PrimaryHover,
            PressedColor = Theme.PrimaryHover,
            TextColor = Color.White,
            Margin = new Padding(0, 0, 8, 0)
        };
    }

    public static RoundedButton SecondaryButton(string text, int width = 110, Color? fore = null)
    {
        return new RoundedButton
        {
            Text = text,
            Width = width,
            BaseColor = Color.White,
            HoverColor = Theme.Hover,
            PressedColor = Theme.PrimarySoft,
            TextColor = fore ?? Theme.TextPrimary,
            BorderColor = Theme.Border,
            Margin = new Padding(0, 0, 8, 0)
        };
    }

    public static RoundedButton DangerButton(string text, int width = 110)
    {
        return new RoundedButton
        {
            Text = text,
            Width = width,
            BaseColor = Theme.Danger,
            HoverColor = Color.FromArgb(0xB9, 0x1C, 0x1C),
            PressedColor = Color.FromArgb(0x99, 0x1B, 0x1B),
            TextColor = Color.White,
            Margin = new Padding(0, 0, 8, 0)
        };
    }

    public static RoundedButton GhostButton(string text, int width = 90)
    {
        return new RoundedButton
        {
            Text = text,
            Width = width,
            BaseColor = Color.Transparent,
            HoverColor = Theme.Hover,
            PressedColor = Theme.PrimarySoft,
            TextColor = Theme.Primary,
            Radius = 8,
            Margin = new Padding(0, 0, 8, 0)
        };
    }

    public static Pill Badge(string text, string kind = "info")
    {
        return kind switch
        {
            "success" => new Pill(text, Theme.SuccessSoft, Theme.Success),
            "warning" => new Pill(text, Theme.WarningSoft, Theme.Warning),
            "danger" => new Pill(text, Theme.DangerSoft, Theme.Danger),
            "muted" => new Pill(text, Color.FromArgb(0xF1, 0xF5, 0xF9), Theme.TextSecondary),
            "accent" => new Pill(text, Theme.AccentSoft, Theme.Warning),
            _ => new Pill(text, Theme.PrimarySoft, Theme.Primary)
        };
    }

    public static TextBox TextBox(string placeholder = "", string text = "")
    {
        var box = new TextBox
        {
            AutoSize = false,
            Text = text,
            PlaceholderText = placeholder,
            BorderStyle = BorderStyle.FixedSingle,
            Font = Theme.Font(9.25f),
            BackColor = Color.White,
            ForeColor = Theme.TextPrimary,
            Margin = new Padding(0, 0, 8, 0)
        };
        box.Height = box.Font.Height + 8;
        return box;
    }

    public static ComboBox ComboBox(IEnumerable<string> items, int width = 130)
    {
        var combo = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            FlatStyle = FlatStyle.Flat,
            Font = Theme.Font(9.25f),
            Width = width,
            BackColor = Color.White,
            ForeColor = Theme.TextPrimary,
            Margin = new Padding(0, 0, 8, 0)
        };
        combo.Items.AddRange(items.Cast<object>().ToArray());
        if (combo.Items.Count > 0) combo.SelectedIndex = 0;
        return combo;
    }

    public static FlowLayoutPanel Row(params Control[] controls)
    {
        var panel = new FlowLayoutPanel
        {
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            AutoSize = true,
            BackColor = Color.Transparent,
            Margin = new Padding(0)
        };
        foreach (var c in controls) panel.Controls.Add(c);
        return panel;
    }

    public static FlowLayoutPanel Column(params Control[] controls)
    {
        var panel = new FlowLayoutPanel
        {
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            AutoSize = true,
            BackColor = Color.Transparent,
            Margin = new Padding(0)
        };
        foreach (var c in controls) panel.Controls.Add(c);
        return panel;
    }

    public static void StyleGrid(SmoothGrid grid)
    {
        grid.BackgroundColor = Theme.Surface;
        grid.DefaultCellStyle.SelectionBackColor = Theme.PrimarySoft;
        grid.DefaultCellStyle.SelectionForeColor = Theme.TextPrimary;
    }

    /// <summary>在窗口加载时按当前显示器 DPI 统一缩放布局，避免高分屏下控件与文字互相裁切。</summary>
    public static void EnableDpiScaling(Form form)
    {
        form.AutoScaleMode = AutoScaleMode.None;
        form.Load += (_, _) =>
        {
            float scale = form.DeviceDpi / 96f;
            if (scale > 1.001f)
            {
                form.Scale(new SizeF(scale, scale));
            }
        };
    }
}