using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using SvitloBar.Hosts.Win32;
using SvitloBar.UI.Theming;

namespace SvitloBar.UI;

/// <summary>
/// User selection returned by <see cref="ConfirmChangesDialog"/> when closing Settings with unsaved edits.
/// </summary>
public enum UnsavedChangesChoice
{
    /// <summary>Remain in Settings without closing.</summary>
    Cancel,

    /// <summary>Save pending changes and close Settings.</summary>
    Save,

    /// <summary>Discard pending changes and close Settings.</summary>
    Discard
}

/// <summary>
/// Compact Windows 11 Fluent Dark modal dialog asking whether to save unsaved Settings changes before closing.
/// </summary>
public partial class ConfirmChangesDialog : Window
{
    /// <summary>Gets the action chosen by the user.</summary>
    public UnsavedChangesChoice Choice { get; private set; } = UnsavedChangesChoice.Cancel;

    /// <summary>Initializes a new <see cref="ConfirmChangesDialog"/> owned by <paramref name="owner"/>.</summary>
    public ConfirmChangesDialog(Window owner)
    {
        ArgumentNullException.ThrowIfNull(owner);
        Owner = owner;

        InitializeComponent();
        PreviewKeyDown += OnDialogPreviewKeyDown;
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

    private void OnSaveClick(object sender, RoutedEventArgs e)
    {
        Choice = UnsavedChangesChoice.Save;
        DialogResult = true;
    }

    private void OnDiscardClick(object sender, RoutedEventArgs e)
    {
        Choice = UnsavedChangesChoice.Discard;
        DialogResult = true;
    }

    private void OnCancelClick(object sender, RoutedEventArgs e)
    {
        Choice = UnsavedChangesChoice.Cancel;
        DialogResult = false;
    }

    private void OnDialogPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            Choice = UnsavedChangesChoice.Cancel;
            DialogResult = false;
        }
    }
}
