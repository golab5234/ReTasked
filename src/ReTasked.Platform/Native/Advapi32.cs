using System.Runtime.InteropServices;

namespace ReTasked.Platform.Native;

internal static unsafe partial class Advapi32
{
    public const uint TokenQuery = 0x0008;
    public const int TokenIntegrityLevel = 25;

    [LibraryImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool OpenProcessToken(nint processHandle, uint desiredAccess, out nint tokenHandle);

    [LibraryImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool GetTokenInformation(nint tokenHandle, int tokenInformationClass, void* tokenInformation, uint tokenInformationLength, out uint returnLength);

    [LibraryImport("advapi32.dll")]
    public static partial byte* GetSidSubAuthorityCount(nint pSid);

    [LibraryImport("advapi32.dll")]
    public static partial uint* GetSidSubAuthority(nint pSid, uint nSubAuthority);
}
