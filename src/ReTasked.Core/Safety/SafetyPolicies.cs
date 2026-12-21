namespace ReTasked.Core.Safety;

/// <summary>Decides when a silently removed low-level hook is reinstalled: Raw Input saw input recently, the hook has been
/// silent for longer than the window since then, and the foreground window is not elevated (that is a UIPI block, not a removal).
/// A cooldown makes a reinstall loop impossible.</summary>
public sealed class HookGuardPolicy(long frequency, int windowMs = 500, int cooldownMs = 2000)
{
    private long _lastReinstall = long.MinValue / 2;

    public long WindowTicks { get; } = frequency * windowMs / 1000;

    public long CooldownTicks { get; } = frequency * cooldownMs / 1000;

    public int Reinstalls { get; private set; }

    /// <param name="now">Current QPC.</param>
    /// <param name="lastRawInput">QPC of the last Raw Input report (keyboard or mouse).</param>
    /// <param name="lastHookEvent">QPC of the last hook callback.</param>
    /// <param name="foregroundElevated">The foreground window belongs to a process with a higher integrity level.</param>
    public bool ShouldReinstall(long now, long lastRawInput, long lastHookEvent, bool foregroundElevated)
    {
        if (foregroundElevated)
        {
            return false;
        }

        var rawRecent = now - lastRawInput <= WindowTicks;
        var hookSilent = lastRawInput - lastHookEvent > WindowTicks;
        if (!rawRecent || !hookSilent || now - _lastReinstall < CooldownTicks)
        {
            return false;
        }

        _lastReinstall = now;
        Reinstalls++;
        return true;
    }
}

[Flags]
public enum HotkeyModifiers
{
    None = 0,
    Alt = 1,
    Control = 2,
    Shift = 4,
    Win = 8,
}

/// <summary>A hotkey: a virtual key (keyboard or mouse button VK_LBUTTON..VK_XBUTTON2) and modifiers.</summary>
public readonly record struct Hotkey(int Vk, HotkeyModifiers Modifiers = HotkeyModifiers.None)
{
    public const int VkLButton = 0x01;
    public const int VkRButton = 0x02;
    public const int VkF8 = 0x77;
    public const int VkF9 = 0x78;
    public const int VkF10 = 0x79;
    public const int VkF11 = 0x7A;
    public const int VkF12 = 0x7B;

    public override string ToString() => HotkeyText.Display(this);
}

public enum HotkeyCommand
{
    Record,
    Play,
    EmergencyStop,

    // Bar commands: RegisterHotKey only, never safety-critical, ignored while a macro plays.
    Open,
    Save,
    Loop,
    Speed,
    Settings,
    Editor,
    Advanced,
    KeyboardMode,
    MoveBar,
}

/// <summary>The hotkey configuration. Defaults: record F10, play F9, emergency stop F12 (never F8, never Win combinations).
/// A disabled emergency-stop key (null) forces the corner failsafe on: at least one stop method is always active.</summary>
/// <param name="Bar">Global hotkeys of the bar commands (every bar command has one); chords with modifiers, so the bare keys stay recordable.</param>
public sealed record HotkeySettings(Hotkey? Record, Hotkey? Play, Hotkey? EmergencyStop, bool CornerFailsafe = true, IReadOnlyList<(HotkeyCommand Command, Hotkey Key)>? Bar = null)
{
    private const HotkeyModifiers CtrlShift = HotkeyModifiers.Control | HotkeyModifiers.Shift;

    /// <summary>Ctrl+Shift+F1..F7, F9, F10: F-keys type no characters (Ctrl+Alt letters are AltGr letters on Polish layouts), no F8.</summary>
    public static IReadOnlyList<(HotkeyCommand Command, Hotkey Key)> DefaultBar { get; } =
    [
        (HotkeyCommand.Open, new Hotkey(0x70, CtrlShift)),
        (HotkeyCommand.Save, new Hotkey(0x71, CtrlShift)),
        (HotkeyCommand.Loop, new Hotkey(0x72, CtrlShift)),
        (HotkeyCommand.Speed, new Hotkey(0x73, CtrlShift)),
        (HotkeyCommand.Settings, new Hotkey(0x74, CtrlShift)),
        (HotkeyCommand.Editor, new Hotkey(0x75, CtrlShift)),
        (HotkeyCommand.Advanced, new Hotkey(0x76, CtrlShift)),
        (HotkeyCommand.KeyboardMode, new Hotkey(Hotkey.VkF9, CtrlShift)),
        (HotkeyCommand.MoveBar, new Hotkey(Hotkey.VkF10, CtrlShift)),
    ];

    public static HotkeySettings Default { get; } = new(new Hotkey(Hotkey.VkF10), new Hotkey(Hotkey.VkF9), new Hotkey(Hotkey.VkF12), Bar: DefaultBar);

