using ReTasked.Core.Model;

namespace ReTasked.Core.Mapping;

/// <summary>Pixel to SendInput absolute units for MOUSEEVENTF_ABSOLUTE | MOUSEEVENTF_VIRTUALDESK:
/// abs = ceil((x - vx) * 65536 / vw). The inverse floor(abs * vw / 65536) + vx returns the same pixel for every
/// virtual-desktop size up to 65536 px (proved exhaustively for 1920-11520 by tests).</summary>
public static class AbsoluteMapper
{
    public static (int Ax, int Ay) ToSendInput(int x, int y, PixelRect virtualDesktop) =>
        (ToAbsolute(x, virtualDesktop.X, virtualDesktop.Width), ToAbsolute(y, virtualDesktop.Y, virtualDesktop.Height));

    public static (int X, int Y) FromSendInput(int ax, int ay, PixelRect virtualDesktop) =>
        (FromAbsolute(ax, virtualDesktop.X, virtualDesktop.Width), FromAbsolute(ay, virtualDesktop.Y, virtualDesktop.Height));

    private static int ToAbsolute(int p, int origin, int size)
    {
        var offset = Math.Clamp((long)p - origin, 0, size - 1);
        return (int)(((offset * 65536) + size - 1) / size);
    }

    private static int FromAbsolute(int a, int origin, int size) => origin + (int)((long)a * size / 65536);
}
