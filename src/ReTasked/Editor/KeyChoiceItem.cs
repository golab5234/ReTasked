using System.Windows.Input;
using ReTasked.Core.Model;

namespace ReTasked.Editor;

internal sealed record KeyChoiceItem(int Vk, int Scan, bool Extended)
{
    public static KeyChoiceItem From(int vk, int scan, bool extended)
    {
        vk = vk switch
        {
            0x10 => scan == 0x36 ? 0xA1 : 0xA0,
            0x11 => extended ? 0xA3 : 0xA2,
            0x12 => extended ? 0xA5 : 0xA4,
            _ => vk,
        };
        return new(vk, scan, extended && vk != 0xA1);
    }

    public override string ToString() => Vk switch
    {
        13 when Extended => "Num Enter",
        0xA0 => "Left Shift", 0xA1 => "Right Shift", 0xA2 => "Left Ctrl", 0xA3 => "Right Ctrl",
        0xA4 => "Left Alt", 0xA5 => "Right Alt / AltGr", 0x5B => "Left Win", 0x5C => "Right Win",
        >= 0x21 and <= 0x28 or 0x2D or 0x2E when !Extended && Scan != 0 => "Num " + MacroPreview.KeyName(Vk),
        _ => MacroPreview.KeyName(Vk) is var name && name.StartsWith("0x", StringComparison.Ordinal)
            ? KeyInterop.KeyFromVirtualKey(Vk).ToString() : name,
    };

    public static IEnumerable<KeyChoiceItem> Names()
    {
        yield return new(13, 28, true);
        for (int vk = 8; vk < 255; vk++)
        {
            if (vk is 0x10 or 0x11 or 0x12 || KeyInterop.KeyFromVirtualKey(vk) == Key.None) { continue; }
            yield return new(vk, 0, vk is >= 0x21 and <= 0x28 or 0x2C or 0x2D or 0x2E
                or 0x5B or 0x5C or 0x5D or 0x6F or 0x90 or 0xA3 or 0xA5);
        }
    }
}
