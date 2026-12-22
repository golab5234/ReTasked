using System.Globalization;
using System.Text.Json.Nodes;
using ReTasked.Core.Model;

namespace ReTasked.Core.Safety;

public enum HotkeyProblemKind
{
    /// <summary>The same shortcut belongs to another command.</summary>
    Duplicate,

    /// <summary>The Pause key pauses keyboard recording and is never a shortcut.</summary>
    PauseKey,

    /// <summary>Win combinations belong to Windows.</summary>
    Win,

    /// <summary>Ctrl+Alt is how Windows reports AltGr (Polish letters).</summary>
    CtrlAlt,

    /// <summary>A key that types a character (letter, digit, punctuation), alone or with Shift.</summary>
    TypingKey,

    /// <summary>Space, Enter, Tab or Esc.</summary>
    ReservedKey,

    /// <summary>Ctrl, Shift, Alt or Win alone.</summary>
    ModifierOnly,

    /// <summary>A code that is no real key (unassigned, reserved, IME process key, injected-packet key): it could never be pressed.</summary>
    UnknownKey,

    /// <summary>Mouse buttons are not shortcuts.</summary>
    Mouse,

    /// <summary>The stop key must fire whatever is held, so it is a single key.</summary>
    StopWithModifiers,

    /// <summary>The key of the stop shortcut is used in another shortcut.</summary>
    StopKeyReused,
}

public sealed record HotkeyProblem(HotkeyCommand Command, HotkeyProblemKind Kind, HotkeyCommand? Other = null);

public enum HotkeyWarning
{
    /// <summary>Windows reserves F12 for the debugger: it cannot be registered, only the hook sees it.</summary>
    F12Reserved,

    /// <summary>No stop key: the screen-corner stop is forced on.</summary>
    StopDisabled,
}

public static partial class HotkeyRules
{
    private const int VkPause = 0x13;

    /// <summary>Every rule broken by the configuration, with the command it belongs to (first problem of each key, then the cross checks).</summary>
    public static IReadOnlyList<HotkeyProblem> Check(HotkeySettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var problems = new List<HotkeyProblem>();
        var assigned = settings.Assigned().ToList();
        foreach (var (command, key) in assigned)
        {
            if (KeyProblem(command, key) is { } kind)
            {
                problems.Add(new HotkeyProblem(command, kind));
            }
        }

        foreach (var (command, key) in assigned)
        {
            if (problems.Any(p => p.Command == command))
            {
                continue;
            }

            var twin = assigned.FirstOrDefault(a => a.Command != command && a.Key == key);
            if (twin != default)
            {
                problems.Add(new HotkeyProblem(command, HotkeyProblemKind.Duplicate, twin.Command));
            }
            else if (command != HotkeyCommand.EmergencyStop && settings.EmergencyStop is { } stop && key.Vk == stop.Vk)
            {
                problems.Add(new HotkeyProblem(command, HotkeyProblemKind.StopKeyReused, HotkeyCommand.EmergencyStop));
            }
        }

        return problems;
    }

    /// <summary>The problem of one shortcut on its own, or null.</summary>
    public static HotkeyProblemKind? KeyProblem(HotkeyCommand command, Hotkey key)
    {
        var vk = key.Vk;
        var mods = key.Modifiers;
        if (vk is 0x01 or 0x02 or 0x04 or 0x05 or 0x06)
        {
            return HotkeyProblemKind.Mouse;
        }

        if (!IsRealKey(vk))
        {
            return HotkeyProblemKind.UnknownKey;
        }

        if (mods.HasFlag(HotkeyModifiers.Win))
        {
            return HotkeyProblemKind.Win;
        }

        if (mods.HasFlag(HotkeyModifiers.Control) && mods.HasFlag(HotkeyModifiers.Alt))
        {
            return HotkeyProblemKind.CtrlAlt;
        }

        if (vk is 0x10 or 0x11 or 0x12 or >= 0xA0 and <= 0xA5 or 0x5B or 0x5C)
        {
            return HotkeyProblemKind.ModifierOnly;
        }

        if (vk == VkPause)
        {
            return HotkeyProblemKind.PauseKey;
        }

        if (vk is 0x20 or 0x0D or 0x09 or 0x1B)
        {
            return HotkeyProblemKind.ReservedKey;
        }

        if (IsTypingKey(vk) && (mods & ~HotkeyModifiers.Shift) == HotkeyModifiers.None)
        {
            return HotkeyProblemKind.TypingKey;
        }

        return command == HotkeyCommand.EmergencyStop && mods != HotkeyModifiers.None ? HotkeyProblemKind.StopWithModifiers : null;
    }

