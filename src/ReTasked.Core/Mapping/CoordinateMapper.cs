using ReTasked.Core.Model;

namespace ReTasked.Core.Mapping;

/// <summary>Maps a recorded mouse position to the current screen layout.
/// Window/Client space with a current window rectangle: relative to that rectangle.
/// Otherwise the recorded monitor (by id) or, when it is gone, the primary monitor:
/// same bounds -> the same physical pixel; other bounds (resolution, mode, position) -> the same relative position.</summary>
public static class CoordinateMapper
{
    public static PixelPoint Map(MouseTarget recorded, MonitorLayout current, PixelRect? currentWindowRect = null)
    {
        ArgumentNullException.ThrowIfNull(recorded);
        ArgumentNullException.ThrowIfNull(current);

        if (recorded.Space != CoordSpace.Screen && currentWindowRect is { } w && recorded.WindowNx is { } wnx && recorded.WindowNy is { } wny)
        {
            return new PixelPoint(Scale(wnx, w.X, w.Width), Scale(wny, w.Y, w.Height));
        }

        var monitor = current.Find(recorded.Monitor.Id) ?? current.Primary;
        if (monitor.Bounds == recorded.Monitor.Bounds)
        {
            return new PixelPoint(recorded.X, recorded.Y);
        }

        var b = monitor.Bounds;
        return new PixelPoint(Scale(recorded.Nx, b.X, b.Width), Scale(recorded.Ny, b.Y, b.Height));
    }

    /// <summary>A target recorded in the client area of a window (client rectangle in physical screen pixels).</summary>
    public static MouseTarget InClient(int x, int y, MonitorInfo monitor, PixelRect clientRect)
    {
        ArgumentNullException.ThrowIfNull(monitor);
        return MouseTarget.FromScreen(x, y, monitor) with
        {
            Space = CoordSpace.Client,
            WindowNx = MouseTarget.Normalise(x - clientRect.X, clientRect.Width),
            WindowNy = MouseTarget.Normalise(y - clientRect.Y, clientRect.Height),
        };
    }

    private static int Scale(double normalised, int origin, int length) =>
        origin + (int)Math.Clamp(Math.Floor(normalised * length), 0, length - 1);
}
