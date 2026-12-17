using System.Runtime.InteropServices;

namespace ReTasked.Platform.Native;

internal static partial class User32
{
    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool IsHungAppWindow(nint hWnd);
}
