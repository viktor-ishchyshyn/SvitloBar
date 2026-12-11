using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using SvitloBar.UI.ViewModels;

namespace SvitloBar.UI.Controls;

/// <summary>
/// Displays the active primary (or inspected) location in full detail: header with location/queue,
/// live status and timestamp, compact action controls (Refresh with safe spin animation, Pin, Settings),
/// full-width hero status/interval block, Today timeline, and conditional Tomorrow timeline.
/// </summary>
public partial class PrimaryLocationCard : UserControl
{
    /// <summary>Identifies the <see cref="Card"/> dependency property.</summary>
    public static readonly DependencyProperty CardProperty = DependencyProperty.Register(
        nameof(Card),
        typeof(LocationCardViewModel),
        typeof(PrimaryLocationCard),
        new PropertyMetadata(null));

    /// <summary>Identifies the <see cref="ReturnToPrimaryCommand"/> dependency property.</summary>
    public static readonly DependencyProperty ReturnToPrimaryCommandProperty = DependencyProperty.Register(
        nameof(ReturnToPrimaryCommand),
        typeof(ICommand),
        typeof(PrimaryLocationCard),
        new PropertyMetadata(null));

    /// <summary>Identifies the <see cref="RefreshCommand"/> dependency property.</summary>
    public static readonly DependencyProperty RefreshCommandProperty = DependencyProperty.Register(
        nameof(RefreshCommand),
        typeof(ICommand),
        typeof(PrimaryLocationCard),
        new PropertyMetadata(null));

    /// <summary>Identifies the <see cref="IsRefreshing"/> dependency property.</summary>
    public static readonly DependencyProperty IsRefreshingProperty = DependencyProperty.Register(
        nameof(IsRefreshing),
        typeof(bool),
        typeof(PrimaryLocationCard),
        new PropertyMetadata(false, OnIsRefreshingChanged));

    /// <summary>Identifies the <see cref="IsPinned"/> dependency property.</summary>
    public static readonly DependencyProperty IsPinnedProperty = DependencyProperty.Register(
        nameof(IsPinned),
        typeof(bool),
        typeof(PrimaryLocationCard),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault));

    /// <summary>Identifies the <see cref="PinTooltip"/> dependency property.</summary>
    public static readonly DependencyProperty PinTooltipProperty = DependencyProperty.Register(
        nameof(PinTooltip),
        typeof(string),
        typeof(PrimaryLocationCard),
        new PropertyMetadata(null));

    /// <summary>Identifies the <see cref="OpenSettingsCommand"/> dependency property.</summary>
    public static readonly DependencyProperty OpenSettingsCommandProperty = DependencyProperty.Register(
        nameof(OpenSettingsCommand),
        typeof(ICommand),
        typeof(PrimaryLocationCard),
        new PropertyMetadata(null));

    /// <summary>Gets or sets the active location card ViewModel.</summary>
    public LocationCardViewModel? Card
    {
        get => (LocationCardViewModel?)GetValue(CardProperty);
        set => SetValue(CardProperty, value);
    }

    /// <summary>Gets or sets the command invoked when returning from a secondary inspection to the primary profile.</summary>
    public ICommand? ReturnToPrimaryCommand
    {
        get => (ICommand?)GetValue(ReturnToPrimaryCommandProperty);
        set => SetValue(ReturnToPrimaryCommandProperty, value);
    }

    /// <summary>Gets or sets the command invoked when clicking the Refresh icon button.</summary>
    public ICommand? RefreshCommand
    {
        get => (ICommand?)GetValue(RefreshCommandProperty);
        set => SetValue(RefreshCommandProperty, value);
    }

    /// <summary>Gets or sets whether a manual refresh is currently in progress (drives the icon spin animation).</summary>
    public bool IsRefreshing
    {
        get => (bool)GetValue(IsRefreshingProperty);
        set => SetValue(IsRefreshingProperty, value);
    }

    /// <summary>Gets or sets whether the flyout is pinned open.</summary>
    public bool IsPinned
    {
        get => (bool)GetValue(IsPinnedProperty);
        set => SetValue(IsPinnedProperty, value);
    }

    /// <summary>Gets or sets the dynamic tooltip displayed on the Pin toggle button.</summary>
    public string? PinTooltip
    {
        get => (string?)GetValue(PinTooltipProperty);
        set => SetValue(PinTooltipProperty, value);
    }

    /// <summary>Gets or sets the command invoked when clicking the Settings icon button.</summary>
    public ICommand? OpenSettingsCommand
    {
        get => (ICommand?)GetValue(OpenSettingsCommandProperty);
        set => SetValue(OpenSettingsCommandProperty, value);
    }

    /// <summary>Initializes a new <see cref="PrimaryLocationCard"/>.</summary>
    public PrimaryLocationCard()
    {
        InitializeComponent();
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    private static void OnIsRefreshingChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is PrimaryLocationCard card)
        {
            card.UpdateRefreshSpinAnimation(e.NewValue is true);
        }
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        UpdateRefreshSpinAnimation(IsRefreshing);
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        UpdateRefreshSpinAnimation(isRefreshing: false);
    }

    private void UpdateRefreshSpinAnimation(bool isRefreshing)
    {
        if (RefreshIconRotate is null)
        {
            return;
        }

        if (isRefreshing)
        {
            var spin = new DoubleAnimation
            {
                From = 0.0,
                To = 360.0,
                Duration = TimeSpan.FromMilliseconds(850),
                RepeatBehavior = RepeatBehavior.Forever
            };

            RefreshIconRotate.BeginAnimation(RotateTransform.AngleProperty, spin);
        }
        else
        {
            RefreshIconRotate.BeginAnimation(RotateTransform.AngleProperty, null);
            RefreshIconRotate.Angle = 0.0;
        }
    }
}
