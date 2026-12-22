using ReTasked.Core.Model;

namespace ReTasked.Core.Playback;

public enum InputKind : byte
{
    Key,

    /// <summary>Absolute move in SendInput units (0-65535 over the virtual desktop).</summary>
    MoveAbsolute,

    /// <summary>Relative move in mickeys (Game mode only).</summary>
    MoveRelative,
    Button,
    Wheel,

    /// <summary>One UTF-16 unit (in Scan) typed without the keyboard layout.</summary>
    Unicode,
}

/// <summary>One event for the input sink. Value type, so the playback loop does not allocate.</summary>
public readonly record struct InputEvent(InputKind Kind, int Vk, int Scan, bool Extended, bool Down, int X, int Y, MouseButton Button, bool Horizontal)
{
    public static InputEvent Key(int vk, int scan, bool extended, bool down) => new(InputKind.Key, vk, scan, extended, down, 0, 0, default, false);

    public static InputEvent MoveAbsolute(int ax, int ay) => new(InputKind.MoveAbsolute, 0, 0, false, false, ax, ay, default, false);

    public static InputEvent MoveRelative(int dx, int dy) => new(InputKind.MoveRelative, 0, 0, false, false, dx, dy, default, false);

    public static InputEvent MouseButton(MouseButton button, bool down) => new(InputKind.Button, 0, 0, false, down, 0, 0, button, false);

    /// <summary>Raw signed wheel delta in <see cref="X"/>; never rounded to 120.</summary>
    public static InputEvent Wheel(int delta, bool horizontal) => new(InputKind.Wheel, 0, 0, false, false, delta, 0, default, horizontal);

    public static InputEvent Unicode(char unit, bool down) => new(InputKind.Unicode, 0, unit, false, down, 0, 0, default, false);

    public bool IsPress => Down && Kind is InputKind.Key or InputKind.Button or InputKind.Unicode;

    public bool IsRelease => !Down && Kind is InputKind.Key or InputKind.Button or InputKind.Unicode;
}
