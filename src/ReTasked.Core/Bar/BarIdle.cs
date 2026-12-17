namespace ReTasked.Core.Bar;

/// <summary>OLED protection settings of the bar. Defaults: dim after 5 s, hide at a free edge after 10 s, drift 2 px once a minute.</summary>
public sealed record BarIdleSettings(bool Dim = true, int DimAfterMs = 5000, bool HideAtEdge = true, int HideAfterMs = 10_000, int DriftPeriodMs = 60_000, int DriftPixels = 2);

public enum BarLook
{
    Awake,
    Dimmed,
    Hidden,
}

/// <summary>What the bar should look like now. ClickThrough = WS_EX_TRANSPARENT|WS_EX_LAYERED for the idle states only;
/// the drift is a small, stepwise offset (changes once per period, never a running animation).</summary>
public readonly record struct BarVisual(BarLook Look, bool ClickThrough, int DriftX, int DriftY);

/// <summary>The idle state machine of the bar: awake while the cursor is over it, a menu is open or keyboard mode is on; then dimmed;
/// then hidden behind the edge it touches. The app polls the cursor at 10-20 Hz and redraws only when the result changes.</summary>
public sealed class BarIdle(BarIdleSettings settings, long nowMs)
{
    private static readonly (int X, int Y)[] Ring = [(0, 0), (1, 0), (2, 0), (2, 1), (2, 2), (1, 2), (0, 2), (0, 1)];
    private long _lastActivity = nowMs;

    public BarIdleSettings Settings { get; set; } = settings;

    /// <summary>A button press, a state change or a hotkey: restarts the idle time.</summary>
    public void Activity(long nowMs) => _lastActivity = nowMs;

    /// <param name="canHide">The bar touches an outer edge (<see cref="BarPlacement.HideEdge"/> is not None).</param>
    /// <param name="hold">Keyboard mode is on or a menu or the Advanced panel is open: stay awake.</param>
    public BarVisual Update(long nowMs, bool cursorInside, bool canHide, bool hold = false)
    {
        if (cursorInside || hold)
        {
            _lastActivity = nowMs;
            return new BarVisual(BarLook.Awake, false, 0, 0);
        }

        var s = Settings;
        var idle = nowMs - _lastActivity;
        if (s.HideAtEdge && canHide && idle >= s.HideAfterMs)
        {
            return new BarVisual(BarLook.Hidden, true, 0, 0);
        }

        if (s.Dim && idle >= s.DimAfterMs)
        {
            var step = s.DriftPeriodMs > 0 ? (int)((idle - s.DimAfterMs) / s.DriftPeriodMs % Ring.Length) : 0;
            var (rx, ry) = Ring[step];
            return new BarVisual(BarLook.Dimmed, true, rx * s.DriftPixels / 2, ry * s.DriftPixels / 2);
        }

        return new BarVisual(BarLook.Awake, false, 0, 0);
    }
}
