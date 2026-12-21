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

/// <summary>Reads one screen pixel (physical virtual-desktop coordinates). False when it cannot be read: never a made-up colour.</summary>
public interface IPixelSource
{
    bool TryRead(int x, int y, out int rgb);
}
