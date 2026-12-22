using System.Globalization;

namespace ReTasked.Core.Model;

/// <summary>Counts computed by our own code from the PARSED actions (never from a field in the file), for the preview shown
/// before the first playback of a macro that came from outside.</summary>
public sealed record PreviewSummary(int KeyPresses, int Clicks, int Moves, int WindowSwitchKeys, int UnknownActions, bool HasCriticalUnknown, long DurationUs, int PixelWaits = 0, int TypedCharacters = 0);

/// <summary>A faithful, line-per-action listing of a macro and its summary.</summary>
public static class MacroPreview
{
    private const int VkTab = 0x09;
    private const int VkMenu = 0x12;
    private const int VkLMenu = 0xA4;
    private const int VkRMenu = 0xA5;
    private const int VkLWin = 0x5B;
    private const int VkRWin = 0x5C;
    private const int VkEscape = 0x1B;
    private const int VkF4 = 0x73;

    public static PreviewSummary Summarise(IReadOnlyList<MacroAction> actions)
    {
        ArgumentNullException.ThrowIfNull(actions);
        int keys = 0, clicks = 0, moves = 0, switches = 0, unknown = 0, pixels = 0, typed = 0;
        var critical = false;
        var altDown = false;
        foreach (var a in actions)
        {
            switch (a)
            {
                case KeyAction k:
                    if (k.Vk is VkMenu or VkLMenu or VkRMenu)
                    {
                        altDown = k.Down;
                    }

                    if (k.Down)
                    {
                        keys++;
                        // Win key, Alt+Tab, Alt+Esc and Alt+F4 switch or close windows: the macro may act outside the target window.
                        if (k.Vk is VkLWin or VkRWin || (altDown && k.Vk is VkTab or VkEscape or VkF4))
                        {
                            switches++;
                        }
                    }

                    break;
                case MouseButtonAction b when b.Down:
                    clicks++;
                    break;
                case MouseMoveAction or MouseDeltaAction:
                    moves++;
                    break;
                case UnknownAction u:
                    unknown++;
                    critical |= u.Critical;
                    break;
                case PixelWaitAction:
                    pixels++;
                    break;
                case TypeTextAction x:
                    typed += x.Text.Length;
                    break;
            }
        }

        return new PreviewSummary(keys, clicks, moves, switches, unknown, critical, actions.Count == 0 ? 0 : actions[^1].TimeUs, pixels, typed);
    }

    /// <summary>The preview of the whole macro, action by action; a typed text goes on in as many lines as it needs, never shortened.</summary>
    public static IEnumerable<string> Lines(IReadOnlyList<MacroAction> actions)
    {
        ArgumentNullException.ThrowIfNull(actions);
        var game = Playback.ActionTranslator.IsGameMode(actions);
        foreach (var a in actions)
        {
            yield return Describe(a, game);
            if (a is TypeTextAction x)
            {
                foreach (var line in TypeTextAction.Visible(x.Text, 80))
                {
                    yield return "        " + line;
                }
            }
        }
    }

    public static string Describe(MacroAction action) => Describe(action, false);

    public static string Describe(MacroAction action, bool gameMode)
    {
        ArgumentNullException.ThrowIfNull(action);
        var t = (action.TimeUs / 1_000_000.0).ToString("0.000", CultureInfo.InvariantCulture) + " s  ";
        return t + action switch
        {
            KeyAction k => "key " + KeyName(k.Vk) + (k.Down ? " down" : " up"),
            MouseButtonAction b => "mouse " + b.Button.ToString().ToLowerInvariant() + (b.Down ? " down" : " up") + " at " + (gameMode ? "cursor" : Point(b.Target)),
            MouseMoveAction m => "move to " + Point(m.Target),
            MouseDeltaAction d => string.Create(CultureInfo.InvariantCulture, $"move by {d.Dx}, {d.Dy} (game mode)"),
            WheelAction w => string.Create(CultureInfo.InvariantCulture, $"{(w.Horizontal ? "horizontal wheel" : "wheel")} {w.Delta}"),
            PixelWaitAction p => string.Create(
                CultureInfo.InvariantCulture,
                $"wait for colour {p.ColorText} (+-{p.Tolerance}) at ({p.X}, {p.Y}), up to {p.TimeoutMs / 1000.0:0.#} s, then {(p.OnTimeout == PixelTimeoutAction.Stop ? "stop" : "continue")}"),
            TypeTextAction x => string.Create(CultureInfo.InvariantCulture, $"type text ({x.Text.Length} characters):"),
            UnknownAction u => "unknown action \"" + u.Type + "\"" + (u.Critical ? " (critical: playback refused)" : " (skipped)"),
            _ => action.GetType().Name,
        };
    }

    public static string KeyName(int vk) => vk switch
    {
        >= 0x30 and <= 0x39 or >= 0x41 and <= 0x5A => ((char)vk).ToString(),
        >= 0x70 and <= 0x87 => "F" + (vk - 0x6F).ToString(CultureInfo.InvariantCulture),
        >= 0x60 and <= 0x69 => "Num" + (vk - 0x60).ToString(CultureInfo.InvariantCulture),
        0x08 => "Backspace",
        VkTab => "Tab",
        0x0D => "Enter",
        0x10 or 0xA0 or 0xA1 => "Shift",
        0x11 or 0xA2 or 0xA3 => "Ctrl",
        VkMenu or VkLMenu => "Alt",
        VkRMenu => "AltGr",
        0x13 => "Pause",
        0x14 => "CapsLock",
        VkEscape => "Esc",
        0x20 => "Space",
        0x21 => "PageUp",
        0x22 => "PageDown",
        0x23 => "End",
        0x24 => "Home",
        0x25 => "Left",
        0x26 => "Up",
        0x27 => "Right",
        0x28 => "Down",
        0x2C => "PrintScreen",
        0x2D => "Insert",
        0x2E => "Delete",
        VkLWin or VkRWin => "Win",
        0x5D => "Menu",
        _ => "0x" + vk.ToString("X2", CultureInfo.InvariantCulture),
    };

    private static string Point(MouseTarget t) => t.InWindow is { } w
        ? string.Create(CultureInfo.InvariantCulture, $"({w.X}, {w.Y}) in window {w.Window}{(w.Inside ? string.Empty : ", outside its content")}")
        : string.Create(CultureInfo.InvariantCulture, $"({t.X}, {t.Y})");
}
