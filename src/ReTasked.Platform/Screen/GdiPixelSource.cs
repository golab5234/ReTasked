using System.Runtime.InteropServices;
using ReTasked.Core.Ports;

namespace ReTasked.Platform.Screen;

/// <summary>One screen pixel through GDI: GetPixel on the screen DC (physical coordinates in this per-monitor DPI aware process,
/// negative ones included). CLR_INVALID or a missing DC is a failed read, never a colour. Windows excluded from capture (the ReTasked
/// bar) are not seen: the read returns what lies behind them. Protected content and some fullscreen games can read as black.</summary>
public sealed partial class GdiPixelSource : IPixelSource
{
    private const uint ClrInvalid = 0xFFFFFFFF;

    public bool TryRead(int x, int y, out int rgb)
    {
        rgb = 0;
        var dc = GetDC(0);
        if (dc == 0)
        {
            return false;
        }

        try
        {
            var c = GetPixel(dc, x, y);
            if (c == ClrInvalid)
            {
                return false;
            }

            // COLORREF is 0x00BBGGRR.
            rgb = (int)(((c & 0xFF) << 16) | (c & 0xFF00) | ((c >> 16) & 0xFF));
            return true;
        }
        finally
        {
            _ = ReleaseDC(0, dc);
        }
    }

    [LibraryImport("user32.dll")]
    private static partial nint GetDC(nint hwnd);

    [LibraryImport("user32.dll")]
    private static partial int ReleaseDC(nint hwnd, nint hdc);

    [LibraryImport("gdi32.dll")]
    private static partial uint GetPixel(nint hdc, int x, int y);
}
