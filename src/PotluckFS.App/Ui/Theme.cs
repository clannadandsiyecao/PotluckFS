using System.Drawing.Drawing2D;

namespace PotluckFS.App.UIControls;

public static class Theme
{
    public static readonly Color Primary = Color.FromArgb(0x25, 0x63, 0xEB);
    public static readonly Color PrimaryHover = Color.FromArgb(0x1D, 0x4E, 0xD8);
    public static readonly Color PrimarySoft = Color.FromArgb(0xEA, 0xF1, 0xFF);
    public static readonly Color Secondary = Color.FromArgb(0x12, 0xB5, 0xA5);
    public static readonly Color SecondarySoft = Color.FromArgb(0xE6, 0xF8, 0xF5);
    public static readonly Color Accent = Color.FromArgb(0xFF, 0x9F, 0x43);
    public static readonly Color AccentSoft = Color.FromArgb(0xFF, 0xF3, 0xE3);
    public static readonly Color Success = Color.FromArgb(0x16, 0xA3, 0x4A);
    public static readonly Color SuccessSoft = Color.FromArgb(0xE9, 0xF9, 0xEF);
    public static readonly Color Warning = Color.FromArgb(0xD9, 0x77, 0x06);
    public static readonly Color WarningSoft = Color.FromArgb(0xFF, 0xF6, 0xE5);
    public static readonly Color Danger = Color.FromArgb(0xDC, 0x26, 0x26);
    public static readonly Color DangerSoft = Color.FromArgb(0xFE, 0xEC, 0xEC);
    public static readonly Color TextPrimary = Color.FromArgb(0x0F, 0x17, 0x2A);
    public static readonly Color TextSecondary = Color.FromArgb(0x47, 0x55, 0x69);
    public static readonly Color TextMuted = Color.FromArgb(0x94, 0xA3, 0xB8);
    public static readonly Color Border = Color.FromArgb(0xE2, 0xE8, 0xF0);
    public static readonly Color Background = Color.FromArgb(0xF5, 0xF7, 0xFB);
    public static readonly Color Surface = Color.White;
    public static readonly Color Hover = Color.FromArgb(0xF1, 0xF5, 0xF9);

    public const string FontName = "Microsoft YaHei UI";
    public const string IconFont = "Segoe MDL2 Assets";

    public static Font Font(float size, FontStyle style = FontStyle.Regular) =>
        new(FontName, size, style, GraphicsUnit.Point);

    public static Font Display(float size, FontStyle style = FontStyle.Bold) =>
        new("Segoe UI Variable Display", size, style, GraphicsUnit.Point);

    public static GraphicsPath RoundedRect(Rectangle rect, int radius)
    {
        var path = new GraphicsPath();
        if (rect.Width <= 0 || rect.Height <= 0)
        {
            path.AddRectangle(rect);
            return path;
        }
        int d = Math.Max(1, Math.Min(radius * 2, Math.Min(rect.Width, rect.Height)));
        path.AddArc(rect.X, rect.Y, d, d, 180, 90);
        path.AddArc(rect.Right - d, rect.Y, d, d, 270, 90);
        path.AddArc(rect.Right - d, rect.Bottom - d, d, d, 0, 90);
        path.AddArc(rect.X, rect.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }
}