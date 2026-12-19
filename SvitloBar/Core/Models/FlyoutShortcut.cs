namespace SvitloBar.Core.Models;

/// <summary>Only explicit multi-modifier combinations with a letter are supported.</summary>
public sealed record FlyoutShortcut
{
    public const string ControlAlt = "Ctrl + Alt";
    public const string ControlShift = "Ctrl + Shift";
    public const string ControlAltShift = "Ctrl + Alt + Shift";

    public bool Enabled { get; init; }
    public string Modifiers { get; init; } = ControlAlt;
    public string Key { get; init; } = "S";

    internal bool IsValid() =>
        Modifiers is ControlAlt or ControlShift or ControlAltShift &&
        Key is [>= 'A' and <= 'Z'];
}
