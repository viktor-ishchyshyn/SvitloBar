using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using SvitloBar.Core.Models;

namespace SvitloBar.Hosts.Win32;

/// <summary>
/// Pure GDI+ renderer producing 32-bit premultiplied ARGB (<see cref="PixelFormat.Format32bppPArgb"/>) bitmaps
/// for the native Win32 Windows 11 taskbar child widget (<c>UpdateLayeredWindow</c>).
/// Supports DPI scaling, dark/light taskbar themes, soft rounded hover/pressed states,
/// 4-state vector lightning bolt with optional offline indicator dot, and crisp <c>Segoe UI Variable</c> text.
/// </summary>
public static class TaskbarWidgetRenderer
{
    private const double MinWidthDips = 56.0;
    private const double MaxWidthDips = 220.0;
    private const double HorizontalPaddingDips = 8.0;
    private const double IconBoxSizeDips = 16.0;
    private const double IconTextGapDips = 6.0;
    private const double CornerRadiusDips = 4.0;
    private const float BaseFontSizeDips = 12.5f;

    private static readonly Color PowerOnColor = Color.FromArgb(0xFF, 0x4A, 0xDE, 0x80);    // #4ADE80
    private static readonly Color OutageColor = Color.FromArgb(0xFF, 0xF4, 0x3F, 0x5E);     // #F43F5E
    private static readonly Color PossibleColor = Color.FromArgb(0xFF, 0xFA, 0xCC, 0x15);   // #FACC15
    private static readonly Color EmergencyColor = Color.FromArgb(0xFF, 0xF9, 0x73, 0x16);  // #F97316
    private static readonly Color UnknownColor = Color.FromArgb(0xFF, 0x94, 0xA3, 0xB8);    // #94A3B8

    private static readonly Color DarkThemeTextColor = Color.FromArgb(0xFF, 0xFF, 0xFF, 0xFF);
    private static readonly Color LightThemeTextColor = Color.FromArgb(0xF2, 0x0F, 0x17, 0x2A);

    private static readonly Color DarkHoverFill = Color.FromArgb(0x1C, 0xFF, 0xFF, 0xFF);
    private static readonly Color DarkHoverBorder = Color.FromArgb(0x16, 0xFF, 0xFF, 0xFF);
    private static readonly Color DarkPressedFill = Color.FromArgb(0x12, 0xFF, 0xFF, 0xFF);

    private static readonly Color LightHoverFill = Color.FromArgb(0x96, 0xFF, 0xFF, 0xFF);
    private static readonly Color LightHoverBorder = Color.FromArgb(0x1E, 0x00, 0x00, 0x00);
    private static readonly Color LightPressedFill = Color.FromArgb(0x6E, 0xFF, 0xFF, 0xFF);

    // Imperceptible 1/255 alpha fill across the rounded pill interior so Win32 UpdateLayeredWindow
    // hit-testing never falls through transparent padding or gaps between glyphs to Shell_TrayWnd.
    private static readonly Color IdleHitTestFill = Color.FromArgb(0x01, 0x00, 0x00, 0x00);

    private static readonly Color DarkOfflineHalo = Color.FromArgb(0xE0, 0x1E, 0x29, 0x3B);
    private static readonly Color LightOfflineHalo = Color.FromArgb(0xE8, 0xF1, 0xF5, 0xF9);

    private static readonly string ResolvedFontFamilyName = ResolvePreferredFontFamily();

    /// <summary>
    /// Measures the exact physical pixel width required to display the lightning bolt icon and
    /// <paramref name="compactText"/> at <paramref name="dpiScale"/>, clamped to native taskbar pill bounds.
    /// </summary>
    public static int MeasureWidthPx(string compactText, double dpiScale)
    {
        double safeScale = NormalizeDpiScale(dpiScale);
        string text = compactText ?? string.Empty;

        double textWidthPx = 0.0;
        if (text.Length > 0)
        {
            using var scratch = new Bitmap(1, 1, PixelFormat.Format32bppPArgb);
            using var g = Graphics.FromImage(scratch);
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;

            using var font = CreateLabelFont(safeScale);
            using var format = CreateTextFormat();
            SizeF measured = g.MeasureString(text, font, int.MaxValue, format);
            textWidthPx = Math.Ceiling(measured.Width) + Math.Ceiling(2.0 * safeScale);
        }

        double iconAndPaddingPx =
            (HorizontalPaddingDips * 2.0 * safeScale) +
            (IconBoxSizeDips * safeScale) +
            (text.Length > 0 ? IconTextGapDips * safeScale : 0.0);

        double totalPx = iconAndPaddingPx + textWidthPx;
        double minPx = MinWidthDips * safeScale;
        double maxPx = MaxWidthDips * safeScale;

        return (int)Math.Ceiling(Math.Clamp(totalPx, minPx, maxPx));
    }

