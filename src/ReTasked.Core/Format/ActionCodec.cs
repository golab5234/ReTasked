using System.Text.Json.Nodes;
using ReTasked.Core.Model;

namespace ReTasked.Core.Format;

/// <summary>Maps actions to and from their macro.json objects. Key order is fixed; unknown keys follow the known ones.</summary>
internal static class ActionCodec
{
    private static readonly HashSet<string> KeyKeys = ["type", "t", "vk", "sc", "ext", "down"];
    private static readonly HashSet<string> MoveKeys = ["type", "t", "x", "y", "mon", "nx", "ny", "space", "wnx", "wny"];
    private static readonly HashSet<string> ButtonKeys = ["type", "t", "button", "down", "x", "y", "mon", "nx", "ny", "space", "wnx", "wny"];
    private static readonly HashSet<string> WheelKeys = ["type", "t", "delta", "horizontal"];
    private static readonly HashSet<string> DeltaKeys = ["type", "t", "dx", "dy"];
    private static readonly HashSet<string> PixelKeys = ["type", "t", "critical", "x", "y", "color", "tolerance", "timeoutMs", "onTimeout", "hdr", "monitor"];

    private static readonly HashSet<string> TextKeys = ["type", "t", "critical", "text"];

    /// <summary>Type name of typed text, always critical: an older version refuses to play instead of leaving the text out.</summary>
    public const string TypeTextType = "typeText";

    private static readonly HashSet<string> WindowMoveKeys = ["type", "t", "critical", "win", "ox", "oy"];
    private static readonly HashSet<string> WindowButtonKeys = ["type", "t", "critical", "button", "down", "win", "ox", "oy"];

    /// <summary>Moves and buttons inside a window: types of their own and always critical, because an older version would play the "client"
    /// space of a normal move as a screen position.</summary>
    public const string WindowMoveType = "windowMove";
    public const string WindowButtonType = "windowButton";

    /// <summary>Type name of the pixel wait. It is always written with "critical": true, so an older version refuses to play the macro
    /// instead of silently skipping the wait.</summary>
    public const string PixelWaitType = "waitPixel";

    public static JsonObject ToJson(MacroAction action, Func<MonitorInfo, int> monitorIndex, Func<WindowRef, int> windowIndex)
    {
        JsonObject o;
        switch (action)
        {
            case UnknownAction u:
                return (JsonObject)u.Raw.DeepClone();
            case KeyAction k:
                o = new JsonObject { ["type"] = "key", ["t"] = k.TimeUs, ["vk"] = k.Vk, ["sc"] = k.ScanCode, ["ext"] = k.Extended, ["down"] = k.Down };
                break;
            case MouseMoveAction { Target.InWindow: { } at } m:
                o = new JsonObject { ["type"] = WindowMoveType, ["t"] = m.TimeUs, ["critical"] = true };
                WriteWindowPoint(o, at, windowIndex);
                break;
            case MouseButtonAction { Target.InWindow: { } at } b:
                o = new JsonObject { ["type"] = WindowButtonType, ["t"] = b.TimeUs, ["critical"] = true, ["button"] = ButtonName(b.Button), ["down"] = b.Down };
                WriteWindowPoint(o, at, windowIndex);
                break;
            case MouseMoveAction m:
                o = new JsonObject { ["type"] = "move", ["t"] = m.TimeUs };
                WriteTarget(o, m.Target, monitorIndex);
                break;
            case MouseButtonAction b:
                o = new JsonObject { ["type"] = "button", ["t"] = b.TimeUs, ["button"] = ButtonName(b.Button), ["down"] = b.Down };
                WriteTarget(o, b.Target, monitorIndex);
                break;
            case WheelAction w:
                o = new JsonObject { ["type"] = "wheel", ["t"] = w.TimeUs, ["delta"] = w.Delta, ["horizontal"] = w.Horizontal };
                break;
            case MouseDeltaAction d:
                o = new JsonObject { ["type"] = "delta", ["t"] = d.TimeUs, ["dx"] = d.Dx, ["dy"] = d.Dy };
                break;
            case TypeTextAction x:
                o = new JsonObject { ["type"] = TypeTextType, ["t"] = x.TimeUs, ["critical"] = true, ["text"] = x.Text };
                break;
            case PixelWaitAction p:
                o = new JsonObject
                {
                    ["type"] = PixelWaitType,
                    ["t"] = p.TimeUs,
                    ["critical"] = true,
                    ["x"] = p.X,
                    ["y"] = p.Y,
                    ["color"] = p.ColorText,
                    ["tolerance"] = p.Tolerance,
                    ["timeoutMs"] = p.TimeoutMs,
                    ["onTimeout"] = p.OnTimeout == PixelTimeoutAction.Continue ? "continue" : "stop",
                    ["hdr"] = p.Hdr,
                    ["monitor"] = new JsonObject
                    {
                        ["id"] = p.Monitor.Id,
                        ["x"] = p.Monitor.Bounds.X,
                        ["y"] = p.Monitor.Bounds.Y,
                        ["w"] = p.Monitor.Bounds.Width,
                        ["h"] = p.Monitor.Bounds.Height,
                        ["dpi"] = p.Monitor.Dpi,
                        ["primary"] = p.Monitor.Primary,
                    },
                };
                break;
            default:
                throw new ArgumentException("Unsupported action type " + action.GetType().Name, nameof(action));
        }

        if (action.Extra is not null)
        {
            foreach (var (k, v) in action.Extra)
            {
                o[k] = v?.DeepClone();
            }
        }

        return o;
    }

