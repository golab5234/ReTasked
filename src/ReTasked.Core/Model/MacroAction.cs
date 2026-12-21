using System.Text.Json.Nodes;

namespace ReTasked.Core.Model;

/// <summary>Base of every macro action. <see cref="TimeUs"/> is the offset from the start of the macro in microseconds.</summary>
public abstract class MacroAction
{
    protected MacroAction(long timeUs) => TimeUs = timeUs;

    public long TimeUs { get; private set; }

    internal MacroAction AtTime(long timeUs, JsonObject? extra)
    {
        var copy = (MacroAction)MemberwiseClone();
        copy.TimeUs = timeUs;
        copy._extra = extra;
        return copy;
    }

    private JsonObject? _extra;

    /// <summary>Keys this version does not know; kept and written back unchanged (format rule: unknown keys are ignored, never lost).</summary>
    public JsonObject? Extra { get => _extra; init => _extra = value; }
}

public sealed class KeyAction(long timeUs, int vk, int scanCode, bool extended, bool down) : MacroAction(timeUs)
{
    public int Vk { get; } = vk;

    public int ScanCode { get; } = scanCode;

    public bool Extended { get; } = extended;

    public bool Down { get; } = down;
}

public enum MouseButton
{
    Left,
    Right,
    Middle,
    X1,
    X2,
}

public sealed class MouseMoveAction(long timeUs, MouseTarget target) : MacroAction(timeUs)
{
    public MouseTarget Target { get; } = target;
}

public sealed class MouseButtonAction(long timeUs, MouseButton button, bool down, MouseTarget target) : MacroAction(timeUs)
{
    public MouseButton Button { get; } = button;

    public bool Down { get; } = down;

    public MouseTarget Target { get; } = target;
}

/// <summary>Game-mode movement: raw relative counts (mickeys) from Raw Input, replayed as relative SendInput moves, never as absolute positions.</summary>
public sealed class MouseDeltaAction(long timeUs, int dx, int dy) : MacroAction(timeUs)
{
    public int Dx { get; } = dx;

    public int Dy { get; } = dy;
}

public sealed class WheelAction(long timeUs, int delta, bool horizontal) : MacroAction(timeUs)
{
    public int Delta { get; } = delta;

    public bool Horizontal { get; } = horizontal;
}

/// <summary>An action whose type this version does not know. Raw is written back unchanged.
/// Critical (modelled on PNG chunk flags) means the macro must not be played by a reader that does not understand it.</summary>
public sealed class UnknownAction(long timeUs, string type, JsonObject raw, bool critical) : MacroAction(timeUs)
{
    public string Type { get; } = type;

    public JsonObject Raw { get; } = raw;

    public bool Critical { get; } = critical;
}

public enum PixelTimeoutAction
{
    /// <summary>Stop the playback with a message (the default).</summary>
    Stop,

    /// <summary>Go on with the next action.</summary>
    Continue,
}

/// <summary>Wait until the screen pixel at (<see cref="X"/>, <see cref="Y"/>) (physical virtual-desktop pixels) has the colour
/// <see cref="Rgb"/> within <see cref="Tolerance"/> per channel, for at most <see cref="TimeoutMs"/> of real (not paused) time.
/// The monitor the point was picked on is kept here, not as an index into the macro's monitor list.</summary>
public sealed class PixelWaitAction(long timeUs, int x, int y, MonitorInfo monitor, int rgb, int tolerance, int timeoutMs, PixelTimeoutAction onTimeout, bool hdr)
    : MacroAction(timeUs)
{
    public const int DefaultTolerance = 10;
    public const int DefaultTimeoutMs = 30_000;
    public const int MinTimeoutMs = 100;
    public const int MaxTimeoutMs = 3_600_000;

    public int X { get; } = x;

    public int Y { get; } = y;

    public MonitorInfo Monitor { get; } = monitor;

    /// <summary>0xRRGGBB.</summary>
    public int Rgb { get; } = rgb;

    public int Tolerance { get; } = tolerance;

    public int TimeoutMs { get; } = timeoutMs;

    public PixelTimeoutAction OnTimeout { get; } = onTimeout;

    /// <summary>HDR (Advanced Color) was on for that monitor when the colour was picked.</summary>
    public bool Hdr { get; } = hdr;

    public string ColorText => "#" + Rgb.ToString("X6", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>Every channel within the tolerance.</summary>
    public bool Matches(int rgb) => Within(Rgb, rgb, Tolerance);

    /// <summary>Every channel of <paramref name="seen"/> within <paramref name="tolerance"/> of <paramref name="want"/> (the same test as playback).</summary>
    public static bool Within(int want, int seen, int tolerance) =>
        Math.Abs(((seen >> 16) & 0xFF) - ((want >> 16) & 0xFF)) <= tolerance
        && Math.Abs(((seen >> 8) & 0xFF) - ((want >> 8) & 0xFF)) <= tolerance
        && Math.Abs((seen & 0xFF) - (want & 0xFF)) <= tolerance;

    /// <summary>Null when the values are in range, else what is wrong (English, for the file reader).</summary>
    public static string? Problem(int x, int y, MonitorInfo monitor, int rgb, int tolerance, int timeoutMs)
    {
        ArgumentNullException.ThrowIfNull(monitor);
        if (!monitor.Bounds.Contains(x, y))
        {
            return "the point is not on its monitor";
        }

        if (rgb is < 0 or > 0xFFFFFF)
        {
            return "the colour is out of range";
        }

        if (tolerance is < 0 or > 255)
        {
            return "the tolerance is out of range";
        }

        return timeoutMs is < MinTimeoutMs or > MaxTimeoutMs ? "the time limit is out of range" : null;
    }

    public static bool TryParseColor(string? text, out int rgb)
    {
        rgb = 0;
        var s = text?.Trim() ?? string.Empty;
        if (s.StartsWith('#'))
        {
            s = s[1..];
        }

        return s.Length == 6 && int.TryParse(s, System.Globalization.NumberStyles.AllowHexSpecifier, System.Globalization.CultureInfo.InvariantCulture, out rgb);
    }
}