    /// <summary>
    /// Renders the taskbar widget pill into a new 32-bit premultiplied ARGB <see cref="Bitmap"/>
    /// suitable for direct transfer via Win32 <c>UpdateLayeredWindow</c>.
    /// Caller owns and must dispose the returned <see cref="Bitmap"/>.
    /// </summary>
    public static Bitmap RenderWidgetBitmap(
        PowerStatus status,
        string compactText,
        bool isOffline,
        TaskbarThemeMode theme,
        bool isHovered,
        bool isPressed,
        int widthPx,
        int heightPx,
        double dpiScale)
    {
        int safeWidth = Math.Max(16, widthPx);
        int safeHeight = Math.Max(16, heightPx);
        float scale = (float)NormalizeDpiScale(dpiScale);

        var bitmap = new Bitmap(safeWidth, safeHeight, PixelFormat.Format32bppPArgb);
        using (var g = Graphics.FromImage(bitmap))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.CompositingMode = CompositingMode.SourceOver;
            g.CompositingQuality = CompositingQuality.HighQuality;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            g.Clear(Color.Transparent);

            // 1. Pill hit-test surface + optional Windows 11 Fluent rounded hover / pressed background.
            if (isHovered || isPressed)
            {
                DrawPillBackground(g, safeWidth, safeHeight, theme, isPressed, scale);
            }
            else
            {
                DrawIdleHitTestSurface(g, safeWidth, safeHeight, scale);
            }

            // 2. Vector status lightning bolt + optional offline indicator dot.
            float paddingX = (float)(HorizontalPaddingDips * scale);
            float iconSize = (float)(IconBoxSizeDips * scale);
            float iconTop = (safeHeight - iconSize) / 2.0f;

            DrawLightningBolt(g, paddingX, iconTop, iconSize, GetStatusColor(status));

            if (isOffline)
            {
                DrawOfflineDot(g, paddingX, iconTop, iconSize, theme, scale);
            }

            // 3. Crisp DPI-scaled compact status / countdown label.
            if (!string.IsNullOrWhiteSpace(compactText))
            {
                float textLeft = paddingX + iconSize + (float)(IconTextGapDips * scale);
                float textWidth = Math.Max(1f, safeWidth - textLeft - paddingX + (2f * scale));
                var textRect = new RectangleF(textLeft, 0f, textWidth, safeHeight);

                using var font = CreateLabelFont(scale);
                using var textBrush = new SolidBrush(theme == TaskbarThemeMode.Light ? LightThemeTextColor : DarkThemeTextColor);
                using var format = CreateTextFormat();
                g.DrawString(compactText, font, textBrush, textRect, format);
            }
        }

