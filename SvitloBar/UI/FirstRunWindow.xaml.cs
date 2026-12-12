using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using SvitloBar.Hosts.Win32;
using SvitloBar.UI.Theming;
using SvitloBar.UI.ViewModels;

namespace SvitloBar.UI;

/// <summary>
/// Compact Windows 11 Fluent onboarding window shown once on initial launch when no prior settings file exists.
/// </summary>
public partial class FirstRunWindow : Window
{
    private readonly FirstRunViewModel _viewModel;
    private bool _bypassDismissOnClose;

    /// <summary>
    /// Initializes a new <see cref="FirstRunWindow"/> bound to <paramref name="viewModel"/>.
    /// </summary>
    public FirstRunWindow(FirstRunViewModel viewModel)
    {
        ArgumentNullException.ThrowIfNull(viewModel);

        _viewModel = viewModel;
        DataContext = _viewModel;

        InitializeComponent();

        _viewModel.CloseRequested += OnCloseRequested;
        PreviewKeyDown += OnPreviewKeyDown;
        Closed += OnWindowClosed;
    }

    /// <summary>
    /// Closes the window immediately during application shutdown without applying fallback settings.
    /// </summary>
    public void ForceClose()
    {
        _bypassDismissOnClose = true;
        Close();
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

        if (!_bypassDismissOnClose && !_viewModel.IsCompleted)
        {
            _viewModel.DismissWithDefaults();
        }
    }

    private void OnCloseRequested(object? sender, EventArgs e)
    {
        Close();
    }

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            Close();
        }
    }

    private void OnWindowClosed(object? sender, EventArgs e)
    {
        _viewModel.CloseRequested -= OnCloseRequested;
        PreviewKeyDown -= OnPreviewKeyDown;
        Closed -= OnWindowClosed;
        DataContext = null;
    }
}
