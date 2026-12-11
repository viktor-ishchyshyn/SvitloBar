using System.Windows;
using Microsoft.Win32;
using SvitloBar.Core.Models;
using SvitloBar.Hosts.Win32;

namespace SvitloBar.UI.Theming;

/// <summary>
/// Manages the active application theme (<see cref="AppThemeMode.System"/>, <see cref="AppThemeMode.Light"/>,
/// or <see cref="AppThemeMode.Dark"/>), swapping <c>ThemeDark.xaml</c> / <c>ThemeLight.xaml</c> live in
/// <see cref="Application.Resources"/>, synchronizing DWM Acrylic dark/light chrome on all open windows,
/// and reacting automatically to Windows theme changes when set to <see cref="AppThemeMode.System"/>.
/// </summary>
public static class ThemeManager
{
    private const string PersonalizeRegistryPath = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
    private const string AppsUseLightThemeValueName = "AppsUseLightTheme";

    private static readonly Uri DarkPaletteUri = new("/SvitloBar;component/UI/Styles/ThemeDark.xaml", UriKind.Relative);
    private static readonly Uri LightPaletteUri = new("/SvitloBar;component/UI/Styles/ThemeLight.xaml", UriKind.Relative);

    private static AppThemeMode _requestedMode = AppThemeMode.System;
    private static bool _isLightTheme;
    private static bool _isSubscribedToSystemEvents;

    /// <summary>Currently configured user theme preference.</summary>
    public static AppThemeMode RequestedMode => _requestedMode;

    /// <summary>Indicates whether the currently active resolved UI theme is Light (<c>true</c>) or Dark (<c>false</c>).</summary>
    public static bool IsLightTheme => _isLightTheme;

    /// <summary>Raised whenever the resolved Light/Dark theme changes.</summary>
    public static event EventHandler? ThemeChanged;

    /// <summary>
    /// Starts listening for Windows theme changes and applies <paramref name="mode"/> immediately.
    /// </summary>
    public static void Initialize(AppThemeMode mode)
    {
        if (!_isSubscribedToSystemEvents)
        {
            SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;
            _isSubscribedToSystemEvents = true;
        }

        ApplyTheme(mode, force: true);
    }

    /// <summary>
    /// Unsubscribes from Windows theme change notifications during application shutdown.
    /// </summary>
    public static void Shutdown()
    {
        if (_isSubscribedToSystemEvents)
        {
            SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
            _isSubscribedToSystemEvents = false;
        }
    }

    /// <summary>
    /// Applies <paramref name="mode"/> live across all WPF resources and open windows without restart.
    /// </summary>
    public static void ApplyTheme(AppThemeMode mode, bool force = false)
    {
        if (!Enum.IsDefined(mode))
        {
            mode = AppThemeMode.System;
        }

        _requestedMode = mode;
        bool resolvedLight = ResolveIsLightTheme(mode, ReadSystemAppsUseLightTheme());

        if (!force && resolvedLight == _isLightTheme)
        {
            return;
        }

        _isLightTheme = resolvedLight;
        SwapApplicationPalette(resolvedLight);
        UpdateOpenWindowsDwmChrome(!resolvedLight);
        ThemeChanged?.Invoke(null, EventArgs.Empty);
    }

    /// <summary>
    /// Pure helper resolving whether the UI should render in Light mode for a given <paramref name="mode"/>
    /// and Windows <c>AppsUseLightTheme</c> flag.
    /// </summary>
    public static bool ResolveIsLightTheme(AppThemeMode mode, bool systemAppsUseLightTheme) => mode switch
    {
        AppThemeMode.Light => true,
        AppThemeMode.Dark => false,
        _ => systemAppsUseLightTheme
    };

    /// <summary>
    /// Parses the <c>HKCU\...\Themes\Personalize\AppsUseLightTheme</c> registry value.
    /// </summary>
    public static bool ParseAppsUseLightTheme(object? registryValue) => registryValue switch
    {
        int intVal => intVal == 1,
        uint uintVal => uintVal == 1,
        long longVal => longVal == 1,
        bool boolVal => boolVal,
        _ => false
    };

    /// <summary>
    /// Reads the current Windows app light/dark preference from the Registry.
    /// </summary>
    public static bool ReadSystemAppsUseLightTheme()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(PersonalizeRegistryPath, writable: false);
            return ParseAppsUseLightTheme(key?.GetValue(AppsUseLightThemeValueName));
        }
        catch
        {
            return false;
        }
    }

    private static void OnUserPreferenceChanged(object? sender, UserPreferenceChangedEventArgs e)
    {
        if (e.Category != UserPreferenceCategory.General || _requestedMode != AppThemeMode.System)
        {
            return;
        }

        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null || dispatcher.HasShutdownStarted || dispatcher.HasShutdownFinished)
        {
            return;
        }

        _ = dispatcher.BeginInvoke(() =>
        {
            if (_requestedMode == AppThemeMode.System)
            {
                ApplyTheme(AppThemeMode.System);
            }
        });
    }

    private static void SwapApplicationPalette(bool isLight)
    {
        var app = Application.Current;
        if (app is null)
        {
            return;
        }

        Uri targetUri = isLight ? LightPaletteUri : DarkPaletteUri;
        var merged = app.Resources.MergedDictionaries;

        int existingIndex = -1;
        for (int i = 0; i < merged.Count; i++)
        {
            string? source = merged[i].Source?.OriginalString;
            if (source is not null &&
                (source.EndsWith("ThemeDark.xaml", StringComparison.OrdinalIgnoreCase) ||
                 source.EndsWith("ThemeLight.xaml", StringComparison.OrdinalIgnoreCase)))
            {
                existingIndex = i;
                break;
            }
        }

        var nextPalette = new ResourceDictionary { Source = targetUri };
        if (existingIndex >= 0)
        {
            merged[existingIndex] = nextPalette;
        }
        else
        {
            merged.Insert(0, nextPalette);
        }
    }

    private static void UpdateOpenWindowsDwmChrome(bool isDarkTheme)
    {
        var app = Application.Current;
        if (app is null)
        {
            return;
        }

        foreach (Window window in app.Windows)
        {
            try
            {
                DwmWindowHelper.ApplyImmersiveDarkMode(window, isDarkTheme);
            }
            catch
            {
                // Ignore windows without initialized HWND or already closing.
            }
        }
    }
}
