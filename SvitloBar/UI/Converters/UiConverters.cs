using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using SvitloBar.Core.Models;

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
/// Maps <see cref="PowerStatus"/> values to the Fluent dark theme accent brushes.
/// </summary>
public sealed class PowerStatusToBrushConverter : IValueConverter
{
    private static readonly SolidColorBrush PowerOnBrush = CreateFrozenBrush(74, 222, 128);    // #4ADE80
    private static readonly SolidColorBrush OutageBrush = CreateFrozenBrush(244, 63, 94);      // #F43F5E
    private static readonly SolidColorBrush PossibleBrush = CreateFrozenBrush(250, 204, 21);   // #FACC15
    private static readonly SolidColorBrush EmergencyBrush = CreateFrozenBrush(251, 146, 60);  // #FB923C
    private static readonly SolidColorBrush UnknownBrush = CreateFrozenBrush(148, 163, 184);   // #94A3B8

    /// <summary>When <c>true</c>, returns a translucent pill tint brush instead of the solid accent brush.</summary>
    public bool UseSoftTint { get; set; }

    private static readonly SolidColorBrush PowerOnTintBrush = CreateFrozenBrush(36, 74, 222, 128);
    private static readonly SolidColorBrush OutageTintBrush = CreateFrozenBrush(40, 244, 63, 94);
    private static readonly SolidColorBrush PossibleTintBrush = CreateFrozenBrush(38, 250, 204, 21);
    private static readonly SolidColorBrush EmergencyTintBrush = CreateFrozenBrush(42, 251, 146, 60);
    private static readonly SolidColorBrush UnknownTintBrush = CreateFrozenBrush(34, 148, 163, 184);

    /// <inheritdoc />
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var status = value is PowerStatus ps ? ps : PowerStatus.Unknown;

        if (UseSoftTint)
        {
            return status switch
            {
                PowerStatus.PowerOn => PowerOnTintBrush,
                PowerStatus.Outage => OutageTintBrush,
                PowerStatus.Possible => PossibleTintBrush,
                PowerStatus.Emergency => EmergencyTintBrush,
                _ => UnknownTintBrush
            };
        }

        return status switch
        {
            PowerStatus.PowerOn => PowerOnBrush,
            PowerStatus.Outage => OutageBrush,
            PowerStatus.Possible => PossibleBrush,
            PowerStatus.Emergency => EmergencyBrush,
            _ => UnknownBrush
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
