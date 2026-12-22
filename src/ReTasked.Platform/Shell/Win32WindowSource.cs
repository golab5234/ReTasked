using ReTasked.Core.Model;
using ReTasked.Core.Ports;
using ReTasked.Platform.Native;
using ReTasked.Platform.Safety;

namespace ReTasked.Platform.Shell;

/// <summary>Windows as playback and recording see them, in physical pixels (the program is per-monitor DPI aware).</summary>
public sealed unsafe class Win32WindowSource : IWindowSource
{
    private const uint GaRoot = 2;
    private const uint GaRootOwner = 3;
    private const uint GwOwner = 4;

    public IReadOnlyList<WindowIdentity> Visible() => [.. WindowList.Visible().Select(w => Identify(w.Hwnd)).OfType<WindowIdentity>()];

    public WindowIdentity? Identify(nint handle)
    {
        if (!WindowList.Exists(handle))
        {
            return null;
        }

        var text = stackalloc char[WindowRef.MaxTitle + 1];
        var title = new string(text, 0, User32.GetWindowText(handle, text, WindowRef.MaxTitle + 1));
        var name = new string(text, 0, User32.GetClassNameW(handle, text, 257));
        User32.GetWindowThreadProcessId(handle, out var pid);
        return new WindowIdentity(handle, title, name, SessionGuard.ImageName(pid) ?? string.Empty);
    }

    public WindowView? View(nint handle)
    {
        if (!WindowList.Exists(handle))
        {
            return null;
        }

        var corner = default(Point);
        return User32.GetClientRect(handle, out var r) && User32.ClientToScreen(handle, ref corner)
            ? new WindowView(new PixelPoint(corner.X, corner.Y), r.Right - r.Left, r.Bottom - r.Top, User32.IsIconic(handle))
            : null;
    }

    public bool Reaches(nint handle, PixelPoint point)
    {
        return Belongs(handle, User32.WindowFromPoint(new Point { X = point.X, Y = point.Y }));
    }

    public bool ReachesCursor(nint handle) => User32.GetCursorPos(out var p) && Belongs(handle, User32.WindowFromPoint(p));

    public bool InFront(nint handle)
    {
        var active = User32.GetForegroundWindow();
        return active == 0 || Belongs(handle, active);
    }

    private bool Belongs(nint handle, nint hit)
    {
        var root = User32.GetAncestor(hit, GaRoot);
        if (root == 0)
        {
            return false;
        }

        if (root == handle || User32.GetAncestor(hit, GaRootOwner) == handle)
        {
            return true;
        }

        // A menu or a drop-down list of the window: same thread, but not another main window of that program.
        return User32.GetWindowThreadProcessId(root, out _) == User32.GetWindowThreadProcessId(handle, out _)
            && (User32.GetWindow(root, GwOwner) != 0 || Identify(root)?.Title.Length == 0);
    }
}
