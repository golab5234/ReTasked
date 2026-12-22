using System.Runtime.InteropServices;
using ReTasked.Core.Model;
using ReTasked.Platform.Native;

namespace ReTasked.Platform.Shell;

/// <summary>Window styles, capture exclusion and geometry of the compact bar, in physical pixels.</summary>
public static unsafe class BarNative
{
    public const int WmMouseActivate = 0x0021;
    public const int MaNoActivate = 3;

    public static void Minimize(nint hwnd) => User32.ShowWindow(hwnd, 7); // SW_SHOWMINNOACTIVE

    public static uint ExStyle(nint hwnd) => (uint)User32.GetWindowLongPtr(hwnd, User32.GwlExStyle);

    /// <summary>WS_EX_APPWINDOW keeps a taskbar button even with WS_EX_NOACTIVATE.
    /// <paramref name="noActivate"/> false = "bar keyboard mode": the bar can be focused by the keyboard and screen readers.</summary>
    public static void SetBarStyles(nint hwnd, bool noActivate)
    {
        var ex = (ExStyle(hwnd) & ~User32.WsExToolWindow) | User32.WsExAppWindow;
        ex = noActivate ? ex | User32.WsExNoActivate : ex & ~User32.WsExNoActivate;
        Apply(hwnd, ex);
    }

    /// <summary>The idle (dimmed or hidden) state only: clicks go through the bar; a cursor poll wakes it.</summary>
    public static void SetClickThrough(nint hwnd, bool on)
    {
        var ex = ExStyle(hwnd);
        var wanted = on ? ex | User32.WsExLayered | User32.WsExTransparent : ex & ~(User32.WsExLayered | User32.WsExTransparent);
        if (wanted == ex)
        {
            return;
        }

        Apply(hwnd, wanted);
        if (on)
        {
            // A layered window is invisible until its attributes are set; opaque, the dimming is done by the content.
            User32.SetLayeredWindowAttributes(hwnd, 0, 255, User32.LwaAlpha);
        }
    }

    /// <summary>WDA_EXCLUDEFROMCAPTURE: the bar never appears in our own (or any) screenshots. False when Windows refused it.</summary>
    public static bool ExcludeFromCapture(nint hwnd) => User32.SetWindowDisplayAffinity(hwnd, User32.WdaExcludeFromCapture);

    /// <summary>Asks Windows to draw the title bar of a window dark (or light): no bright caption over a dark OLED theme. Best effort: a Windows 10
    /// that does not know the attribute returns an error code and keeps the light title bar.</summary>
    public static void SetDarkTitleBar(nint hwnd, bool dark)
    {
        var value = dark ? 1 : 0;
        _ = Dwmapi.DwmSetWindowAttribute(hwnd, Dwmapi.UseImmersiveDarkMode, &value, sizeof(int));
    }

    public static bool PostClose(nint hwnd) => User32.PostMessageW(hwnd, 0x0010, 0, 0);

    public static uint DisplayAffinity(nint hwnd) => User32.GetWindowDisplayAffinity(hwnd, out var a) ? a : 0;

    public static PixelRect WindowRect(nint hwnd) =>
        User32.GetWindowRect(hwnd, out var r) ? new PixelRect(r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top) : default;

    public static void MoveTo(nint hwnd, int x, int y) =>
        User32.SetWindowPos(hwnd, 0, x, y, 0, 0, User32.SwpNoSize | User32.SwpNoZOrder | User32.SwpNoActivate);

    /// <summary>Puts a window over the whole rectangle, above all others. Twice: the first call can bring it to a monitor with another scale, and then
    /// it is resized for that scale.</summary>
    public static void Cover(nint hwnd, PixelRect r)
    {
        for (var i = 0; i < 2; i++) { User32.SetWindowPos(hwnd, -1 /* HWND_TOPMOST */, r.X, r.Y, r.Width, r.Height, User32.SwpNoActivate); }
    }

    public static PixelPoint Cursor() => User32.GetCursorPos(out var p) ? new PixelPoint(p.X, p.Y) : new PixelPoint(int.MinValue, int.MinValue);

    public static bool IsTaskbar(PixelPoint point)
    {
        // ABM_GETTASKBARPOS alone misses the taskbar on a secondary display.
        var hit = User32.WindowFromPoint(new Point { X = point.X, Y = point.Y });
        var root = User32.GetAncestor(hit, 2); // GA_ROOT
        char* name = stackalloc char[64];
        int length = User32.GetClassNameW(root, name, 64);
        return new string(name, 0, length) is "Shell_TrayWnd" or "Shell_SecondaryTrayWnd"
            || TaskbarRect()?.Contains(point.X, point.Y) == true;
    }

    /// <summary>The taskbar rectangle (ABM_GETTASKBARPOS; any side, any size), or null.</summary>
    public static PixelRect? TaskbarRect()
    {
        var data = new AppBarData { CbSize = (uint)Marshal.SizeOf<AppBarData>() };
        if (Shell32.SHAppBarMessage(Shell32.AbmGetTaskbarPos, ref data) == 0)
        {
            return null;
        }

        var r = data.Rc;
        return new PixelRect(r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top);
    }

    /// <summary>The work area of every monitor and which one is primary.</summary>
    public static IReadOnlyList<(PixelRect Work, bool Primary)> WorkAreas()
    {
        t_areas = [];
        User32.EnumDisplayMonitors(0, 0, &Callback, 0);
        var list = t_areas;
        t_areas = null;
        return list;
    }

    [ThreadStatic]
    private static List<(PixelRect, bool)>? t_areas;

    [UnmanagedCallersOnly]
    private static int Callback(nint monitor, nint hdc, Rect* rect, nint data)
    {
        var info = new MonitorInfoEx { CbSize = (uint)sizeof(MonitorInfoEx) };
        if (User32.GetMonitorInfoW(monitor, ref info))
        {
            var w = info.RcWork;
            t_areas?.Add((new PixelRect(w.Left, w.Top, w.Right - w.Left, w.Bottom - w.Top), (info.DwFlags & 1) != 0));
        }

        return 1;
    }

    private static void Apply(nint hwnd, uint ex)
    {
        User32.SetWindowLongPtr(hwnd, User32.GwlExStyle, (nint)ex);
        User32.SetWindowPos(hwnd, 0, 0, 0, 0, 0, User32.SwpNoSize | User32.SwpNoZOrder | User32.SwpNoActivate | User32.SwpFrameChanged | 0x2 /* SWP_NOMOVE */);
    }
}
