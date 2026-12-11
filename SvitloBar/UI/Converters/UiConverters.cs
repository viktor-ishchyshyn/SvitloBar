using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using SvitloBar.Core.Models;
using SvitloBar.UI.Theming;

namespace SvitloBar.UI.Converters;

/// <summary>
/// Converts a boolean to <see cref="Visibility"/> with optional inversion.
/// </summary>
public sealed class BoolToVisibilityConverter : IValueConverter
{
    /// <summary>When <c>true</c>, converts <c>true</c> to <see cref="Visibility.Collapsed"/> and <c>false</c> to <see cref="Visibility.Visible"/>.</summary>
    public bool Invert { get; set; }

    /// <inheritdoc />
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        bool flag = value is bool b && b;
        if (Invert)
        {
            flag = !flag;
        }

        return flag ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <inheritdoc />
    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        bool visible = value is Visibility v && v == Visibility.Visible;
        return Invert ? !visible : visible;
    }
}

/// <summary>
/// Converts a non-empty string to <see cref="Visibility.Visible"/> and empty/null to <see cref="Visibility.Collapsed"/>.
/// </summary>
public sealed class StringNotEmptyToVisibilityConverter : IValueConverter
{
    /// <inheritdoc />
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        return value is string text && !string.IsNullOrWhiteSpace(text)
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    /// <inheritdoc />
    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        Binding.DoNothing;
}

/// <summary>
/// Maps <see cref="PowerStatus"/> values to theme-aware Fluent accent brushes with high contrast
/// on both Dark and Light Acrylic surfaces.
/// </summary>
public sealed class PowerStatusToBrushConverter : IValueConverter
{
    private static readonly SolidColorBrush DarkPowerOnBrush = CreateFrozenBrush(74, 222, 128);    // #4ADE80
    private static readonly SolidColorBrush DarkOutageBrush = CreateFrozenBrush(244, 63, 94);      // #F43F5E
    private static readonly SolidColorBrush DarkPossibleBrush = CreateFrozenBrush(250, 204, 21);   // #FACC15
    private static readonly SolidColorBrush DarkEmergencyBrush = CreateFrozenBrush(251, 146, 60);  // #FB923C
    private static readonly SolidColorBrush DarkUnknownBrush = CreateFrozenBrush(148, 163, 184);   // #94A3B8

    private static readonly SolidColorBrush LightPowerOnBrush = CreateFrozenBrush(22, 163, 74);    // #16A34A
    private static readonly SolidColorBrush LightOutageBrush = CreateFrozenBrush(225, 29, 72);     // #E11D48
    private static readonly SolidColorBrush LightPossibleBrush = CreateFrozenBrush(202, 138, 4);   // #CA8A04
    private static readonly SolidColorBrush LightEmergencyBrush = CreateFrozenBrush(234, 88, 12);  // #EA580C
    private static readonly SolidColorBrush LightUnknownBrush = CreateFrozenBrush(100, 116, 139);  // #64748B

    /// <summary>When <c>true</c>, returns a translucent pill tint brush instead of the solid accent brush.</summary>
    public bool UseSoftTint { get; set; }

    private static readonly SolidColorBrush DarkPowerOnTintBrush = CreateFrozenBrush(36, 74, 222, 128);
    private static readonly SolidColorBrush DarkOutageTintBrush = CreateFrozenBrush(40, 244, 63, 94);
    private static readonly SolidColorBrush DarkPossibleTintBrush = CreateFrozenBrush(38, 250, 204, 21);
    private static readonly SolidColorBrush DarkEmergencyTintBrush = CreateFrozenBrush(42, 251, 146, 60);
    private static readonly SolidColorBrush DarkUnknownTintBrush = CreateFrozenBrush(34, 148, 163, 184);

    private static readonly SolidColorBrush LightPowerOnTintBrush = CreateFrozenBrush(28, 22, 163, 74);
    private static readonly SolidColorBrush LightOutageTintBrush = CreateFrozenBrush(28, 225, 29, 72);
    private static readonly SolidColorBrush LightPossibleTintBrush = CreateFrozenBrush(30, 202, 138, 4);
    private static readonly SolidColorBrush LightEmergencyTintBrush = CreateFrozenBrush(30, 234, 88, 12);
    private static readonly SolidColorBrush LightUnknownTintBrush = CreateFrozenBrush(24, 100, 116, 139);

    /// <inheritdoc />
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var status = value is PowerStatus ps ? ps : PowerStatus.Unknown;
        bool isLight = ThemeManager.IsLightTheme;

        if (UseSoftTint)
        {
            return (status, isLight) switch
            {
                (PowerStatus.PowerOn, true) => LightPowerOnTintBrush,
                (PowerStatus.Outage, true) => LightOutageTintBrush,
                (PowerStatus.Possible, true) => LightPossibleTintBrush,
                (PowerStatus.Emergency, true) => LightEmergencyTintBrush,
                (_, true) => LightUnknownTintBrush,
                (PowerStatus.PowerOn, false) => DarkPowerOnTintBrush,
                (PowerStatus.Outage, false) => DarkOutageTintBrush,
                (PowerStatus.Possible, false) => DarkPossibleTintBrush,
                (PowerStatus.Emergency, false) => DarkEmergencyTintBrush,
                _ => DarkUnknownTintBrush
            };
        }

        return (status, isLight) switch
        {
            (PowerStatus.PowerOn, true) => LightPowerOnBrush,
            (PowerStatus.Outage, true) => LightOutageBrush,
            (PowerStatus.Possible, true) => LightPossibleBrush,
            (PowerStatus.Emergency, true) => LightEmergencyBrush,
            (_, true) => LightUnknownBrush,
            (PowerStatus.PowerOn, false) => DarkPowerOnBrush,
            (PowerStatus.Outage, false) => DarkOutageBrush,
            (PowerStatus.Possible, false) => DarkPossibleBrush,
            (PowerStatus.Emergency, false) => DarkEmergencyBrush,
            _ => DarkUnknownBrush
        };
    }

    /// <inheritdoc />
    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        Binding.DoNothing;

    private static SolidColorBrush CreateFrozenBrush(byte r, byte g, byte b) =>
        CreateFrozenBrush(255, r, g, b);

    private static SolidColorBrush CreateFrozenBrush(byte a, byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromArgb(a, r, g, b));
        brush.Freeze();
        return brush;
    }
}

/// <summary>
/// Maps <see cref="SlotState"/> values to timeline segment brushes.
/// </summary>
public sealed class SlotStateToBrushConverter : IValueConverter
{
    private static readonly SolidColorBrush PowerOnBrush = CreateFrozenBrush(74, 222, 128);    // #4ADE80
    private static readonly SolidColorBrush OutageBrush = CreateFrozenBrush(244, 63, 94);      // #F43F5E
    private static readonly SolidColorBrush PossibleBrush = CreateFrozenBrush(250, 204, 21);   // #FACC15
    private static readonly SolidColorBrush UnknownBrush = CreateFrozenBrush(148, 163, 184);   // #94A3B8

    /// <inheritdoc />
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var state = value is SlotState s ? s : SlotState.Unknown;
        return state switch
        {
            SlotState.PowerOn => PowerOnBrush,
            SlotState.Outage => OutageBrush,
            SlotState.Possible => PossibleBrush,
            _ => UnknownBrush
        };
    }

    /// <inheritdoc />
    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        Binding.DoNothing;

    private static SolidColorBrush CreateFrozenBrush(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }
}
