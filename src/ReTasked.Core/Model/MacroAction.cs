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
