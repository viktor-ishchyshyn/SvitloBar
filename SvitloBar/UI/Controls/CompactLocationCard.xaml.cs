using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using SvitloBar.UI.ViewModels;

namespace SvitloBar.UI.Controls;

/// <summary>
/// Compact clickable single-row card for secondary saved locations showing status dot,
/// location + subgroup, next event time, and a 4px mini-timeline.
/// </summary>
public partial class CompactLocationCard : UserControl
{
    /// <summary>Identifies the <see cref="Card"/> dependency property.</summary>
    public static readonly DependencyProperty CardProperty = DependencyProperty.Register(
        nameof(Card),
        typeof(LocationCardViewModel),
        typeof(CompactLocationCard),
        new PropertyMetadata(null));

    /// <summary>Identifies the <see cref="SelectCommand"/> dependency property.</summary>
    public static readonly DependencyProperty SelectCommandProperty = DependencyProperty.Register(
        nameof(SelectCommand),
        typeof(ICommand),
        typeof(CompactLocationCard),
        new PropertyMetadata(null));

    /// <summary>Gets or sets the secondary location card ViewModel.</summary>
    public LocationCardViewModel? Card
    {
        get => (LocationCardViewModel?)GetValue(CardProperty);
        set => SetValue(CardProperty, value);
    }

    /// <summary>Gets or sets the command invoked when the user clicks this card to inspect it.</summary>
    public ICommand? SelectCommand
    {
        get => (ICommand?)GetValue(SelectCommandProperty);
        set => SetValue(SelectCommandProperty, value);
    }

    /// <summary>Initializes a new <see cref="CompactLocationCard"/>.</summary>
    public CompactLocationCard()
    {
        InitializeComponent();
    }
}
