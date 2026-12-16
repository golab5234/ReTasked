using System.Runtime.InteropServices;
using ReTasked.Core.Mapping;
using ReTasked.Core.Model;
using ReTasked.Platform.Native;

namespace ReTasked.Platform.Monitors;

/// <summary>The current monitor layout from the system at run time (EnumDisplayMonitors, GetMonitorInfo, GetDpiForMonitor).</summary>
public static unsafe partial class Win32MonitorSource
{
    [ThreadStatic]
    private static List<MonitorInfo>? t_found;

    public static MonitorLayout Current()
    {
        t_found = [];
        User32.EnumDisplayMonitors(0, 0, &Callback, 0);
        var list = t_found;
        t_found = null;
        return new MonitorLayout(list);
    }

    [UnmanagedCallersOnly]
    private static int Callback(nint monitor, nint hdc, Rect* rect, nint data)
    {
        var info = new MonitorInfoEx { CbSize = (uint)sizeof(MonitorInfoEx) };
        if (!User32.GetMonitorInfoW(monitor, ref info))
        {
            return 1;
        }

        var r = info.RcMonitor;
        var dpi = GetDpiForMonitor(monitor, 0, out var dx, out _) == 0 ? (int)dx : 96;
        t_found?.Add(new MonitorInfo(new string(info.SzDevice), new PixelRect(r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top), dpi, (info.DwFlags & 1) != 0));
        return 1;
    }

    [LibraryImport("shcore.dll")]
    private static partial int GetDpiForMonitor(nint hmonitor, int dpiType, out uint dpiX, out uint dpiY);
}