        return bitmap;
    }

    /// <summary>
    /// Maps <see cref="PowerStatus"/> to the palette accent color shared with the tray icon and Flyout.
    /// </summary>
    public static Color GetStatusColor(PowerStatus status) => status switch
    {
        PowerStatus.PowerOn => PowerOnColor,
        PowerStatus.Outage => OutageColor,
        PowerStatus.Possible => PossibleColor,
        PowerStatus.Emergency => EmergencyColor,
        _ => UnknownColor
    };

    private static void DrawPillBackground(
        Graphics g,
        int width,
        int height,
        TaskbarThemeMode theme,
        bool isPressed,
        float scale)
    {
        Color fillColor;
        Color borderColor;

        if (theme == TaskbarThemeMode.Light)
        {
            fillColor = isPressed ? LightPressedFill : LightHoverFill;
            borderColor = LightHoverBorder;
        }
        else
        {
            fillColor = isPressed ? DarkPressedFill : DarkHoverFill;
            borderColor = DarkHoverBorder;
        }

        float inset = Math.Max(0.5f, 0.5f * scale);
        var bounds = new RectangleF(inset, inset, Math.Max(1f, width - (inset * 2f)), Math.Max(1f, height - (inset * 2f)));
        float radius = (float)(CornerRadiusDips * scale);

        using var path = CreateRoundedRectPath(bounds, radius);
        using var fillBrush = new SolidBrush(fillColor);
        g.FillPath(fillBrush, path);

        if (!isPressed)
        {
            using var borderPen = new Pen(borderColor, Math.Max(1f, scale));
            g.DrawPath(borderPen, path);
        }
    }

    private static void DrawIdleHitTestSurface(Graphics g, int width, int height, float scale)
    {
        float inset = Math.Max(0.5f, 0.5f * scale);
        var bounds = new RectangleF(inset, inset, Math.Max(1f, width - (inset * 2f)), Math.Max(1f, height - (inset * 2f)));
        float radius = (float)(CornerRadiusDips * scale);

        CompositingMode previousMode = g.CompositingMode;
        g.CompositingMode = CompositingMode.SourceCopy;
        try
        {
            using var path = CreateRoundedRectPath(bounds, radius);
            using var fillBrush = new SolidBrush(IdleHitTestFill);
            g.FillPath(fillBrush, path);
        }
        finally
        {
            g.CompositingMode = previousMode;
        }
    }

    private static void DrawLightningBolt(Graphics g, float left, float top, float size, Color color)
    {
        // Classic crisp 7-vertex lightning bolt matching TrayIconRenderer and FluentDarkTheme.xaml.
        float sx = size / 16.0f;
        float sy = size / 16.0f;

        PointF[] bolt =
        [
            new(left + (9.6f * sx),  top + (0.8f * sy)),
            new(left + (2.8f * sx),  top + (9.2f * sy)),
            new(left + (7.6f * sx),  top + (9.2f * sy)),
            new(left + (6.2f * sx),  top + (15.2f * sy)),
            new(left + (13.2f * sx), top + (6.8f * sy)),
            new(left + (8.4f * sx),  top + (6.8f * sy)),
            new(left + (9.6f * sx),  top + (0.8f * sy))
        ];

        using var path = new GraphicsPath();
        path.AddPolygon(bolt);

        using var fillBrush = new SolidBrush(color);
        g.FillPath(fillBrush, path);
    }

    private static void DrawOfflineDot(Graphics g, float iconLeft, float iconTop, float iconSize, TaskbarThemeMode theme, float scale)
    {
        float dotDiameter = Math.Max(4f, 5.0f * scale);
        float dotX = iconLeft + iconSize - dotDiameter + (1.0f * scale);
        float dotY = iconTop + iconSize - dotDiameter + (0.5f * scale);

        Color haloColor = theme == TaskbarThemeMode.Light ? LightOfflineHalo : DarkOfflineHalo;
        float haloStroke = Math.Max(1.0f, 1.3f * scale);

        using var haloPen = new Pen(haloColor, haloStroke);
        using var dotBrush = new SolidBrush(UnknownColor);

        g.FillEllipse(dotBrush, dotX, dotY, dotDiameter, dotDiameter);
        g.DrawEllipse(haloPen, dotX, dotY, dotDiameter, dotDiameter);
    }

    private static GraphicsPath CreateRoundedRectPath(RectangleF bounds, float radius)
    {
        float diameter = Math.Min(radius * 2f, Math.Min(bounds.Width, bounds.Height));
        var path = new GraphicsPath();

        if (diameter <= 0.5f)
        {
            path.AddRectangle(bounds);
            return path;
        }

        var arc = new RectangleF(bounds.Location, new SizeF(diameter, diameter));
        path.AddArc(arc, 180, 90);
        arc.X = bounds.Right - diameter;
        path.AddArc(arc, 270, 90);
        arc.Y = bounds.Bottom - diameter;
        path.AddArc(arc, 0, 90);
        arc.X = bounds.Left;
        path.AddArc(arc, 90, 90);
        path.CloseFigure();
        return path;
    }

    private static Font CreateLabelFont(double dpiScale)
    {
        float fontSizePx = (float)(BaseFontSizeDips * dpiScale);
        return new Font(ResolvedFontFamilyName, fontSizePx, FontStyle.Bold, GraphicsUnit.Pixel);
    }

    private static StringFormat CreateTextFormat()
    {
        var format = new StringFormat(StringFormat.GenericTypographic)
        {
            Alignment = StringAlignment.Near,
            LineAlignment = StringAlignment.Center,
            Trimming = StringTrimming.EllipsisCharacter,
            FormatFlags = StringFormatFlags.NoWrap | StringFormatFlags.LineLimit
        };
        return format;
    }

    private static double NormalizeDpiScale(double dpiScale) =>
        double.IsFinite(dpiScale) && dpiScale > 0.25 && dpiScale <= 6.0 ? dpiScale : 1.0;

    private static string ResolvePreferredFontFamily()
    {
        string[] candidates = ["Segoe UI Variable Text", "Segoe UI Variable", "Segoe UI"];
        try
        {
            using var collection = new InstalledFontCollection();
            var installed = new HashSet<string>(
                collection.Families.Select(f => f.Name),
                StringComparer.OrdinalIgnoreCase);

            foreach (string candidate in candidates)
            {
                if (installed.Contains(candidate))
                {
                    return candidate;
                }
            }
        }
        catch
        {
            // Fall back to standard Windows Segoe UI if font enumeration fails.
        }

        return "Segoe UI";
    }
}
