using System.ComponentModel;
using System.Windows;
using System.Windows.Data;
using System.Windows.Markup;
using SvitloBar.Resources;

namespace SvitloBar.UI.Localization;

/// <summary>
/// Reactive localization binding source that notifies all live <see cref="LocExtension"/> XAML bindings
/// whenever <see cref="UiStrings.ApplyLanguage"/> switches the active UI language.
/// </summary>
public sealed class LocalizationSource : INotifyPropertyChanged
{
    /// <summary>Shared singleton source bound by <see cref="LocExtension"/>.</summary>
    public static LocalizationSource Instance { get; } = new();

    /// <inheritdoc />
    public event PropertyChangedEventHandler? PropertyChanged;

    private LocalizationSource()
    {
        UiStrings.LanguageChanged += OnLanguageChanged;
    }

    /// <summary>Resolves the localized string for <paramref name="key"/> in the active language.</summary>
    public string this[string key] =>
        string.IsNullOrWhiteSpace(key) ? string.Empty : UiStrings.Get(key);

    private void OnLanguageChanged(object? sender, EventArgs e)
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is not null && !dispatcher.CheckAccess() &&
            !dispatcher.HasShutdownStarted && !dispatcher.HasShutdownFinished)
        {
            _ = dispatcher.BeginInvoke(RaiseAllStringsChanged);
            return;
        }

        RaiseAllStringsChanged();
    }

    private void RaiseAllStringsChanged() =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("Item[]"));
}

/// <summary>
/// XAML markup extension that resolves localized strings from <see cref="UiStrings"/> (<c>Resources/Strings.resx</c>
/// / <c>Strings.en.resx</c>) and binds reactively so open windows update immediately when the language changes.
/// </summary>
[MarkupExtensionReturnType(typeof(string))]
public sealed class LocExtension : MarkupExtension
{
    /// <summary>
    /// Resource key inside <c>Resources/Strings.resx</c>.
    /// </summary>
    [ConstructorArgument("key")]
    public string Key { get; set; }

    /// <summary>
    /// Initializes a new <see cref="LocExtension"/>.
    /// </summary>
    public LocExtension()
    {
        Key = string.Empty;
    }

    /// <summary>
    /// Initializes a new <see cref="LocExtension"/> for <paramref name="key"/>.
    /// </summary>
    /// <param name="key">Resource key in <c>Strings.resx</c>.</param>
    public LocExtension(string key)
    {
        Key = key;
    }

    /// <inheritdoc />
    public override object ProvideValue(IServiceProvider serviceProvider)
    {
        if (string.IsNullOrWhiteSpace(Key))
        {
            return string.Empty;
        }

        if (serviceProvider?.GetService(typeof(IProvideValueTarget)) is IProvideValueTarget target &&
            target.TargetProperty is DependencyProperty)
        {
            var binding = new Binding($"[{Key}]")
            {
                Source = LocalizationSource.Instance,
                Mode = BindingMode.OneWay
            };
            return binding.ProvideValue(serviceProvider);
        }

        return UiStrings.Get(Key);
    }
}
