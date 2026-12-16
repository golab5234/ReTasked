using ReTasked.Core.Recording;
using ReTasked.Platform.Native;

namespace ReTasked.Platform.Input;

/// <summary>Mouse mode "Auto": Game mode when the cursor is hidden or confined to a window (a game that reads raw deltas).</summary>
public static unsafe class CursorProbe
{
    public static bool IsHiddenOrConfined()
    {
        var info = new CursorInfo { CbSize = (uint)sizeof(CursorInfo) };
        var hidden = User32.GetCursorInfo(ref info) && (info.Flags & 1) == 0;
        var confined = User32.GetClipCursor(out var clip)
            && (clip.Left > User32.GetSystemMetrics(User32.SmXVirtualScreen)
                || clip.Top > User32.GetSystemMetrics(User32.SmYVirtualScreen)
                || clip.Right - clip.Left < User32.GetSystemMetrics(User32.SmCxVirtualScreen)
                || clip.Bottom - clip.Top < User32.GetSystemMetrics(User32.SmCyVirtualScreen));
        return hidden || confined;
    }

    public static MouseRecordMode AutoMode() => IsHiddenOrConfined() ? MouseRecordMode.Game : MouseRecordMode.Desktop;
}