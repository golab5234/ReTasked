using ReTasked.Core.Model;

namespace ReTasked.Core.Bar;

/// <param name="Point">Fixed point in screen pixels, or null = click where the cursor is.</param>
/// <param name="Clicks">1 = single, 2 = double, 3 = triple click per burst.</param>
/// <param name="IntervalMs">Time from one burst to the next.</param>
/// <param name="Count">Number of bursts; 0 = until stopped.</param>
public sealed record AutoClickOptions(PixelPoint? Point, MouseButton Button, int Clicks, int IntervalMs, int Count);

/// <summary>The autoclicker builds an ordinary one-burst macro played through the same engine (same stop layers, same ReleaseAll)
/// with Loops = Count. The burst ends with a pad action at the interval: a move to the same point, or a zero relative move when
/// clicking at the cursor (relative mode presses buttons where the cursor is and never moves it absolutely).</summary>
public static class AutoClicker
{
    public const int HoldMs = 20;
    public const int GapMs = 60;

    public static (Macro Macro, int Loops) Build(AutoClickOptions options, MonitorInfo monitor)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(monitor);
        ArgumentOutOfRangeException.ThrowIfLessThan(options.Clicks, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(options.Clicks, 3);
        ArgumentOutOfRangeException.ThrowIfLessThan(options.IntervalMs, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(options.Count, 0);

        var target = options.Point is { } p ? MouseTarget.FromScreen(p.X, p.Y, monitor) : MouseTarget.FromScreen(monitor.Bounds.X, monitor.Bounds.Y, monitor);
        var macro = new Macro { Name = "Autoclicker" };
        long end = 0;
        for (var i = 0; i < options.Clicks; i++)
        {
            long down = i * GapMs * 1000L;
            end = down + (HoldMs * 1000L);
            macro.Actions.Add(new MouseButtonAction(down, options.Button, true, target));
            macro.Actions.Add(new MouseButtonAction(end, options.Button, false, target));
        }

        var pad = Math.Max(options.IntervalMs * 1000L, end + 1000);
        macro.Actions.Add(options.Point is null ? new MouseDeltaAction(pad, 0, 0) : new MouseMoveAction(pad, target));
        return (macro, options.Count);
    }
}
