using ReTasked.Core.Safety;

namespace ReTasked.Core.Recording;

public enum FilterVerdict
{
    Record,
    OwnPlayback,
    Injected,
    AutoRepeat,
    FakeAltGrCtrl,
    OwnHotkey,
}

/// <summary>The consumer-side de-duplication, run on the consumer thread, never in the hook callback:
/// our own playback (dwExtraInfo signature), every other injected event unless "record input of other tools" is on,
/// autorepeat, the fake left Ctrl Windows adds to AltGr (scanCode &amp; 0x200) and the program's own hotkeys (down and up).
/// It also tracks the physical key state (non-injected only) for ReleaseAll and reports real mouse movement for "stop when I move the mouse".</summary>
public sealed class HookEventFilter(InputSignature signature) : Ports.IPhysicalKeyState
{
    private const int VkLControl = 0xA2;
    private readonly bool[] _down = new bool[256];
    private readonly bool[] _physical = new bool[256];
    private readonly bool[] _swallowed = new bool[256];

    public bool RecordOtherTools { get; set; }

    /// <summary>Virtual keys of the program's hotkeys; their presses and releases never reach a recording.</summary>
    public IReadOnlySet<int> OwnHotkeyVks { get; set; } = new HashSet<int>();

    /// <summary>Hotkeys with modifiers (the bar commands): the key press of the chord and its release never reach a recording;
    /// the bare key and other modifier combinations are recorded.</summary>
    public IReadOnlySet<Hotkey> OwnChords { get; set; } = new HashSet<Hotkey>();

    /// <summary>Raised for real (not injected) mouse movement.</summary>
    public event Action? UserMovedMouse;

    public bool IsPhysicallyDown(int vk) => vk is >= 0 and < 256 && Volatile.Read(ref _physical[vk]);

    public void ForgetHeld()
    {
        for (var vk = 0; vk < 256; vk++)
        {
            Volatile.Write(ref _physical[vk], false);
        }
    }

    public FilterVerdict Classify(in HookRecord r)
    {
        if (r.Kind == HookKind.Mouse)
        {
            if (signature.MatchesMouse(r.ExtraInfo))
            {
                return FilterVerdict.OwnPlayback;
            }

            if (r.IsInjected)
            {
                return RecordOtherTools ? FilterVerdict.Record : FilterVerdict.Injected;
            }

            if (r.Message == HookRecord.WmMouseMove)
            {
                UserMovedMouse?.Invoke();
            }

            return FilterVerdict.Record;
        }

        var vk = r.Vk & 0xFF;
        var down = r.IsKeyDown;
        if (signature.MatchesKey(r.ExtraInfo))
        {
            return FilterVerdict.OwnPlayback;
        }

        if (r.IsInjected && !RecordOtherTools)
        {
            return FilterVerdict.Injected;
        }

        if (!r.IsInjected)
        {
            Volatile.Write(ref _physical[vk], down);
        }

        if (vk == VkLControl && (r.Scan & 0x200) != 0)
        {
            return FilterVerdict.FakeAltGrCtrl;
        }

        if (OwnHotkeyVks.Contains(vk) || (down && OwnChords.Count > 0 && OwnChords.Contains(new Hotkey(vk, PhysicalModifiers()))) || (!down && _swallowed[vk]))
        {
            _swallowed[vk] = down;
            return FilterVerdict.OwnHotkey;
        }

        if (down && _down[vk])
        {
            return FilterVerdict.AutoRepeat;
        }

        _down[vk] = down;
        return FilterVerdict.Record;
    }
    /// <summary>The left and right Shift, Ctrl and Alt keys the real keyboard holds now.</summary>
    public IReadOnlyList<int> PhysicalModifierKeys()
    {
        var keys = new List<int>(2);
        for (var vk = 0xA0; vk <= 0xA5; vk++)
        {
            if (IsPhysicallyDown(vk))
            {
                keys.Add(vk);
            }
        }

        return keys;
    }

    /// <summary>Ctrl, Shift and Alt as the real keyboard holds them now (from the hook stream).</summary>
    public HotkeyModifiers PhysicalModifiers()
    {
        var m = HotkeyModifiers.None;
        if (IsPhysicallyDown(0xA2) || IsPhysicallyDown(0xA3))
        {
            m |= HotkeyModifiers.Control;
        }

        if (IsPhysicallyDown(0xA0) || IsPhysicallyDown(0xA1))
        {
            m |= HotkeyModifiers.Shift;
        }

        if (IsPhysicallyDown(0xA4) || IsPhysicallyDown(0xA5))
        {
            m |= HotkeyModifiers.Alt;
        }

        return m;
    }
}