    public Hotkey? KeyOf(HotkeyCommand command) => Assigned().Where(a => a.Command == command).Select(a => (Hotkey?)a.Key).FirstOrDefault();

    /// <summary>Shortcuts with modifiers: only that exact chord is kept out of recordings and playback; the bare key stays recordable.</summary>
    public IReadOnlySet<Hotkey> Chords => Assigned().Where(a => a.Key.Modifiers != HotkeyModifiers.None).Select(a => a.Key).ToHashSet();

    /// <summary>The same configuration with one command changed; null switches the command off.</summary>
    public HotkeySettings With(HotkeyCommand command, Hotkey? key) => command switch
    {
        HotkeyCommand.Record => this with { Record = key },
        HotkeyCommand.Play => this with { Play = key },
        HotkeyCommand.EmergencyStop => this with { EmergencyStop = key },
        _ => this with
        {
            Bar = DefaultBar.Select(d => d.Command)
                .Select(c => c == command ? (c, key) : (c, (Bar ?? []).Where(b => b.Command == c).Select(b => (Hotkey?)b.Key).FirstOrDefault()))
                .Where(b => b.Item2 is not null).Select(b => (b.c, b.Item2!.Value)).ToList(),
        },
    };

    public bool EffectiveCornerFailsafe => CornerFailsafe || EmergencyStop is null;

    public IEnumerable<(HotkeyCommand Command, Hotkey Key)> Assigned()
    {
        if (Record is { } r)
        {
            yield return (HotkeyCommand.Record, r);
        }

        if (Play is { } p)
        {
            yield return (HotkeyCommand.Play, p);
        }

        if (EmergencyStop is { } s)
        {
            yield return (HotkeyCommand.EmergencyStop, s);
        }

        foreach (var b in Bar ?? [])
        {
            yield return b;
        }
    }

    /// <summary>Keys of shortcuts without modifiers (the stop key always): never recorded and never replayed in any combination.</summary>
    public IReadOnlySet<int> Vks => Assigned().Where(a => a.Key.Modifiers == HotkeyModifiers.None).Select(a => a.Key.Vk).ToHashSet();
}

/// <summary>Validation of hotkeys and hints about who probably uses a shortcut.</summary>
public static partial class HotkeyRules
{
    private static readonly Dictionary<Hotkey, string> KnownUsers = new()
    {
        [new Hotkey(Hotkey.VkF8)] = "popular macro and game recorders",
        [new Hotkey(Hotkey.VkF12)] = "Steam (screenshot) and browser developer tools",
        [new Hotkey(Hotkey.VkF11)] = "AMD Radeon Chill",
        [new Hotkey('R', HotkeyModifiers.Alt)] = "AMD Adrenalin overlay",
        [new Hotkey('K', HotkeyModifiers.Alt)] = "AMD Adrenalin",
        [new Hotkey('L', HotkeyModifiers.Alt)] = "AMD Adrenalin",
        [new Hotkey('U', HotkeyModifiers.Alt)] = "AMD Adrenalin",
        [new Hotkey('Z', HotkeyModifiers.Alt)] = "NVIDIA overlay",
        [new Hotkey(0x70, HotkeyModifiers.Alt)] = "NVIDIA overlay",
        [new Hotkey(Hotkey.VkF9, HotkeyModifiers.Alt)] = "NVIDIA overlay",
        [new Hotkey(Hotkey.VkF10, HotkeyModifiers.Alt)] = "NVIDIA overlay",
        [new Hotkey('G', HotkeyModifiers.Win)] = "Xbox Game Bar",
    };

    private static readonly char[] AdrenalinCtrlShift = ['E', 'S', 'I', 'J', 'U', 'C', 'M', 'G', 'L'];

    /// <summary>Who probably uses this shortcut, or null.</summary>
    public static string? ProbableUser(Hotkey key)
    {
        if (KnownUsers.TryGetValue(key, out var who))
        {
            return who;
        }

        return key.Modifiers == (HotkeyModifiers.Control | HotkeyModifiers.Shift) && Array.IndexOf(AdrenalinCtrlShift, (char)key.Vk) >= 0
            ? "AMD Adrenalin"
            : null;
    }

    /// <summary>Problems of a configuration: duplicate shortcuts, Win combinations, a bare left or right click.</summary>
    public static IReadOnlyList<string> Validate(HotkeySettings settings)
    {
        var problems = new List<string>();
        foreach (var group in settings.Assigned().GroupBy(a => a.Key).Where(g => g.Count() > 1))
        {
            problems.Add($"{group.Key} is assigned to {string.Join(" and ", group.Select(g => g.Command))}.");
        }

        foreach (var (command, key) in settings.Assigned())
        {
            if (key.Modifiers.HasFlag(HotkeyModifiers.Win))
            {
                problems.Add($"{command}: Win combinations belong to Windows.");
            }

            if (key.Vk is Hotkey.VkLButton or Hotkey.VkRButton && key.Modifiers == HotkeyModifiers.None)
            {
                problems.Add($"{command}: a bare left or right click cannot be a hotkey; add a modifier.");
            }
        }

        return problems;
    }
}