    /// <summary>False for codes Windows leaves unassigned or reserved, the IME process key (0xE5), the packet key (0xE7) and NONAME (0xFC).</summary>
    private static bool IsRealKey(int vk) =>
        vk is > 0 and < 0xFF
        and not (0x07 or 0x0A or 0x0B or 0x0E or 0x0F or 0x16 or 0x1A or (>= 0x3A and <= 0x40) or 0x5E or (>= 0x88 and <= 0x8F)
            or (>= 0x97 and <= 0x9F) or 0xB8 or 0xB9 or (>= 0xC1 and <= 0xDA) or 0xE0 or 0xE5 or 0xE7 or 0xE8 or 0xFC);

    /// <summary>Why <paramref name="key"/> cannot start a macro: a key rule, or a shortcut of the program (Other). Null = it can.</summary>
    public static HotkeyProblem? MacroProblem(Hotkey key, HotkeySettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (KeyProblem(HotkeyCommand.Play, key) is { } kind)
        {
            return new HotkeyProblem(HotkeyCommand.Play, kind);
        }

        var twin = settings.Assigned().FirstOrDefault(a => a.Key == key);
        if (twin != default)
        {
            return new HotkeyProblem(HotkeyCommand.Play, HotkeyProblemKind.Duplicate, twin.Command);
        }

        return settings.EmergencyStop is { } stop && key.Vk == stop.Vk
            ? new HotkeyProblem(HotkeyCommand.Play, HotkeyProblemKind.StopKeyReused, HotkeyCommand.EmergencyStop)
            : null;
    }

    /// <summary>The first macro shortcut that a program configuration would take, or null.</summary>
    public static Hotkey? MacroConflict(HotkeySettings settings, IEnumerable<Hotkey> macros)
    {
        ArgumentNullException.ThrowIfNull(macros);
        return macros.Where(m => MacroProblem(m, settings) is not null).Select(m => (Hotkey?)m).FirstOrDefault();
    }

    public static IReadOnlyList<HotkeyWarning> Warnings(HotkeySettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var warnings = new List<HotkeyWarning>();
        if (settings.Assigned().Any(a => a.Key.Vk == Hotkey.VkF12))
        {
            warnings.Add(HotkeyWarning.F12Reserved);
        }

        if (settings.EmergencyStop is null)
        {
            warnings.Add(HotkeyWarning.StopDisabled);
        }

        return warnings;
    }

    private static bool IsTypingKey(int vk) =>
        vk is >= 0x30 and <= 0x39 or >= 0x41 and <= 0x5A or >= 0x60 and <= 0x6F or >= 0xBA and <= 0xC0 or >= 0xDB and <= 0xDF or 0xE2;
}

/// <summary>Invariant text of a shortcut ("Ctrl+Shift+F10"), used in settings.json and as the fallback display name.</summary>
public static class HotkeyText
{
    private static readonly string[] Names = BuildNames();
    private static readonly Dictionary<string, int> Vks = Enumerable.Range(1, 254)
        .Where(vk => !Names[vk].StartsWith("0x", StringComparison.Ordinal)).ToDictionary(vk => Names[vk], vk => vk, StringComparer.OrdinalIgnoreCase);

    public static string Format(Hotkey key) => Format(key, KeyName);

    /// <summary>The key names shown to the user (the app sets a layout-aware one at start); <see cref="Hotkey.ToString"/> uses it.</summary>
    public static Func<int, string> DisplayName { get; set; } = KeyName;

    public static string Display(Hotkey key) => Format(key, DisplayName);

    /// <summary>Modifiers in a fixed order (Ctrl, Alt, Shift, Win) and the key named by <paramref name="keyName"/>.</summary>
    public static string Format(Hotkey key, Func<int, string> keyName)
    {
        ArgumentNullException.ThrowIfNull(keyName);
        var parts = new List<string>();
        if (key.Modifiers.HasFlag(HotkeyModifiers.Control))
        {
            parts.Add("Ctrl");
        }

        if (key.Modifiers.HasFlag(HotkeyModifiers.Alt))
        {
            parts.Add("Alt");
        }

        if (key.Modifiers.HasFlag(HotkeyModifiers.Shift))
        {
            parts.Add("Shift");
        }

        if (key.Modifiers.HasFlag(HotkeyModifiers.Win))
        {
            parts.Add("Win");
        }

        parts.Add(keyName(key.Vk));
        return string.Join("+", parts);
    }

