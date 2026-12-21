using System.Runtime.InteropServices;
using ReTasked.Core.Safety;

namespace ReTasked.Platform.Input;

/// <summary>Readable key names for shortcuts: the common name (F10, PageUp, Num5) and, for keys that only have a code, the name
/// the keyboard layout gives (GetKeyNameText), so the user never sees a number.</summary>
public static unsafe partial class KeyNames
{
    public static string Display(int vk)
    {
        var name = HotkeyText.KeyName(vk);
        if (!name.StartsWith("0x", StringComparison.Ordinal))
        {
            return name;
        }

        var scan = MapVirtualKeyW((uint)vk, 0);
        if (scan == 0)
        {
            return name;
        }

        var buffer = stackalloc char[64];
        var n = GetKeyNameTextW((int)(scan << 16), buffer, 64);
        return n > 0 ? new string(buffer, 0, n) : name;
    }

    [LibraryImport("user32.dll")]
    private static partial uint MapVirtualKeyW(uint code, uint mapType);

    [LibraryImport("user32.dll")]
    private static partial int GetKeyNameTextW(int lParam, char* buffer, int size);
}