    /// <summary>Longest accepted action time (366 days in microseconds): a hostile "t" near the long range would wrap the playback deadline.</summary>
    public const long MaxTimeUs = 366L * 24 * 3600 * 1_000_000;

    public static MacroAction FromJson(JsonObject o, IReadOnlyList<MonitorInfo> monitors, IReadOnlyList<WindowRef>? windows = null)
    {
        var type = MacroJson.ReadString(o, "type");
        var t = MacroJson.ReadLong(o, "t");
        if (t < 0)
        {
            throw new MacroFormatException("macro.json: an action time \"t\" is negative.");
        }

        if (t > MaxTimeUs)
        {
            throw new MacroFormatException("macro.json: an action time \"t\" is longer than 366 days.");
        }

        return type switch
        {
            "key" => new KeyAction(t, Byte(o, "vk"), Byte(o, "sc"), MacroJson.ReadBool(o, "ext"), MacroJson.ReadBool(o, "down"))
            {
                Extra = MacroJson.Unknown(o, KeyKeys),
            },
            "move" => new MouseMoveAction(t, ReadTarget(o, monitors)) { Extra = MacroJson.Unknown(o, MoveKeys) },
            "button" => new MouseButtonAction(t, ParseButton(MacroJson.ReadString(o, "button")), MacroJson.ReadBool(o, "down"), ReadTarget(o, monitors))
            {
                Extra = MacroJson.Unknown(o, ButtonKeys),
            },
            "wheel" => new WheelAction(t, MacroJson.ReadInt(o, "delta"), MacroJson.ReadBool(o, "horizontal")) { Extra = MacroJson.Unknown(o, WheelKeys) },
            "delta" => new MouseDeltaAction(t, MacroJson.ReadInt(o, "dx"), MacroJson.ReadInt(o, "dy")) { Extra = MacroJson.Unknown(o, DeltaKeys) },
            WindowMoveType => new MouseMoveAction(t, ReadWindowPoint(o, windows)) { Extra = MacroJson.Unknown(o, WindowMoveKeys) },
            WindowButtonType => new MouseButtonAction(t, ParseButton(MacroJson.ReadString(o, "button")), MacroJson.ReadBool(o, "down"), ReadWindowPoint(o, windows))
            {
                Extra = MacroJson.Unknown(o, WindowButtonKeys),
            },
            PixelWaitType => ReadPixelWait(o, t),
            TypeTextType => ReadText(o, t),
            _ => new UnknownAction(t, type, (JsonObject)o.DeepClone(), o["critical"] is JsonValue c && c.GetValueKind() == System.Text.Json.JsonValueKind.True),
        };
    }

    private static TypeTextAction ReadText(JsonObject o, long t)
    {
        string text;
        try
        {
            text = MacroJson.ReadString(o, "text");
        }
        catch (InvalidOperationException e)
        {
            throw new MacroFormatException("macro.json: a text to type has half of a character.", e);
        }

        return TypeTextAction.Problem(text) is { } problem
            ? throw new MacroFormatException("macro.json: a text to type is invalid: " + problem + ".")
            : new TypeTextAction(t, text) { Extra = MacroJson.Unknown(o, TextKeys) };
    }

