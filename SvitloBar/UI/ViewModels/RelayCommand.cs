using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;

namespace SvitloBar.UI.ViewModels;

/// <summary>
/// Lightweight synchronous <see cref="ICommand"/> implementation with UI-dispatcher-safe <see cref="CanExecuteChanged"/>.
/// </summary>
public sealed class RelayCommand : ICommand
{
    private readonly Action<object?> _execute;
    private readonly Func<object?, bool>? _canExecute;

    /// <summary>Initializes a parameterless <see cref="RelayCommand"/>.</summary>
    public RelayCommand(Action execute, Func<bool>? canExecute = null)
        : this(_ => execute(), canExecute is null ? null : _ => canExecute())
    {
        ArgumentNullException.ThrowIfNull(execute);
    }

    /// <summary>Initializes a parameterized <see cref="RelayCommand"/>.</summary>
    public RelayCommand(Action<object?> execute, Func<object?, bool>? canExecute = null)
    {
        ArgumentNullException.ThrowIfNull(execute);
        _execute = execute;
        _canExecute = canExecute;
    }

    /// <inheritdoc />
    public event EventHandler? CanExecuteChanged;

    /// <inheritdoc />
    public bool CanExecute(object? parameter) => _canExecute?.Invoke(parameter) ?? true;

    /// <inheritdoc />
    public void Execute(object? parameter) => _execute(parameter);

    /// <summary>Notifies WPF bindings on the UI thread to re-query <see cref="CanExecute"/>.</summary>
    public void RaiseCanExecuteChanged() => UiDispatcherHelper.InvokeIfNeeded(() => CanExecuteChanged?.Invoke(this, EventArgs.Empty));
}

/// <summary>
/// Lightweight asynchronous <see cref="ICommand"/> with built-in re-entrancy protection,
/// UI <see cref="SynchronizationContext"/> preservation, and safe exception handling for <see cref="ICommand.Execute"/>.
/// </summary>
public sealed class AsyncRelayCommand : ICommand
{
    private readonly Func<Task> _executeAsync;
    private readonly Func<bool>? _canExecute;
    private readonly Action<Exception>? _onException;
    private bool _isExecuting;

    /// <summary>Initializes a new <see cref="AsyncRelayCommand"/>.</summary>
    public AsyncRelayCommand(
        Func<Task> executeAsync,
        Func<bool>? canExecute = null,
        Action<Exception>? onException = null)
    {
        ArgumentNullException.ThrowIfNull(executeAsync);
        _executeAsync = executeAsync;
        _canExecute = canExecute;
        _onException = onException;
    }

    /// <inheritdoc />
    public event EventHandler? CanExecuteChanged;

    /// <summary>Indicates whether the command is currently running.</summary>
    public bool IsExecuting => _isExecuting;

    /// <inheritdoc />
    public bool CanExecute(object? parameter) => !_isExecuting && (_canExecute?.Invoke() ?? true);

    /// <inheritdoc />
    public async void Execute(object? parameter)
    {
        try
        {
            await ExecuteAsync();
        }
        catch (OperationCanceledException)
        {
            // Ignore cancellation (e.g. during application shutdown).
        }
        catch (Exception ex)
        {
            // Never allow an unhandled exception to escape async void ICommand.Execute and terminate the app.
            _onException?.Invoke(ex);
        }
    }

    /// <summary>Executes the asynchronous command directly (useful in unit tests).</summary>
    public async Task ExecuteAsync()
    {
        if (!CanExecute(null))
        {
            return;
        }

        _isExecuting = true;
        RaiseCanExecuteChanged();

        try
        {
            // Preserve the caller's SynchronizationContext (WPF UI thread) so finally updates CanExecuteChanged safely.
            await _executeAsync();
        }
        finally
        {
            _isExecuting = false;
            RaiseCanExecuteChanged();
        }
    }

    /// <summary>Notifies WPF bindings on the UI thread to re-query <see cref="CanExecute"/>.</summary>
    public void RaiseCanExecuteChanged() => UiDispatcherHelper.InvokeIfNeeded(() => CanExecuteChanged?.Invoke(this, EventArgs.Empty));
}

internal static class UiDispatcherHelper
{
    public static void InvokeIfNeeded(Action action)
    {
        if (SynchronizationContext.Current is DispatcherSynchronizationContext)
        {
            action();
            return;
        }

        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null || dispatcher.CheckAccess())
        {
            action();
            return;
        }

        if (dispatcher.HasShutdownStarted || dispatcher.HasShutdownFinished)
        {
            return;
        }

        _ = dispatcher.InvokeAsync(action);
    }
}
