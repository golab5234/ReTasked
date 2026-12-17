using System.Runtime.InteropServices;

namespace ReTasked.Platform.Native;

internal static unsafe partial class Dwmapi
{
    public const uint UseImmersiveDarkMode = 20;

    [LibraryImport("dwmapi.dll")]
    public static partial int DwmSetWindowAttribute(nint hwnd, uint attribute, int* value, uint size);
}
