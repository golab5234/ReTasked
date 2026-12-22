using System.Runtime.InteropServices;
using ReTasked.Core.Playback;
using ReTasked.Core.Safety;
using ReTasked.Platform.Native;

namespace ReTasked.Platform.Safety;

/// <summary>Reads what must pause playback: an elevated foreground window (UIPI), the secure desktop, the screen
/// saver, a minimised remote-desktop session, the target window on another virtual desktop and the Sticky Keys dialog. Refreshed by
/// <see cref="SafetyPoller"/>; the playback thread reads the cached state through <see cref="IPauseSource"/> (a localisation key).</summary>
public sealed unsafe class SessionGuard : IPauseSource
{
    private readonly int _ownIntegrity = IntegrityOf(Environment.ProcessId) ?? IntegrityLevel.Medium;
    private volatile string? _reason;

    /// <summary>The window the macro plays into (the foreground window at playback start); 0 = skip the virtual-desktop check.</summary>
    public nint TargetWindow { get; set; }

    public SessionState State { get; private set; }

    public int OwnIntegrity => _ownIntegrity;

    public string? PauseReason() => _reason;

    /// <summary>True while the elevated input helper is connected: it can send to elevated windows, so they do not pause playback.</summary>
    public bool ElevatedAllowed { get; set; }

    public void Refresh()
    {
        var state = Read(TargetWindow, _ownIntegrity);
        State = ElevatedAllowed ? state with { ForegroundElevated = false } : state;
        _reason = State.PauseKey();
    }

    /// <summary>The integrity level (SECURITY_MANDATORY_*_RID) of a process, null when it cannot be read.</summary>
    public static int? IntegrityOf(int processId)
    {
        var process = Kernel32.OpenProcess(Kernel32.ProcessQueryLimitedInformation, false, (uint)processId);
        if (process == 0)
        {
            return null;
        }

        try
        {
            if (!Advapi32.OpenProcessToken(process, Advapi32.TokenQuery, out var token))
            {
                return null;
            }

            try
            {
                var buffer = stackalloc byte[128];
                if (!Advapi32.GetTokenInformation(token, Advapi32.TokenIntegrityLevel, buffer, 128, out _))
                {
                    return null;
                }

                var sid = *(nint*)buffer; // TOKEN_MANDATORY_LABEL.Label.Sid
                var count = *Advapi32.GetSidSubAuthorityCount(sid);
                return count == 0 ? null : (int)*Advapi32.GetSidSubAuthority(sid, (uint)(count - 1));
            }
            finally
            {
                Kernel32.CloseHandle(token);
            }
        }
        finally
        {
            Kernel32.CloseHandle(process);
        }
    }

    public static SessionState Read(nint target, int ownIntegrity)
    {
        var foreground = User32.GetForegroundWindow();
        var inputDesktop = InputDesktopName();
        var remote = User32.GetSystemMetrics(User32.SmRemoteSession) != 0;
        var secure = inputDesktop is null || !string.Equals(inputDesktop, "Default", StringComparison.OrdinalIgnoreCase);
        // A minimised RDP client stops rendering the session: no input desktop and no foreground window (heuristic).
        var remoteMinimised = remote && (inputDesktop is null || foreground == 0);
        var elevated = false;
        var sticky = false;
        if (foreground != 0)
        {
            User32.GetWindowThreadProcessId(foreground, out var pid);
            if (pid != 0 && pid != Environment.ProcessId)
            {
                elevated = IntegrityLevel.IsHigher(ownIntegrity, IntegrityOf((int)pid));
                sticky = string.Equals(ImageName(pid), "sethc.exe", StringComparison.OrdinalIgnoreCase);
            }
        }

        return new SessionState(
            secure && !remoteMinimised,
            ScreenSaverRunning(),
            remoteMinimised,
            target != 0 && !VirtualDesktops.IsOnCurrent(target),
            sticky,
            elevated);
    }

    private static bool ScreenSaverRunning()
    {
        int running = 0;
        return User32.SystemParametersInfoW(User32.SpiGetScreenSaverRunning, 0, &running, 0) && running != 0;
    }

    /// <summary>The name of the desktop that receives input ("Default" normally, "Winlogon" for UAC/lock), null when it cannot be opened.</summary>
    private static string? InputDesktopName()
    {
        var desk = User32.OpenInputDesktop(0, false, User32.DesktopReadObjects);
        if (desk == 0)
        {
            return null;
        }

        try
        {
            var name = stackalloc char[64];
            return User32.GetUserObjectInformationW(desk, User32.UoiName, name, 128, out _) ? new string(name) : null;
        }
        finally
        {
            User32.CloseDesktop(desk);
        }
    }

    internal static string? ImageName(uint pid)
    {
        var process = Kernel32.OpenProcess(Kernel32.ProcessQueryLimitedInformation, false, pid);
        if (process == 0)
        {
            return null;
        }

        try
        {
            var path = stackalloc char[520];
            uint size = 520;
            return Kernel32.QueryFullProcessImageNameW(process, 0, path, ref size) ? Path.GetFileName(new string(path, 0, (int)size)) : null;
        }
        finally
        {
            Kernel32.CloseHandle(process);
        }
    }
}

/// <summary>IVirtualDesktopManager (documented shell API) for "is the target window on the current virtual desktop".</summary>
internal static class VirtualDesktops
{
    [ThreadStatic]
    private static IVirtualDesktopManager? t_manager;

    public static bool IsOnCurrent(nint hwnd)
    {
        try
        {
            t_manager ??= (IVirtualDesktopManager)new VirtualDesktopManagerClass();
            return t_manager.IsWindowOnCurrentVirtualDesktop(hwnd, out var on) != 0 || on != 0;
        }
        catch (COMException)
        {
            return true; // unknown = do not pause
        }
        catch (InvalidCastException)
        {
            return true;
        }
    }

    [ComImport]
    [Guid("aa509086-5ca9-4c25-8f95-589d3c07b48a")]
    private class VirtualDesktopManagerClass
    {
    }

    [ComImport]
    [Guid("a5cd92ff-29be-454c-8d04-d82879fb3f1b")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IVirtualDesktopManager
    {
        [PreserveSig]
        int IsWindowOnCurrentVirtualDesktop(nint topLevelWindow, out int onCurrentDesktop);

        [PreserveSig]
        int GetWindowDesktopId(nint topLevelWindow, out Guid desktopId);

        [PreserveSig]
        int MoveWindowToDesktop(nint topLevelWindow, in Guid desktopId);
    }
}
