using SvitloBar.Core.Scheduling;

namespace SvitloBar.Tests.TestHelpers;

/// <summary>
/// Deterministic clock for unit tests.
/// </summary>
internal sealed class FakeClock : IClock
{
    public FakeClock(DateTimeOffset utcNow)
    {
        UtcNow = utcNow;
    }

    public DateTimeOffset UtcNow { get; set; }

    /// <summary>
    /// Creates a UTC <see cref="DateTimeOffset"/> corresponding to the specified Kyiv local wall-clock time.
    /// </summary>
    public static DateTimeOffset FromKyivLocal(int year, int month, int day, int hour, int minute, int second = 0)
    {
        var kyivLocal = new DateTime(year, month, day, hour, minute, second, DateTimeKind.Unspecified);
        var offset = KyivTimeProvider.KyivTimeZone.GetUtcOffset(kyivLocal);
        return new DateTimeOffset(kyivLocal, offset).ToUniversalTime();
    }
}
