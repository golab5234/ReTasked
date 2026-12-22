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
    /// <summary>Set for a position inside a window. X and Y are then its offsets, NOT a place on the screen, and only
    /// <see cref="Mapping.WindowMapper"/> can turn them into one.</summary>
    public WindowPoint? InWindow { get; init; }

    public static MouseTarget ForWindow(WindowPoint point)
    {
        ArgumentNullException.ThrowIfNull(point);
        var w = point.Window;
        return new MouseTarget(point.X, point.Y, new MonitorInfo("window", new PixelRect(0, 0, w.Width, w.Height), w.Dpi, false), 0, 0, CoordSpace.Client) { InWindow = point };
    }

    /// <summary>Builds a screen-space target; the normalised values use pixel centres so the same monitor maps back to the same pixel.</summary>
    public static MouseTarget FromScreen(int x, int y, MonitorInfo monitor)
    {
        var b = monitor.Bounds;
        return new MouseTarget(x, y, monitor, Normalise(x - b.X, b.Width), Normalise(y - b.Y, b.Height));
    }

    /// <summary>Pixel offset inside a span of the given length to a 0-1 value at the pixel centre.</summary>
    public static double Normalise(int offset, int length) => (offset + 0.5) / length;
}
