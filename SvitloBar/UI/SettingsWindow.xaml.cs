using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;
using SvitloBar.Hosts.Win32;
using SvitloBar.Resources;
using SvitloBar.UI.Theming;
using SvitloBar.UI.ViewModels;

namespace SvitloBar.UI;

/// <summary>
/// Windows 11 Fluent Dark Settings window for configuring location profiles, notification &amp; sound alerts,
/// Windows Registry autostart, and future Phase 5 taskbar presentation mode.
/// </summary>
public partial class SettingsWindow : Window
{
    private const double TouchpadWheelScale = 0.35;
    private const double DropDownWheelScale = 0.45;
    private const double ScrollEaseFactor = 0.28;
    private const double ScrollSnapThreshold = 0.4;

    private readonly SettingsViewModel _viewModel;
    private double _targetScrollOffset;
    private bool _isSmoothScrolling;
    private bool _bypassUnsavedPrompt;

    /// <summary>
    /// Initializes a new <see cref="SettingsWindow"/> bound to <paramref name="viewModel"/>.
    /// </summary>
    public SettingsWindow(SettingsViewModel viewModel)
    {
        ArgumentNullException.ThrowIfNull(viewModel);

        _viewModel = viewModel;
        DataContext = _viewModel;

        InitializeComponent();

        _viewModel.CloseRequested += OnCloseRequested;
        _viewModel.ShortcutRejected += OnShortcutRejected;
        if (_viewModel.ShortcutUnavailable)
        {
            Loaded += OnShortcutRejected;
        }
        PreviewKeyDown += OnSettingsPreviewKeyDown;
        LocationChanged += OnWindowLocationChanged;
        Closed += OnSettingsClosed;
    }

    /// <summary>
    /// Closes the Settings window immediately without prompting for unsaved changes (used during app shutdown).
    /// </summary>
    public void ForceClose()
    {
        _bypassUnsavedPrompt = true;
        Close();
    }

    /// <summary>
    /// Prompts the user to select a custom <c>.wav</c> or <c>.mp3</c> alert sound file.
    /// </summary>
    /// <returns>The selected file path, or <c>null</c> if canceled.</returns>
    public static string? BrowseForSoundFile(Window? owner = null)
    {
        var dialog = new OpenFileDialog
        {
            Title = UiStrings.SettingsSoundDialogTitle,
            Filter = UiStrings.SettingsSoundFileFilter,
            CheckFileExists = true,
            Multiselect = false
        };

        bool? result = owner is not null ? dialog.ShowDialog(owner) : dialog.ShowDialog();
        return result == true ? dialog.FileName : null;
    }

