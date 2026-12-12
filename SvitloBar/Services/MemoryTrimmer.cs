using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Threading;

namespace SvitloBar.Services;

/// <summary>
/// Performs one-shot idle memory collection and working-set trimming after all WPF UI windows
/// are closed or hidden, reducing steady-state background RAM without periodic GC pauses.
/// </summary>
public sealed class MemoryTrimmer : IDisposable
{
    private static readonly TimeSpan DefaultIdleDelay = TimeSpan.FromSeconds(2);

    private static readonly object TrimGate = new();
    private static long? _lastTrim;
    private readonly Dispatcher _dispatcher;
    private readonly Func<bool> _canTrimNow;
    private DispatcherTimer? _trimTimer;
    private bool _disposed;

    /// <summary>
    /// Initializes a new <see cref="MemoryTrimmer"/> bound to the UI <paramref name="dispatcher"/>.
    /// </summary>
    /// <param name="dispatcher">UI dispatcher used to coalesce delayed trim requests.</param>
    /// <param name="canTrimNow">Callback returning <c>true</c> only when no WPF window is currently visible.</param>
    public MemoryTrimmer(Dispatcher dispatcher, Func<bool> canTrimNow)
    {
        ArgumentNullException.ThrowIfNull(dispatcher);
        ArgumentNullException.ThrowIfNull(canTrimNow);

        _dispatcher = dispatcher;
        _canTrimNow = canTrimNow;
    }

    /// <summary>
    /// Schedules a single delayed memory collection + working-set trim, replacing any previous pending schedule.
    /// </summary>
    /// <param name="delay">Optional delay before trimming (defaults to 2 seconds).</param>
    public void ScheduleIdleTrim(TimeSpan? delay = null)
    {
        if (_disposed)
        {
            return;
        }

        if (!_dispatcher.CheckAccess())
        {
            _ = _dispatcher.BeginInvoke(() => ScheduleIdleTrim(delay));
            return;
        }

        TimeSpan effectiveDelay = delay ?? DefaultIdleDelay;
        if (effectiveDelay <= TimeSpan.Zero)
        {
            effectiveDelay = TimeSpan.FromMilliseconds(250);
        }

        if (_trimTimer is null)
        {
            _trimTimer = new DispatcherTimer(DispatcherPriority.ApplicationIdle, _dispatcher);
            _trimTimer.Tick += OnTrimTimerTick;
        }

        _trimTimer.Stop();
        _trimTimer.Interval = effectiveDelay;
        _trimTimer.Start();
    }

    /// <summary>
    /// Cancels any pending idle trim (call whenever a WPF window opens or becomes visible).
    /// </summary>
    public void CancelScheduledTrim()
    {
        if (_disposed || _trimTimer is null)
        {
            return;
        }

        if (!_dispatcher.CheckAccess())
        {
            _ = _dispatcher.BeginInvoke(CancelScheduledTrim);
            return;
        }

        _trimTimer.Stop();
    }

    /// <summary>
    /// Executes an immediate managed GC collection and Win32 working-set trim on the current process.
    /// </summary>
    public static void TrimNow()
    {
        lock (TrimGate)
        {
            if (_lastTrim is long previous && Stopwatch.GetElapsedTime(previous) < TimeSpan.FromSeconds(60))
            {
                return;
            }

            _lastTrim = Stopwatch.GetTimestamp();
        }

        try
        {
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Optimized, blocking: false, compacting: false);

            using Process currentProcess = Process.GetCurrentProcess();
            IntPtr handle = currentProcess.Handle;
            if (handle != IntPtr.Zero)
            {
                _ = SetProcessWorkingSetSize(handle, new IntPtr(-1), new IntPtr(-1));
            }
        }
        catch
        {
            // Never let opportunistic memory trimming disrupt background operation.
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;

        if (_trimTimer is not null)
        {
            _trimTimer.Stop();
            _trimTimer.Tick -= OnTrimTimerTick;
            _trimTimer = null;
        }
    }

    private void OnTrimTimerTick(object? sender, EventArgs e)
    {
        _trimTimer?.Stop();

        if (_disposed || !_canTrimNow())
        {
            return;
        }

        // Run collection on a background thread pool worker so UI input stays responsive.
        _ = Task.Run(TrimNow);
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetProcessWorkingSetSize(IntPtr hProcess, IntPtr dwMinimumWorkingSetSize, IntPtr dwMaximumWorkingSetSize);
}
