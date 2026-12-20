using ReTasked.Core.Model;
using ReTasked.Core.Playback;
using ReTasked.Core.Safety;
using ReTasked.Platform.Native;

namespace ReTasked.Platform.Safety;

/// <summary>Stop layers that depend on neither the hooks, the playback thread nor the UI thread: a key-state poller for the
/// emergency-stop key, the mouse-into-a-corner failsafe (switchable) and the UI-thread watchdog, polled at 100 Hz on their own
/// thread (effective rate at least 64 Hz with the default timer resolution). The session guard is refreshed here too, so the playback
/// thread only reads a cached value.</summary>
public sealed class SafetyPoller : IDisposable
{
    private readonly Func<(int X, int Y)?> _cursor;
    private readonly Func<int, bool> _keyDown;
    private readonly UiWatchdogPolicy _watchdog = new(System.Diagnostics.Stopwatch.Frequency);
    private readonly Thread _thread;
    private volatile bool _stopping;
    private volatile StopFlag? _armed;
    private long _uiHeartbeat;

    public SafetyPoller(Func<(int X, int Y)?>? cursor = null, Func<int, bool>? keyDown = null)
    {
        _cursor = cursor ?? Cursor;
        _keyDown = keyDown ?? (vk => (User32.GetAsyncKeyState(vk) & 0x8000) != 0);
        _thread = new Thread(Run) { IsBackground = true, Name = "ReTasked safety poller", Priority = ThreadPriority.AboveNormal };
    }

    /// <summary>Virtual key of the emergency stop; 0 = keyboard stop disabled.</summary>
    public int StopVk { get; set; } = Hotkey.VkF12;

    public bool CornerEnabled { get; set; } = true;

    /// <summary>Monitor rectangles for the corner rule.</summary>
    public IReadOnlyList<PixelRect> Monitors { get; set; } = [];

    /// <summary>Refreshed on every tick while armed.</summary>
    public SessionGuard? Session { get; set; }

    /// <summary>When set, the UI thread is expected to call <see cref="Heartbeat"/>; a silence over 5 s during playback stops it.</summary>
    public bool WatchUi { get; set; }

    public int Ticks { get; private set; }

    /// <summary>True when the cursor stands where playback put it and nobody moved the mouse since: the corner rule is for a person.</summary>
    public Func<int, int, bool>? CursorOwnedByPlayback { get; set; }

    /// <summary>Called about every half second during playback to read the monitor layout again (unplugged monitor, new resolution).</summary>
    public Action? RefreshLayout { get; set; }

    private int _armedTicks;

    /// <summary>QPC of the last UI heartbeat (internal for tests).</summary>
    internal long LastUiHeartbeat { get => Interlocked.Read(ref _uiHeartbeat); set => Interlocked.Exchange(ref _uiHeartbeat, value); }

    public void Start() => _thread.Start();

    /// <summary>Playback started: from now on the layers raise this stop flag.</summary>
    public void Arm(StopFlag stop)
    {
        Heartbeat();
        _armed = stop;
    }

    public void Disarm() => _armed = null;

    /// <summary>Called by the UI thread (through its dispatcher) to prove it is alive.</summary>
    public void Heartbeat() => Interlocked.Exchange(ref _uiHeartbeat, System.Diagnostics.Stopwatch.GetTimestamp());

    public void Dispose()
    {
        _stopping = true;
        if (_thread.IsAlive)
        {
            _thread.Join(TimeSpan.FromSeconds(1));
        }
    }

    /// <summary>One poll (internal for tests).</summary>
    internal void Tick()
    {
        Ticks++;
        if (_armed is not { } stop)
        {
            return;
        }

        Session?.Refresh();
        if (++_armedTicks % 50 == 0)
        {
            RefreshLayout?.Invoke();
        }

        if (StopVk != 0 && _keyDown(StopVk))
        {
            stop.Request(StopMode.Immediately, "Emergency stop key");
        }
        else if (CornerEnabled && _cursor() is { } c && CornerRule.InCorner(c.X, c.Y, Monitors) && CursorOwnedByPlayback?.Invoke(c.X, c.Y) != true)
        {
            stop.Request(StopMode.Immediately, "Mouse in a screen corner");
        }
        else if (WatchUi && _watchdog.IsHung(System.Diagnostics.Stopwatch.GetTimestamp(), Interlocked.Read(ref _uiHeartbeat)))
        {
            stop.Request(StopMode.Immediately, "The window stopped responding");
        }
    }

    private static (int X, int Y)? Cursor() => User32.GetCursorPos(out var p) ? (p.X, p.Y) : null;

    private void Run()
    {
        while (!_stopping)
        {
            try
            {
                Tick();
            }
            catch (Exception)
            {
                // The poller never dies: a failing probe is retried on the next tick.
            }

            Thread.Sleep(10);
        }
    }
}