/// <summary>What makes playback pause and resume by itself.</summary>
public readonly record struct SessionState(
    bool SecureDesktop,
    bool ScreenSaver,
    bool RemoteMinimised,
    bool OtherVirtualDesktop,
    bool StickyKeysDialog,
    bool ForegroundElevated)
{
    /// <summary>The localisation key of the pause reason (same order as <see cref="PauseReason"/>), or null.</summary>
    public string? PauseKey() =>
        ForegroundElevated ? "Pause.Elevated"
        : SecureDesktop ? "Pause.SecureDesktop"
        : ScreenSaver ? "Pause.ScreenSaver"
        : RemoteMinimised ? "Pause.RemoteMinimised"
        : OtherVirtualDesktop ? "Pause.VirtualDesktop"
        : StickyKeysDialog ? "Pause.StickyKeys"
        : null;
    /// <summary>The reason to pause, or null when playback may go on. The elevated foreground comes first: input would not arrive.</summary>
    public string? PauseReason() =>
        ForegroundElevated ? "A window with higher privileges (administrator) is in front."
        : SecureDesktop ? "The secure desktop (UAC prompt, lock or sign-in screen) is shown."
        : ScreenSaver ? "The screen saver is running."
        : RemoteMinimised ? "The remote desktop window is minimised."
        : OtherVirtualDesktop ? "The target window is on another virtual desktop."
        : StickyKeysDialog ? "The Sticky Keys dialog is open."
        : null;
}

/// <summary>Integrity levels as Windows reports them (SECURITY_MANDATORY_*_RID).</summary>
public static class IntegrityLevel
{
    public const int Low = 0x1000;
    public const int Medium = 0x2000;
    public const int High = 0x3000;
    public const int System = 0x4000;

    /// <summary>True when input to the foreground process would be blocked by UIPI. An unreadable level counts as higher (fail-safe).</summary>
    public static bool IsHigher(int own, int? foreground) => foreground is not { } fg || fg > own;
}

/// <summary>Our own priority and EcoQoS state at playback start.</summary>
public static class ThrottleReport
{
    public const int NormalPriorityClass = 0x20;
    public const int IdlePriorityClass = 0x40;
    public const int BelowNormalPriorityClass = 0x4000;

    public static IReadOnlyList<string> Explain(int priorityClass, bool ecoQos)
    {
        var lines = new List<string>();
        if (priorityClass is IdlePriorityClass or BelowNormalPriorityClass)
        {
            lines.Add("The program runs at low priority, so playback timing can suffer. If Process Lasso is installed: exclude ReTasked from ProBalance and set its priority class to Normal.");
        }

        if (ecoQos)
        {
            lines.Add("Windows runs the program in Efficiency mode (EcoQoS). Turn it off in Task Manager (Details, right-click ReTasked, Efficiency mode) or in Process Lasso (Efficiency Mode: Always Off for ReTasked and its helper).");
        }

        return lines;
    }
}

/// <summary>UI-thread watchdog: the UI answers a ping by updating the heartbeat; no answer for longer than the timeout during playback = stop.</summary>
public sealed class UiWatchdogPolicy(long frequency, int timeoutMs = 5000)
{
    public long TimeoutTicks { get; } = frequency * timeoutMs / 1000;

    public bool IsHung(long now, long lastHeartbeat) => now - lastHeartbeat > TimeoutTicks;
}

/// <summary>The mouse-into-a-corner failsafe: the cursor within <see cref="Margin"/> pixels of a monitor corner where it cannot go further
/// in either direction (no neighbouring monitor there), so a cursor crossing between monitors never triggers it.</summary>
public static class CornerRule
{
    public const int Margin = 2;

    public static bool InCorner(int x, int y, IReadOnlyList<Model.PixelRect> monitors)
    {
        foreach (var m in monitors)
        {
            if (!m.Contains(x, y))
            {
                continue;
            }

            var left = x < m.X + Margin;
            var right = x >= m.Right - Margin;
            var top = y < m.Y + Margin;
            var bottom = y >= m.Bottom - Margin;
            if (!((left || right) && (top || bottom)))
            {
                return false;
            }

            var outX = left ? m.X - 1 : m.Right;
            var outY = top ? m.Y - 1 : m.Bottom;
            return !monitors.Any(o => o.Contains(outX, y)) && !monitors.Any(o => o.Contains(x, outY));
        }

        return false;
    }
}