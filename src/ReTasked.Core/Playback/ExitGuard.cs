using ReTasked.Core.Ports;

namespace ReTasked.Core.Playback;

/// <summary>Routes process exit and unhandled exceptions to the single exit path: raise the stop flag, then ReleaseAll.
/// A native crash or a kill bypasses managed handlers; this covers every managed way out.</summary>
public sealed class ExitGuard : IDisposable
{
    private readonly HeldInputSet _held;
    private readonly IInputSink _sink;
    private readonly IPhysicalKeyState _physical;
    private readonly StopFlag _stop;
    private readonly AppDomain _domain;

    private ExitGuard(AppDomain domain, HeldInputSet held, IInputSink sink, IPhysicalKeyState physical, StopFlag stop)
    {
        _domain = domain;
        _held = held;
        _sink = sink;
        _physical = physical;
        _stop = stop;
        domain.ProcessExit += OnExit;
        domain.UnhandledException += OnUnhandled;
    }

    public static ExitGuard Install(HeldInputSet held, IInputSink sink, IPhysicalKeyState physical, StopFlag stop) =>
        new(AppDomain.CurrentDomain, held, sink, physical, stop);

    /// <summary>What both handlers do; public so tests can drive it without ending the test process.</summary>
    public void ReleaseNow(string reason)
    {
        _stop.Request(StopMode.Immediately, reason);
        _held.ReleaseAll(_sink, _physical);
    }

    public void Dispose()
    {
        _domain.ProcessExit -= OnExit;
        _domain.UnhandledException -= OnUnhandled;
    }

    private void OnExit(object? sender, EventArgs e) => ReleaseNow("Program exit");

    private void OnUnhandled(object? sender, UnhandledExceptionEventArgs e) => ReleaseNow("Program error");
}
