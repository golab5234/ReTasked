using ReTasked.Core.Playback;

namespace ReTasked.Core.Ports;

/// <summary>A monotonic tick source (QPC in the app, a fake in tests).</summary>
public interface IClock
{
    long Now { get; }

    /// <summary>Ticks per second.</summary>
    long Frequency { get; }
}

/// <summary>Where playback sends input. Returns how many events were accepted, in order; fewer than given means the rest was blocked.</summary>
public interface IInputSink
{
    int Send(ReadOnlySpan<InputEvent> events);
}

/// <summary>Waits until an absolute tick. Returns false when the stop flag was raised during the wait.</summary>
public interface IWaiter
{
    bool WaitUntil(long dueTicks);
}

/// <summary>Physical (not injected) key state as the user holds it.</summary>
public interface IPhysicalKeyState
{
    bool IsPhysicallyDown(int vk);

    /// <summary>The input desktop was away (lock, UAC, sleep, an elevated window): releases made there were not seen, so nothing counts as held.</summary>
    void ForgetHeld()
    {
    }
}

/// <summary>A keep-awake request held only during playback.</summary>
public interface IKeepAwake
{
    void Acquire();

    void Release();
}

/// <summary>Physical key state that reports nothing held.</summary>
public sealed class NoPhysicalKeys : IPhysicalKeyState
{
    public static readonly NoPhysicalKeys Instance = new();

    public bool IsPhysicallyDown(int vk) => false;
}

/// <summary>What identifies a window now.</summary>
public sealed record WindowIdentity(nint Handle, string Title, string ClassName, string Process);

/// <summary>The inside of a window now: the screen position of its top-left corner (negative on a monitor to the left or above) and its size.</summary>
public sealed record WindowView(Model.PixelPoint Origin, int Width, int Height, bool Minimised);

/// <summary>The windows of the desktop. Null = the window does not exist (any more).</summary>
public interface IWindowSource
{
    IReadOnlyList<WindowIdentity> Visible();

    WindowIdentity? Identify(nint handle);

    WindowView? View(nint handle);

    /// <summary>A click at this point lands in the window or in another window of the same program (a menu), not in something that covers it.</summary>
    bool Reaches(nint handle, Model.PixelPoint point);

    /// <summary>The wheel turned now lands in the window (the same rule, at the cursor).</summary>
    bool ReachesCursor(nint handle);

    /// <summary>Keys pressed now go to the window or a dialog of it. Also true while Windows has no active window at all.</summary>
    bool InFront(nint handle);
}

/// <summary>Reads one screen pixel (physical virtual-desktop coordinates). False when it cannot be read: never a made-up colour.</summary>
public interface IPixelSource
{
    bool TryRead(int x, int y, out int rgb);
}
