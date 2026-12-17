using System.Diagnostics;
using ReTasked.Core.Safety;
using ReTasked.Platform.Safety;

namespace ReTasked.Platform.Input;

/// <summary>Compares each hook with the parallel Raw Input receiver: keyboard Raw Input activity + keyboard hook silence (or the
/// same for the mouse) + no elevated foreground = Windows removed that hook silently, so both hooks are reinstalled on the hook thread.
/// Checked every 100 ms on its own timer.</summary>
public sealed class HookGuard : IDisposable
{
    private readonly HookThread _hooks;
    private readonly Func<(long Keyboard, long Mouse)> _lastRaw;
    private readonly Func<bool> _foregroundElevated;
    private readonly HookGuardPolicy _keyboard = new(Stopwatch.Frequency);
    private readonly HookGuardPolicy _mouse = new(Stopwatch.Frequency);
    private readonly Timer _timer;
    private int _reinstalls;

    public HookGuard(HookThread hooks, RawInputReceiver raw, SessionGuard session)
        : this(hooks, () => (raw.LastKeyboardQpc, raw.LastMouseQpc), () => SessionGuard.Read(0, session.OwnIntegrity).ForegroundElevated)
    {
    }

    internal HookGuard(HookThread hooks, Func<(long Keyboard, long Mouse)> lastRaw, Func<bool> foregroundElevated)
    {
        _hooks = hooks;
        _lastRaw = lastRaw;
        _foregroundElevated = foregroundElevated;
        _timer = new Timer(_ => Check(), null, Timeout.Infinite, Timeout.Infinite);
    }

    public int Reinstalls => Volatile.Read(ref _reinstalls);

    public void Start() => _timer.Change(100, 100);

    /// <summary>One check (internal for tests). Returns true when it reinstalled the hooks.</summary>
    internal bool Check()
    {
        var (rawKeyboard, rawMouse) = _lastRaw();
        var now = Stopwatch.GetTimestamp();
        var reinstall = false;
        if (rawKeyboard != 0 || rawMouse != 0)
        {
            var elevated = _foregroundElevated();
            reinstall = (rawKeyboard != 0 && _keyboard.ShouldReinstall(now, rawKeyboard, _hooks.LastKeyboardQpc, elevated))
                | (rawMouse != 0 && _mouse.ShouldReinstall(now, rawMouse, _hooks.LastMouseQpc, elevated));
        }

        if (!reinstall)
        {
            return false;
        }

        Interlocked.Increment(ref _reinstalls);
        return _hooks.Reinstall(TimeSpan.FromSeconds(1));
    }

    public void Dispose() => _timer.Dispose();
}
