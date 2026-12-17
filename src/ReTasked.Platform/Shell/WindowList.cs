using System.Runtime.InteropServices;
using ReTasked.Platform.Native;

namespace ReTasked.Platform.Shell;

/// <summary>Visible top-level windows with a title (the target-window list of the Advanced panel).</summary>
public static unsafe class WindowList
{
    [ThreadStatic]
    private static List<(nint, string)>? t_found;

    public static IReadOnlyList<(nint Hwnd, string Title)> Visible()
    {
        t_found = [];
        User32.EnumWindows(&Callback, 0);
        var list = t_found;
        t_found = null;
        var own = Environment.ProcessId;
        return [.. list.Where(w => ProcessOf(w.Item1) != own)];
    }

    public static bool Exists(nint hwnd) => hwnd != 0 && User32.IsWindow(hwnd);

    /// <summary>Restores the window if it is minimised and asks Windows to bring it to the front. False when it no longer exists.</summary>
    public static bool BringToFront(nint hwnd)
    {
        if (!Exists(hwnd))
        {
            return false;
        }

        if (User32.IsIconic(hwnd))
        {
            User32.ShowWindow(hwnd, 9); // SW_RESTORE
        }

        User32.SetForegroundWindow(hwnd);
        return true;
    }

    private static int ProcessOf(nint hwnd)
    {
        User32.GetWindowThreadProcessId(hwnd, out var pid);
        return (int)pid;
    }

    [UnmanagedCallersOnly]
    private static int Callback(nint hwnd, nint lParam)
    {
        if (!User32.IsWindowVisible(hwnd) || User32.GetWindow(hwnd, 4) != 0) // GW_OWNER: owned popups are not targets
        {
            return 1;
        }

        var buffer = stackalloc char[256];
        var n = User32.GetWindowText(hwnd, buffer, 256);
        if (n > 0)
        {
            t_found?.Add((hwnd, new string(buffer, 0, n)));
        }

        return 1;
    }
}
