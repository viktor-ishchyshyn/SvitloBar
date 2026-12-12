using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace SvitloBar.UI;

/// <summary>
/// Decodes the highest-resolution frame from <c>SvitloBar.ico</c> (typically 256×256) and freezes it
/// so WPF <see cref="System.Windows.Controls.Image"/> controls downscale crisply instead of upscaling
/// the 16×16 first frame of the <c>.ico</c> container.
/// </summary>
public static class AppIconLoader
{
    private static readonly Uri AppIconUri =
        new("pack://application:,,,/SvitloBar;component/Resources/Icons/SvitloBar.ico", UriKind.Absolute);

    private static readonly Lazy<ImageSource?> CachedHighResIcon = new(LoadHighestResolutionFrame);

    /// <summary>
    /// Cached highest-resolution frozen frame from <c>SvitloBar.ico</c>.
    /// </summary>
    public static ImageSource? HighResAppIcon => CachedHighResIcon.Value;

    private static ImageSource? LoadHighestResolutionFrame()
    {
        try
        {
            var decoder = BitmapDecoder.Create(
                AppIconUri,
                BitmapCreateOptions.PreservePixelFormat,
                BitmapCacheOption.OnLoad);

            BitmapFrame? bestFrame = decoder.Frames
                .OrderByDescending(frame => frame.PixelWidth)
                .ThenByDescending(frame => frame.PixelHeight)
                .FirstOrDefault();

            if (bestFrame is null)
            {
                return null;
            }

            if (bestFrame.CanFreeze)
            {
                bestFrame.Freeze();
            }

            return bestFrame;
        }
        catch
        {
            return null;
        }
    }
}