    /// <summary>The invariant key name: the common name when only one key has it, otherwise 0xNN.</summary>
    public static string KeyName(int vk) => vk is > 0 and < 255 ? Names[vk] : "0x" + vk.ToString("X2", CultureInfo.InvariantCulture);

    public static Hotkey? Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        var parts = text.Split('+');
        var mods = HotkeyModifiers.None;
        foreach (var p in parts[..^1])
        {
            var m = p.Trim().ToUpperInvariant() switch
            {
                "CTRL" => HotkeyModifiers.Control,
                "ALT" => HotkeyModifiers.Alt,
                "SHIFT" => HotkeyModifiers.Shift,
                "WIN" => HotkeyModifiers.Win,
                _ => HotkeyModifiers.None,
            };
            if (m == HotkeyModifiers.None || mods.HasFlag(m))
            {
                return null;
            }

            mods |= m;
        }

        var token = parts[^1].Trim();
        if (Vks.TryGetValue(token, out var vk))
        {
            return new Hotkey(vk, mods);
        }

        return token.Length == 4 && token.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
            && int.TryParse(token.AsSpan(2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out vk) && vk is > 0 and < 255
            ? new Hotkey(vk, mods)
            : null;
    }

    private static string[] BuildNames()
    {
        var names = new string[255];
        var raw = Enumerable.Range(0, 255).Select(MacroPreview.KeyName).ToArray();
        for (var vk = 0; vk < 255; vk++)
        {
            var unique = raw.Count(n => n == raw[vk]) == 1 && raw[vk] is not ("Ctrl" or "Alt" or "Shift" or "Win");
            names[vk] = unique ? raw[vk] : "0x" + vk.ToString("X2", CultureInfo.InvariantCulture);
        }

        return names;
    }
}

/// <summary>The "hotkeys" object of settings.json: a missing entry is the default, null is switched off, an unreadable entry is the
/// default (and reported), and a set that breaks the rules is replaced by the defaults as a whole. Nothing here touches other settings.</summary>
public static class HotkeyStore
{
    public static IReadOnlyList<(HotkeyCommand Command, string Name)> Entries { get; } =
    [
        (HotkeyCommand.Record, "record"),
        (HotkeyCommand.Play, "play"),
        (HotkeyCommand.EmergencyStop, "stop"),
        (HotkeyCommand.Open, "open"),
        (HotkeyCommand.Save, "save"),
        (HotkeyCommand.Loop, "loop"),
        (HotkeyCommand.Speed, "speed"),
        (HotkeyCommand.Settings, "settings"),
        (HotkeyCommand.Editor, "editor"),
        (HotkeyCommand.Advanced, "advanced"),
        (HotkeyCommand.KeyboardMode, "keyboardMode"),
        (HotkeyCommand.MoveBar, "moveBar"),
    ];

    public static JsonObject ToJson(HotkeySettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var o = new JsonObject();
        foreach (var (command, name) in Entries)
        {
            o[name] = settings.KeyOf(command) is { } key ? HotkeyText.Format(key) : null;
        }

        return o;
    }

    public static (HotkeySettings Settings, bool Repaired) FromJson(JsonObject? o)
    {
        if (o is null)
        {
            return (HotkeySettings.Default, false);
        }

        var settings = HotkeySettings.Default;
        var repaired = false;
        foreach (var (command, name) in Entries)
        {
            if (!o.TryGetPropertyValue(name, out var value))
            {
                continue;
            }

            if (value is null)
            {
                settings = settings.With(command, null);
            }
            else if (value is JsonValue v && v.TryGetValue<string>(out var text) && HotkeyText.Parse(text) is { } key)
            {
                settings = settings.With(command, key);
            }
            else
            {
                repaired = true;
            }
        }

        return HotkeyRules.Check(settings).Count > 0 ? (HotkeySettings.Default, true) : (settings, repaired);
    }
}