    private static PixelWaitAction ReadPixelWait(JsonObject o, long t)
    {
        if (o["monitor"] is not JsonObject m)
        {
            throw new MacroFormatException("macro.json: a pixel wait has no monitor.");
        }

        var monitor = MacroReader.ReadMonitor(m);
        var x = MacroJson.ReadInt(o, "x");
        var y = MacroJson.ReadInt(o, "y");
        if (!PixelWaitAction.TryParseColor(MacroJson.ReadString(o, "color"), out var rgb))
        {
            throw new MacroFormatException("macro.json: a pixel wait has an invalid colour.");
        }

        var tolerance = MacroJson.ReadInt(o, "tolerance");
        var timeout = MacroJson.ReadInt(o, "timeoutMs");
        if (PixelWaitAction.Problem(x, y, monitor, rgb, tolerance, timeout) is { } problem)
        {
            throw new MacroFormatException("macro.json: a pixel wait is invalid: " + problem + ".");
        }

        var onTimeout = MacroJson.ReadString(o, "onTimeout") switch
        {
            "stop" => PixelTimeoutAction.Stop,
            "continue" => PixelTimeoutAction.Continue,
            _ => throw new MacroFormatException("macro.json: a pixel wait has an unknown time-limit action."),
        };
        return new PixelWaitAction(t, x, y, monitor, rgb, tolerance, timeout, onTimeout, MacroJson.ReadBool(o, "hdr")) { Extra = MacroJson.Unknown(o, PixelKeys) };
    }

    private static int Byte(JsonObject o, string key)
    {
        var v = MacroJson.ReadInt(o, key);
        return v is >= 0 and <= 0xFF ? v : throw new MacroFormatException($"macro.json: \"{key}\" is out of range.");
    }

    private static void WriteTarget(JsonObject o, MouseTarget t, Func<MonitorInfo, int> monitorIndex)
    {
        o["x"] = t.X;
        o["y"] = t.Y;
        o["mon"] = monitorIndex(t.Monitor);
        o["nx"] = t.Nx;
        o["ny"] = t.Ny;
        if (t.Space != CoordSpace.Screen)
        {
            o["space"] = t.Space == CoordSpace.Client ? "client" : "window";
            o["wnx"] = t.WindowNx;
            o["wny"] = t.WindowNy;
        }
    }

    private static void WriteWindowPoint(JsonObject o, WindowPoint at, Func<WindowRef, int> windowIndex)
    {
        o["win"] = windowIndex(at.Window);
        o["ox"] = at.X;
        o["oy"] = at.Y;
    }

    private static MouseTarget ReadWindowPoint(JsonObject o, IReadOnlyList<WindowRef>? windows)
    {
        var win = MacroJson.ReadInt(o, "win");
        if (windows is null || win < 0 || win >= windows.Count)
        {
            throw new MacroFormatException("macro.json: a mouse action refers to a window that is not listed.");
        }

        var x = MacroJson.ReadInt(o, "ox");
        var y = MacroJson.ReadInt(o, "oy");
        return x is < -WindowPoint.MaxOffset or > WindowPoint.MaxOffset || y is < -WindowPoint.MaxOffset or > WindowPoint.MaxOffset
            ? throw new MacroFormatException("macro.json: a position inside a window is out of range.")
            : MouseTarget.ForWindow(new WindowPoint(windows[win], x, y));
    }

    private static MouseTarget ReadTarget(JsonObject o, IReadOnlyList<MonitorInfo> monitors)
    {
        var mon = MacroJson.ReadInt(o, "mon");
        if (mon < 0 || mon >= monitors.Count)
        {
            throw new MacroFormatException("macro.json: a mouse action refers to a monitor that is not listed.");
        }

        var space = MacroJson.TryString(o, "space") switch
        {
            null when o["space"] is null => CoordSpace.Screen,
            "client" => CoordSpace.Client,
            "window" => CoordSpace.Window,
            _ => throw new MacroFormatException("macro.json: unknown coordinate space."),
        };
        double? wnx = null, wny = null;
        if (space != CoordSpace.Screen)
        {
            wnx = MacroJson.ReadDouble(o, "wnx");
            wny = MacroJson.ReadDouble(o, "wny");
        }

        return new MouseTarget(MacroJson.ReadInt(o, "x"), MacroJson.ReadInt(o, "y"), monitors[mon], MacroJson.ReadDouble(o, "nx"), MacroJson.ReadDouble(o, "ny"), space, wnx, wny);
    }

    private static string ButtonName(MouseButton b) => b switch
    {
        MouseButton.Left => "left",
        MouseButton.Right => "right",
        MouseButton.Middle => "middle",
        MouseButton.X1 => "x1",
        _ => "x2",
    };

    private static MouseButton ParseButton(string s) => s switch
    {
        "left" => MouseButton.Left,
        "right" => MouseButton.Right,
        "middle" => MouseButton.Middle,
        "x1" => MouseButton.X1,
        "x2" => MouseButton.X2,
        _ => throw new MacroFormatException("macro.json: unknown mouse button \"" + s + "\"."),
    };
}
