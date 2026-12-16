namespace ReTasked.Core.Recording;

public enum HookKind : byte
{
    Key,
    Mouse,
}

/// <summary>What the low-level hook callback copies, and nothing more: a blittable value for the lock-free ring.
/// For keys: Message = WM_KEYDOWN..WM_SYSKEYUP, Flags = KBDLLHOOKSTRUCT.flags, Scan = KBDLLHOOKSTRUCT.scanCode (0x21D for the AltGr fake Ctrl).
/// For the mouse: Message = WM_MOUSEMOVE..., X/Y = screen pixels, MouseData = MSLLHOOKSTRUCT.mouseData, Flags = MSLLHOOKSTRUCT.flags.</summary>
public readonly record struct HookRecord(
    HookKind Kind,
    long Qpc,
    int Message,
    int Vk,
    int Scan,
    int Flags,
    ulong ExtraInfo,
    nint Hkl,
    int X,
    int Y,
    int MouseData)
{
    public const int WmKeyDown = 0x0100;
    public const int WmKeyUp = 0x0101;
    public const int WmSysKeyDown = 0x0104;
    public const int WmSysKeyUp = 0x0105;
    public const int WmMouseMove = 0x0200;
    public const int WmLButtonDown = 0x0201;
    public const int WmLButtonUp = 0x0202;
    public const int WmRButtonDown = 0x0204;
    public const int WmRButtonUp = 0x0205;
    public const int WmMButtonDown = 0x0207;
    public const int WmMButtonUp = 0x0208;
    public const int WmMouseWheel = 0x020A;
    public const int WmXButtonDown = 0x020B;
    public const int WmXButtonUp = 0x020C;
    public const int WmMouseHWheel = 0x020E;

    public const int KeyExtended = 0x01;
    public const int KeyLowerIlInjected = 0x02;
    public const int KeyInjected = 0x10;
    public const int KeyUp = 0x80;
    public const int MouseInjected = 0x01;
    public const int MouseLowerIlInjected = 0x02;

    public static HookRecord Key(long qpc, int vk, int scan, bool down, bool extended = false, bool injected = false, ulong extra = 0, bool sys = false) =>
        new(HookKind.Key, qpc, down ? (sys ? WmSysKeyDown : WmKeyDown) : (sys ? WmSysKeyUp : WmKeyUp), vk, scan,
            (extended ? KeyExtended : 0) | (injected ? KeyInjected : 0) | (down ? 0 : KeyUp), extra, 0, 0, 0, 0);

    public static HookRecord Mouse(long qpc, int message, int x, int y, int mouseData = 0, bool injected = false, ulong extra = 0) =>
        new(HookKind.Mouse, qpc, message, 0, 0, injected ? MouseInjected : 0, extra, 0, x, y, mouseData);

    public bool IsKeyDown => Kind == HookKind.Key && Message is WmKeyDown or WmSysKeyDown;

    public bool IsInjected => Kind == HookKind.Key ? (Flags & KeyInjected) != 0 : (Flags & MouseInjected) != 0;

    public bool IsExtended => (Flags & KeyExtended) != 0;
}

/// <summary>Our playback signature in dwExtraInfo: a constant in the high 32 bits and a random per-session nonce in the low 32 bits.
/// The mouse hook and Raw Input carry only the low 32 bits, so mouse paths compare only those.</summary>
public sealed class InputSignature
{
    public const uint Constant = 0x52545344; // "RTSD"
    private const uint AutoHotkeyMarker = 0xFFC3D44F;

    public InputSignature(uint nonce)
    {
        if (nonce is 0 or AutoHotkeyMarker)
        {
            throw new ArgumentOutOfRangeException(nameof(nonce), "The nonce must be non-zero and differ from the AutoHotkey marker.");
        }

        Nonce = nonce;
    }

    public uint Nonce { get; }

    public ulong Value => ((ulong)Constant << 32) | Nonce;

    public static InputSignature NewSession()
    {
        uint n;
        do
        {
            n = (uint)Random.Shared.NextInt64(1, uint.MaxValue);
        }
        while (n == AutoHotkeyMarker);

        return new InputSignature(n);
    }

    public bool MatchesKey(ulong extraInfo) => extraInfo == Value;

    public bool MatchesMouse(ulong extraInfo) => (uint)extraInfo == Nonce;
}
