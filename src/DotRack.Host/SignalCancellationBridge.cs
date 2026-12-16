using System.Runtime.InteropServices;

namespace DotRack.Host;

/// <summary>
/// Bridges process termination signals (<c>Ctrl+C</c>, <c>SIGINT</c>, <c>SIGTERM</c>) to a
/// <see cref="CancellationToken"/> so interrupted invocations terminate cleanly with exit code <c>130</c>.
/// </summary>
public sealed class SignalCancellationBridge : IDisposable
{
    private readonly CancellationTokenSource _cts;
    private readonly List<PosixSignalRegistration> _signalRegistrations = [];
    private readonly bool _hookedConsoleCancel;
    private int _disposed;

    private SignalCancellationBridge(bool attachProcessSignals, CancellationToken externalToken)
    {
        _cts = externalToken.CanBeCanceled
            ? CancellationTokenSource.CreateLinkedTokenSource(externalToken)
            : new CancellationTokenSource();

        if (!attachProcessSignals)
        {
            return;
        }

        try
        {
            Console.CancelKeyPress += OnCancelKeyPress;
            _hookedConsoleCancel = true;
        }
        catch (PlatformNotSupportedException)
        {
            // Console signal registration not supported in this host environment.
        }

        TryRegisterPosixSignal(PosixSignal.SIGINT);
        TryRegisterPosixSignal(PosixSignal.SIGTERM);
    }

    /// <summary>
    /// Gets the cancellation token triggered when an interruption signal is received.
    /// </summary>
    public CancellationToken Token => _cts.Token;

    /// <summary>
    /// Gets a value indicating whether cancellation has been triggered by a signal or manual trigger.
    /// </summary>
    public bool IsCancellationRequested => _cts.IsCancellationRequested;

    /// <summary>
    /// Creates a bridge attached to live process signals (<c>Console.CancelKeyPress</c>, <c>SIGINT</c>, <c>SIGTERM</c>).
    /// </summary>
    public static SignalCancellationBridge CreateForProcess(CancellationToken externalToken = default)
    {
        return new SignalCancellationBridge(attachProcessSignals: true, externalToken);
    }

    /// <summary>
    /// Creates an isolated bridge that does not hook live process signals (intended for deterministic unit tests).
    /// </summary>
    internal static SignalCancellationBridge CreateIsolated(CancellationToken externalToken = default)
    {
        return new SignalCancellationBridge(attachProcessSignals: false, externalToken);
    }

    /// <summary>
    /// Manually triggers cancellation (used by tests to simulate signal arrival without signaling the test runner).
    /// </summary>
    public void TriggerCancel()
    {
        if (Volatile.Read(ref _disposed) != 0)
        {
            return;
        }

        try
        {
            _cts.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // Disposed concurrently.
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        if (_hookedConsoleCancel)
        {
            Console.CancelKeyPress -= OnCancelKeyPress;
        }

        foreach (var registration in _signalRegistrations)
        {
            registration.Dispose();
        }

        _signalRegistrations.Clear();
        _cts.Dispose();
    }

    private void TryRegisterPosixSignal(PosixSignal signal)
    {
        try
        {
            var registration = PosixSignalRegistration.Create(signal, context =>
            {
                context.Cancel = true;
                TriggerCancel();
            });
            _signalRegistrations.Add(registration);
        }
        catch (PlatformNotSupportedException)
        {
            // Signal is not supported on the current OS/runtime.
        }
        catch (ArgumentException)
        {
            // Signal is not supported on this platform.
        }
    }

    private void OnCancelKeyPress(object? sender, ConsoleCancelEventArgs args)
    {
        args.Cancel = true;
        TriggerCancel();
    }
}