    /// <inheritdoc />
    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);

        bool acrylicApplied = DwmWindowHelper.TryApplyAcrylicBackdrop(this, isDarkTheme: !ThemeManager.IsLightTheme);
        if (acrylicApplied)
        {
            RootSurface.CornerRadius = new CornerRadius(0);
            RootSurface.BorderThickness = new Thickness(0);
        }
        else
        {
            RootSurface.SetResourceReference(Border.BackgroundProperty, "FlyoutFallbackSurfaceBrush");
            RootSurface.CornerRadius = new CornerRadius(8);
            RootSurface.BorderThickness = new Thickness(1);
        }
    }

    /// <inheritdoc />
    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);

        if (_bypassUnsavedPrompt)
        {
            return;
        }

        _viewModel.NormalizeWarningMinutesText();
        if (!_viewModel.HasUnsavedChanges)
        {
            return;
        }

        var dialog = new ConfirmChangesDialog(this);
        _ = dialog.ShowDialog();

        switch (dialog.Choice)
        {
            case UnsavedChangesChoice.Save:
                if (_viewModel.Save())
                {
                    _bypassUnsavedPrompt = true;
                }
                else
                {
                    e.Cancel = true;
                }
                break;

            case UnsavedChangesChoice.Discard:
                _bypassUnsavedPrompt = true;
                break;

            default:
                e.Cancel = true;
                break;
        }
    }

    internal bool HandleMouseWheelInput(int delta)
    {
        ComboBox? openCombo = GetOpenComboBox();
        if (openCombo is not null)
        {
            if (IsCursorOverDropDown(openCombo))
            {
                if (openCombo.Template?.FindName("DropDownScrollViewer", openCombo) is ScrollViewer dropDownScrollViewer &&
                    dropDownScrollViewer.ScrollableHeight > 0)
                {
                    double nextOffset = Math.Clamp(
                        dropDownScrollViewer.VerticalOffset - (delta * DropDownWheelScale),
                        0.0,
                        dropDownScrollViewer.ScrollableHeight);
                    dropDownScrollViewer.ScrollToVerticalOffset(nextOffset);
                }

                return true;
            }

            CloseOpenDropDowns();
        }

        if (SettingsScrollViewer.ScrollableHeight <= 0)
        {
            return false;
        }

        if (!_isSmoothScrolling)
        {
            _targetScrollOffset = SettingsScrollViewer.VerticalOffset;
            _isSmoothScrolling = true;
            CompositionTarget.Rendering += OnSmoothScrollRendering;
        }

        double scaledDelta = delta * TouchpadWheelScale;
        _targetScrollOffset = Math.Clamp(
            _targetScrollOffset - scaledDelta,
            0.0,
            SettingsScrollViewer.ScrollableHeight);
        return true;
    }

    private void OnSettingsPreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (HandleMouseWheelInput(e.Delta))
        {
            e.Handled = true;
        }
    }

    private void OnSettingsScrollChanged(object sender, ScrollChangedEventArgs e)
    {
        if (!ReferenceEquals(e.OriginalSource, SettingsScrollViewer))
        {
            return;
        }

        if (Math.Abs(e.VerticalChange) > 0.1 || Math.Abs(e.HorizontalChange) > 0.1)
        {
            CloseOpenDropDowns();
        }
    }

    private void OnWindowLocationChanged(object? sender, EventArgs e)
    {
        CloseOpenDropDowns();
    }

    internal void ShowUpdates() =>
        Dispatcher.InvokeAsync(() => UpdateSection.BringIntoView(), System.Windows.Threading.DispatcherPriority.Loaded);

    private void OnShortcutRejected(object? sender, EventArgs e)
    {
        Dispatcher.InvokeAsync(() =>
        {
            if (!IsVisible) return;
            ModifierComboBox.Focus();
            ShortcutWarning.BringIntoView();
        }, System.Windows.Threading.DispatcherPriority.Loaded);
    }

    private ComboBox? GetOpenComboBox()
    {
        if (RegionComboBox.IsDropDownOpen) return RegionComboBox;
        if (GroupComboBox.IsDropDownOpen) return GroupComboBox;
        if (ModifierComboBox.IsDropDownOpen) return ModifierComboBox;
        return KeyComboBox.IsDropDownOpen ? KeyComboBox : null;
    }

    private void CloseOpenDropDowns()
    {
        if (GetOpenComboBox() is { } open)
        {
            open.IsDropDownOpen = false;
        }
    }

    private static bool IsCursorOverDropDown(ComboBox comboBox)
    {
        if (comboBox.IsMouseOver)
        {
            return true;
        }

        if (comboBox.Template?.FindName("DropDownBorder", comboBox) is not FrameworkElement border)
        {
            return false;
        }

        if (border.IsMouseOver)
        {
            return true;
        }

        if (PresentationSource.FromVisual(border) is not null &&
            TaskbarInterop.TryGetCursorPos(out int cursorX, out int cursorY))
        {
            Point topLeft = border.PointToScreen(new Point(0, 0));
            Point bottomRight = border.PointToScreen(new Point(border.ActualWidth, border.ActualHeight));
            return cursorX >= topLeft.X && cursorX <= bottomRight.X &&
                   cursorY >= topLeft.Y && cursorY <= bottomRight.Y;
        }

        return false;
    }

    private void OnSmoothScrollRendering(object? sender, EventArgs e)
    {
        double current = SettingsScrollViewer.VerticalOffset;
        double remaining = _targetScrollOffset - current;

        if (Math.Abs(remaining) <= ScrollSnapThreshold)
        {
            SettingsScrollViewer.ScrollToVerticalOffset(_targetScrollOffset);
            StopSmoothScrolling();
            return;
        }

        SettingsScrollViewer.ScrollToVerticalOffset(current + (remaining * ScrollEaseFactor));
    }

    private void StopSmoothScrolling()
    {
        if (_isSmoothScrolling)
        {
            _isSmoothScrolling = false;
            CompositionTarget.Rendering -= OnSmoothScrollRendering;
        }
    }

    private void OnWarningMinutesPreviewTextInput(object sender, TextCompositionEventArgs e)
    {
        e.Handled = !IsDigitsOnly(e.Text);
    }

    private void OnWarningMinutesPasting(object sender, DataObjectPastingEventArgs e)
    {
        if (e.DataObject.GetDataPresent(DataFormats.UnicodeText) &&
            e.DataObject.GetData(DataFormats.UnicodeText) is string pasted &&
            IsDigitsOnly(pasted.Trim()))
        {
            return;
        }

        e.CancelCommand();
    }

    private void OnWarningMinutesLostFocus(object sender, RoutedEventArgs e)
    {
        _viewModel.NormalizeWarningMinutesText();
    }

    private static bool IsDigitsOnly(string? text) =>
        !string.IsNullOrEmpty(text) && text.All(char.IsAsciiDigit);

    private void OnCloseRequested(object? sender, EventArgs e)
    {
        Close();
    }

    private void OnSettingsPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            Close();
        }
    }

    private void OnSettingsClosed(object? sender, EventArgs e)
    {
        StopSmoothScrolling();
        _viewModel.CloseRequested -= OnCloseRequested;
        _viewModel.ShortcutRejected -= OnShortcutRejected;
        Loaded -= OnShortcutRejected;
        PreviewKeyDown -= OnSettingsPreviewKeyDown;
        LocationChanged -= OnWindowLocationChanged;
        Closed -= OnSettingsClosed;
        DataContext = null;
    }
}
