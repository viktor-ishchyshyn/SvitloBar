using System.Windows.Markup;
using SvitloBar.Resources;

namespace SvitloBar.UI.Localization;

/// <summary>
/// XAML markup extension that resolves localized strings from <see cref="UiStrings"/> (<c>Resources/Strings.resx</c>).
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
        return string.IsNullOrWhiteSpace(Key) ? string.Empty : UiStrings.Get(Key);
    }
}
