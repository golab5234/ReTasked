namespace ReTasked.Core.Model;

/// <summary>Coordinate space of a mouse action (the AutoHotkey CoordMode model).</summary>
public enum CoordSpace
{
    Screen,
    Window,
    Client,
}

/// <summary>Where a mouse action happened, stored in every form playback may need:
/// physical screen pixels, the monitor (id, bounds, DPI), coordinates normalised to that monitor
/// and, in Window or Client space, coordinates normalised to the target window rectangle.</summary>
public sealed record MouseTarget(
    int X,
    int Y,
    MonitorInfo Monitor,
    double Nx,
    double Ny,
    CoordSpace Space = CoordSpace.Screen,
    double? WindowNx = null,
    double? WindowNy = null)
{
    /// <summary>Builds a screen-space target; the normalised values use pixel centres so the same monitor maps back to the same pixel.</summary>
    public static MouseTarget FromScreen(int x, int y, MonitorInfo monitor)
    {
        var b = monitor.Bounds;
        return new MouseTarget(x, y, monitor, Normalise(x - b.X, b.Width), Normalise(y - b.Y, b.Height));
    }

    /// <summary>Pixel offset inside a span of the given length to a 0-1 value at the pixel centre.</summary>
    public static double Normalise(int offset, int length) => (offset + 0.5) / length;
}
