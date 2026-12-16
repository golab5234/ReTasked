namespace ReTasked.Core.Model;

/// <summary>A point in physical (per-monitor-aware) screen pixels.</summary>
public readonly record struct PixelPoint(int X, int Y);

/// <summary>A rectangle in physical screen pixels; Width and Height are positive.</summary>
public readonly record struct PixelRect(int X, int Y, int Width, int Height)
{
    public int Right => X + Width;

    public int Bottom => Y + Height;

    public bool Contains(int x, int y) => x >= X && x < Right && y >= Y && y < Bottom;
}

/// <summary>A monitor as it was (in a macro) or as it is (current layout).</summary>
/// <param name="Id">Stable monitor identifier from the system (device name or path).</param>
/// <param name="Bounds">Monitor rectangle in physical pixels at the time it was read.</param>
/// <param name="Dpi">Effective DPI (96 = 100%).</param>
/// <param name="Primary">True for the primary monitor.</param>
public sealed record MonitorInfo(string Id, PixelRect Bounds, int Dpi, bool Primary);
