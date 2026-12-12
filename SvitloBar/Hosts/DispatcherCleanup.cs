using System.Windows.Threading;

namespace SvitloBar.Hosts;

/// <summary>Releases thread-affine resources once, before their dispatcher stops pumping messages.</summary>
internal sealed class DispatcherCleanup : IDisposable
{
    private readonly Dispatcher _owner;
    private volatile Action? _release;

    public DispatcherCleanup(Dispatcher owner, Action release)
    {
        owner.VerifyAccess();
        if (owner.HasShutdownStarted || owner.HasShutdownFinished)
        {
            throw new InvalidOperationException("Cannot create UI resources during dispatcher shutdown.");
        }

        _owner = owner;
        _release = release;
        owner.ShutdownStarted += OnShutdownStarted;
    }

    private void OnShutdownStarted(object? sender, EventArgs e) => Dispose();

    public void Dispose()
    {
        if (_release is not { } release)
        {
            return;
        }

        if (_owner.CheckAccess())
        {
            _release = null;
            _owner.ShutdownStarted -= OnShutdownStarted;
            release();
            return;
        }

        // ShutdownStarted owns cleanup if shutdown wins the race with Invoke.
        if (_owner.HasShutdownStarted || _owner.HasShutdownFinished)
        {
            return;
        }

        try
        {
            _owner.Invoke(Dispose);
        }
        catch (OperationCanceledException) when (_owner.HasShutdownStarted || _owner.HasShutdownFinished)
        {
            // Dispatcher aborted the queued call during shutdown.
        }
    }
}
