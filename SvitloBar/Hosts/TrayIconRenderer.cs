using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using SvitloBar.Core.Models;

namespace SvitloBar.Hosts;

/// <summary>
/// Programmatically renders crisp 32x32 anti-aliased vector lightning icons for each <see cref="PowerStatus"/>
/// on a transparent background with deterministic <c>DestroyIcon</c> cleanup to prevent Win32 GDI handle leaks.
/// </summary>
public static class TrayIconRenderer
{
    /// <summary>
    /// Default icon canvas size in pixels (32x32 renders sharply at 100%–200% Windows 11 DPI scaling).
    /// </summary>
    public const int DefaultIconSize = 32;

    private static readonly Color PowerOnColor = Color.FromArgb(255, 74, 222, 128);     // #4ADE80
    private static readonly Color OutageColor = Color.FromArgb(255, 244, 63, 94);       // #F43F5E
    private static readonly Color PossibleColor = Color.FromArgb(255, 250, 204, 21);    // #FACC15
    private static readonly Color EmergencyColor = Color.FromArgb(255, 251, 146, 60);   // #FB923C
    private static readonly Color UnknownColor = Color.FromArgb(255, 148, 163, 184);    // #94A3B8
    private static readonly Color BoltOutlineColor = Color.FromArgb(145, 15, 23, 42);
    private static readonly Color OfflineDotFill = Color.FromArgb(255, 248, 250, 252);
    private static readonly Color OfflineDotBorder = Color.FromArgb(255, 15, 23, 42);

    /// <summary>
    /// Creates a newly owned <see cref="Icon"/> representing <paramref name="status"/>.
    /// Caller is responsible for disposing the returned <see cref="Icon"/>.
    /// </summary>
    /// <param name="status">Current effective power status.</param>
    /// <param name="isOffline">When <c>true</c>, draws a small contrasting badge dot in the bottom-right corner.</param>
    /// <param name="size">Target icon dimension in pixels (defaults to 32).</param>
    /// <returns>A freshly cloned, managed-owned <see cref="Icon"/>.</returns>
    public static Icon CreateIcon(PowerStatus status, bool isOffline = false, int size = DefaultIconSize)
    {
        if (size is < 16 or > 256)
        {
            throw new ArgumentOutOfRangeException(nameof(size), size, "Icon size must be between 16 and 256 pixels.");
        }

        using var bitmap = RenderBitmap(status, isOffline, size);
        IntPtr hIcon = bitmap.GetHicon();

        try
        {
            // Icon.FromHandle does NOT take ownership of hIcon; cloning transfers ownership to a fresh Icon
            // so we can immediately release the temporary Win32 HICON handle without leaking GDI resources.
            using var transientIcon = Icon.FromHandle(hIcon);
            return (Icon)transientIcon.Clone();
        }
        finally
        {
            DestroyIcon(hIcon);
        }
    }

    /// <summary>
    /// Renders the vector lightning bolt onto an ARGB <see cref="Bitmap"/> (exposed internally for unit testing).
    /// </summary>
    internal static Bitmap RenderBitmap(PowerStatus status, bool isOffline = false, int size = DefaultIconSize)
    {
        var bitmap = new Bitmap(size, size, PixelFormat.Format32bppArgb);

        using var g = Graphics.FromImage(bitmap);
        g.Clear(Color.Transparent);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.CompositingQuality = CompositingQuality.HighQuality;
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;

        float s = size;
        Color fillColor = GetStatusColor(status);

        using var boltPath = CreateLightningBoltPath(s);
        using (var fillBrush = new SolidBrush(fillColor))
        {
            g.FillPath(fillBrush, boltPath);
        }

        // Subtle dark outline keeps the vector bolt legible on both light and dark Windows 11 taskbars.
        using (var outlinePen = new Pen(BoltOutlineColor, Math.Max(1f, s * 0.042f))
        {
            LineJoin = LineJoin.Round
        })
        {
            g.DrawPath(outlinePen, boltPath);
        }

        if (isOffline)
        {
            DrawOfflineIndicator(g, s);
        }

        return bitmap;
    }

    internal static Color GetStatusColor(PowerStatus status) => status switch
    {
        PowerStatus.PowerOn => PowerOnColor,
        PowerStatus.Outage => OutageColor,
        PowerStatus.Possible => PossibleColor,
        PowerStatus.Emergency => EmergencyColor,
        _ => UnknownColor
    };

    private static GraphicsPath CreateLightningBoltPath(float size)
    {
        var path = new GraphicsPath();
        PointF[] points =
        [
            new(size * 0.58f, size * 0.06f),
            new(size * 0.20f, size * 0.54f),
            new(size * 0.48f, size * 0.54f),
            new(size * 0.38f, size * 0.94f),
            new(size * 0.80f, size * 0.44f),
            new(size * 0.52f, size * 0.44f)
        ];

        path.AddPolygon(points);
        path.CloseFigure();
        return path;
    }

    private static void DrawOfflineIndicator(Graphics g, float size)
    {
        float dotDiameter = Math.Max(5.5f, size * 0.26f);
        float margin = Math.Max(1f, size * 0.04f);
        float offset = size - dotDiameter - margin;
        var dotRect = new RectangleF(offset, offset, dotDiameter, dotDiameter);

        using var fillBrush = new SolidBrush(OfflineDotFill);
        using var borderPen = new Pen(OfflineDotBorder, Math.Max(1.4f, size * 0.06f));

        g.FillEllipse(fillBrush, dotRect);
        g.DrawEllipse(borderPen, dotRect);
    }

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyIcon(IntPtr hIcon);
}
