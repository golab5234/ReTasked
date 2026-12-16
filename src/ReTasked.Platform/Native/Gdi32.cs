using System.Runtime.InteropServices;

namespace ReTasked.Platform.Native;

internal static unsafe partial class Gdi32
{
    [LibraryImport("gdi32.dll", SetLastError = true)]
    public static partial nint CreateBitmap(int nWidth, int nHeight, uint nPlanes, uint nBitCount, void* lpBits);

    [LibraryImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool DeleteObject(nint ho);
}
