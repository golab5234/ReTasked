using System.Runtime.InteropServices;
using ReTasked.Core.Model;
using ReTasked.Core.Playback;
using ReTasked.Core.Ports;
using ReTasked.Core.Recording;
using ReTasked.Platform.Native;

namespace ReTasked.Platform.Input;

/// <summary>The SendInput adapter (source of the discipline: AutoHotkey keyboard_mouse.cpp): at most 16 events per call,
/// the returned count is always checked, every event carries our dwExtraInfo signature, keys go by scancode (+ EXTENDEDKEY),
/// Pause and NumLock by virtual key (both use scancode 0x45), typed text by UTF-16 unit, the wheel keeps its raw signed delta, moves carry MOVE_NOCOALESCE.</summary>
public sealed unsafe class SendInputSink(InputSignature signature) : IInputSink
{
    private const int VkPause = 0x13;
    private const int VkNumLock = 0x90;

    private static bool ByVirtualKey(int vk, int scan) => vk is VkPause or VkNumLock || scan == 0;

    /// <summary>Validate the preview and hotkey filter against the physical keys playback will actually send.</summary>
    public static bool KeysMatchLayout(IReadOnlyList<MacroAction> actions, nint target)
    {
        var thread = target == 0 ? 0 : User32.GetWindowThreadProcessId(target, out _);
        var layout = User32.GetKeyboardLayout(thread);
        var seen = new HashSet<(int Vk, int Scan, bool Extended)>();
        foreach (var action in actions)
        {
            if (action is not KeyAction k || ByVirtualKey(k.Vk, k.ScanCode) || !seen.Add((k.Vk, k.ScanCode, k.Extended)))
            {
                continue;
            }

            const uint scanToVkEx = 3;
            var scan = (uint)(k.ScanCode | (k.Extended ? 0xE000 : 0));
            var vk = User32.MapVirtualKeyExW(scan, scanToVkEx, layout);
            // Some recorders store the generic Shift, Control or Alt key instead of left/right.
            if (vk == 0 || (vk != k.Vk && !(vk is >= 0xA0 and <= 0xA5 && k.Vk == 0x10 + (vk - 0xA0) / 2) && !(!k.Extended && NumpadOf(vk) == k.Vk)))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>With NumLock on, a numpad key is reported as VK_NUMPAD0-9 or VK_DECIMAL while its scan code maps to the navigation key
    /// (Insert, End, Down...); Windows turns the scan code back into the digit by the NumLock state. 0 = not a numpad navigation key.</summary>
    private static uint NumpadOf(uint navigationVk) => navigationVk switch
    {
        0x2D => 0x60, // Insert -> 0
        0x23 => 0x61, // End -> 1
        0x28 => 0x62, // Down -> 2
        0x22 => 0x63, // Page Down -> 3
        0x25 => 0x64, // Left -> 4
        0x0C => 0x65, // Clear -> 5
        0x27 => 0x66, // Right -> 6
        0x24 => 0x67, // Home -> 7
        0x26 => 0x68, // Up -> 8
        0x21 => 0x69, // Page Up -> 9
        0x2E => 0x6E, // Delete -> decimal separator
        _ => 0,
    };

    public InputSignature Signature { get; } = signature;

    /// <summary>Win32 error of the last call that accepted fewer events than given (0 under UIPI: Windows does not report it).</summary>
    public int LastError { get; private set; }

    public int Send(ReadOnlySpan<InputEvent> events)
    {
        var total = 0;
        Span<Native.Input> buffer = stackalloc Native.Input[HeldInputSet.MaxBatch];
        while (total < events.Length)
        {
            var chunk = events.Slice(total, Math.Min(HeldInputSet.MaxBatch, events.Length - total));
            for (var i = 0; i < chunk.Length; i++)
            {
                buffer[i] = ToInput(chunk[i]);
            }

            uint sent;
            fixed (Native.Input* p = buffer)
            {
                sent = User32.SendInput((uint)chunk.Length, p, sizeof(Native.Input));
            }

            total += (int)sent;
            if (sent < chunk.Length)
            {
                LastError = Marshal.GetLastPInvokeError();
                break;
            }
        }

        return total;
    }

    /// <summary>Builds the INPUT for one event (internal for tests of the flag mapping).</summary>
    internal Native.Input ToInput(in InputEvent e)
    {
        var extra = (nuint)Signature.Value;
        switch (e.Kind)
        {
            case InputKind.Key:
                var flags = e.Down ? 0 : User32.KeyeventfKeyUp;
                if (e.Extended)
                {
                    flags |= User32.KeyeventfExtendedKey;
                }

                var byVk = ByVirtualKey(e.Vk, e.Scan);
                if (!byVk)
                {
                    flags |= User32.KeyeventfScanCode;
                }

                return new Native.Input
                {
                    Type = User32.InputKeyboard,
                    Ki = new KeybdInput { WVk = byVk ? (ushort)e.Vk : (ushort)0, WScan = (ushort)e.Scan, DwFlags = flags, DwExtraInfo = extra },
                };
            case InputKind.Unicode:
                return new Native.Input
                {
                    Type = User32.InputKeyboard,
                    Ki = new KeybdInput { WScan = (ushort)e.Scan, DwFlags = User32.KeyeventfUnicode | (e.Down ? 0 : User32.KeyeventfKeyUp), DwExtraInfo = extra },
                };
            case InputKind.MoveAbsolute:
                return Mouse(e.X, e.Y, 0, User32.MouseeventfMove | User32.MouseeventfAbsolute | User32.MouseeventfVirtualDesk | User32.MouseeventfMoveNoCoalesce, extra);
            case InputKind.MoveRelative:
                return Mouse(e.X, e.Y, 0, User32.MouseeventfMove | User32.MouseeventfMoveNoCoalesce, extra);
            case InputKind.Wheel:
                return Mouse(0, 0, unchecked((uint)e.X), e.Horizontal ? User32.MouseeventfHWheel : User32.MouseeventfWheel, extra);
            default:
                var (f, data) = e.Button switch
                {
                    MouseButton.Left => (e.Down ? User32.MouseeventfLeftDown : User32.MouseeventfLeftUp, 0u),
                    MouseButton.Right => (e.Down ? User32.MouseeventfRightDown : User32.MouseeventfRightUp, 0u),
                    MouseButton.Middle => (e.Down ? User32.MouseeventfMiddleDown : User32.MouseeventfMiddleUp, 0u),
                    MouseButton.X1 => (e.Down ? User32.MouseeventfXDown : User32.MouseeventfXUp, 1u),
                    _ => (e.Down ? User32.MouseeventfXDown : User32.MouseeventfXUp, 2u),
                };
                return Mouse(0, 0, data, f, extra);
        }
    }

    private static Native.Input Mouse(int dx, int dy, uint data, uint flags, nuint extra) =>
        new() { Type = User32.InputMouse, Mi = new MouseInput { Dx = dx, Dy = dy, MouseData = data, DwFlags = flags, DwExtraInfo = extra } };
}
