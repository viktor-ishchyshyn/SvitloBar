namespace SvitloBar.Services;

/// <summary>
/// Plays notification alert sounds (built-in default <c>.wav</c> chime or user-selected custom <c>.wav</c>/<c>.mp3</c>).
/// </summary>
public interface ISoundService : IDisposable
{
    /// <summary>
    /// Plays <paramref name="customSoundPath"/> if valid and accessible; otherwise plays the built-in default alert chime.
    /// </summary>
    /// <param name="customSoundPath">Optional path to a custom <c>.wav</c> or <c>.mp3</c> audio file.</param>
    void PlayAlert(string? customSoundPath = null);
}
