using System.Runtime.InteropServices;
using ReTasked.Platform.Native;

namespace ReTasked.Platform.Shell;

/// <summary>An HICON built from 32-bit premultiplied BGRA pixels (top-down), destroyed on dispose.</summary>
public sealed unsafe class IconHandle : SafeHandle
{
    private IconHandle()
        : base(0, ownsHandle: true)
    {
    }

    public override bool IsInvalid => handle == 0;

    /// <summary>Small-icon size of the system (SM_CXSMICON), for the notification area.</summary>
    public static int SmallIconSize => Math.Max(16, User32.GetSystemMetrics(User32.SmCxSmIcon));

    public static IconHandle FromBgra(int width, int height, byte[] bgra)
    {
        ArgumentNullException.ThrowIfNull(bgra);
        if (bgra.Length != width * height * 4)
        {
            throw new ArgumentException("Pixel buffer size does not match the icon size.", nameof(bgra));
        }

        var mask = new byte[((width + 15) / 16) * 2 * height]; // all zero: the alpha channel defines transparency
        nint color, monochrome;
        fixed (byte* p = bgra)
        {
            color = Gdi32.CreateBitmap(width, height, 1, 32, p);
        }

        fixed (byte* m = mask)
        {
            monochrome = Gdi32.CreateBitmap(width, height, 1, 1, m);
        }

        try
        {
            var info = new IconInfo { FIcon = 1, HbmColor = color, HbmMask = monochrome };
            var h = new IconHandle();
            h.SetHandle(User32.CreateIconIndirect(in info));
            return h.IsInvalid ? throw new InvalidOperationException("CreateIconIndirect failed: " + Marshal.GetLastPInvokeError()) : h;
        }
        finally
        {
            Gdi32.DeleteObject(color);
            Gdi32.DeleteObject(monochrome);
        }
    }

    protected override bool ReleaseHandle() => User32.DestroyIcon(handle);
}
