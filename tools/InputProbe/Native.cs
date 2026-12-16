using System.Runtime.InteropServices;

namespace InputProbe;

internal delegate nint HookProc(int code, nint wParam, nint lParam);

[StructLayout(LayoutKind.Sequential)]
internal struct Msg
{
    public nint Hwnd;
    public uint Message;
    public nint WParam;
    public nint LParam;
    public uint Time;
    public int X;
    public int Y;
}

[StructLayout(LayoutKind.Sequential)]
internal struct KbdLL
{
    public uint Vk;
    public uint Scan;
    public uint Flags;
    public uint Time;
    public long Extra;
}

[StructLayout(LayoutKind.Sequential)]
internal struct MsLL
{
    public int X;
    public int Y;
    public uint Data;
    public uint Flags;
    public uint Time;
    public long Extra;
}

[StructLayout(LayoutKind.Explicit, Size = 40)]
internal struct Input
{
    [FieldOffset(0)] public uint Type;
    // MOUSEINPUT
    [FieldOffset(8)] public int Dx;
    [FieldOffset(12)] public int Dy;
    [FieldOffset(16)] public uint MouseData;
    [FieldOffset(20)] public uint MouseFlags;
    [FieldOffset(32)] public long MouseExtra;
    // KEYBDINPUT
    [FieldOffset(8)] public ushort Vk;
    [FieldOffset(10)] public ushort Scan;
    [FieldOffset(12)] public uint KeyFlags;
    [FieldOffset(24)] public long KeyExtra;
}

[StructLayout(LayoutKind.Sequential)]
internal struct RawInputDevice
{
    public ushort UsagePage;
    public ushort Usage;
    public uint Flags;
    public nint Target;
}

[StructLayout(LayoutKind.Sequential)]
internal struct StartupInfo
{
    public int Cb;
    public nint Reserved, Desktop, Title;
    public int X, Y, XSize, YSize, XChars, YChars, Fill, Flags;
    public short ShowWindow, Reserved2;
    public nint Reserved3, StdIn, StdOut, StdErr;
}

[StructLayout(LayoutKind.Sequential)]
internal struct ProcessInfo
{
    public nint Process, Thread;
    public int ProcessId, ThreadId;
}

internal static unsafe class N
{
    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    internal static extern nint CreateWindowExW(int ex, string cls, string name, int style, int x, int y, int w, int h, nint parent, nint menu, nint inst, nint param);
    [DllImport("user32.dll")] internal static extern bool DestroyWindow(nint w);
    [DllImport("user32.dll")] internal static extern int GetMessageW(out Msg m, nint w, uint min, uint max);
    [DllImport("user32.dll")] internal static extern nint DispatchMessageW(in Msg m);
    [DllImport("user32.dll")] internal static extern nint SetTimer(nint w, nint id, uint ms, nint proc);
    [DllImport("user32.dll")] internal static extern bool KillTimer(nint w, nint id);
    [DllImport("user32.dll", SetLastError = true)] internal static extern nint SetWindowsHookExW(int id, HookProc proc, nint mod, uint thread);
    [DllImport("user32.dll")] internal static extern bool UnhookWindowsHookEx(nint h);
    [DllImport("user32.dll")] internal static extern nint CallNextHookEx(nint h, int code, nint w, nint l);
    [DllImport("user32.dll", SetLastError = true)] internal static extern bool RegisterRawInputDevices(RawInputDevice[] d, uint n, uint size);
    [DllImport("user32.dll")] internal static extern uint GetRawInputData(nint h, uint cmd, void* data, ref uint size, uint header);
    [DllImport("user32.dll")] internal static extern uint GetRawInputBuffer(void* data, ref uint size, uint header);
    [DllImport("user32.dll", SetLastError = true)] internal static extern bool RegisterHotKey(nint w, int id, uint mods, uint vk);
    [DllImport("user32.dll")] internal static extern bool UnregisterHotKey(nint w, int id);
    [DllImport("user32.dll", SetLastError = true)] internal static extern uint SendInput(uint n, Input* inputs, int size);
    [DllImport("user32.dll")] internal static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] internal static extern uint GetWindowThreadProcessId(nint w, out int pid);
    [DllImport("user32.dll")] internal static extern bool GetCursorPos(out long pt);
    [DllImport("user32.dll")] internal static extern bool GetCursorInfo(int* info); // CURSORINFO: cbSize, flags, hCursor, pt (24 bytes)
    [DllImport("user32.dll")] internal static extern bool GetClipCursor(int* rect);
    [DllImport("user32.dll")] internal static extern short GetAsyncKeyState(int vk);
    [DllImport("user32.dll")] internal static extern int GetSystemMetrics(int index);
    [DllImport("user32.dll")] internal static extern bool SystemParametersInfoW(uint action, uint p, void* v, uint ini);
    [DllImport("user32.dll")] internal static extern nint SetProcessDpiAwarenessContext(nint ctx);
    [DllImport("user32.dll")] internal static extern nint GetDC(nint w);
    [DllImport("user32.dll")] internal static extern int ReleaseDC(nint w, nint dc);
    [DllImport("gdi32.dll")] internal static extern uint GetPixel(nint dc, int x, int y);
    [DllImport("user32.dll")] internal static extern int GetDisplayConfigBufferSizes(uint flags, out uint paths, out uint modes);
    [DllImport("user32.dll")] internal static extern int QueryDisplayConfig(uint flags, ref uint np, void* paths, ref uint nm, void* modes, nint topology);
    [DllImport("user32.dll")] internal static extern int DisplayConfigGetDeviceInfo(void* packet);
    [DllImport("shell32.dll")] internal static extern int SHQueryUserNotificationState(out int state);
    [DllImport("kernel32.dll")] internal static extern nint GetModuleHandleW(nint name);
    [DllImport("kernel32.dll")] internal static extern bool IsDebuggerPresent();
    [DllImport("kernel32.dll")] internal static extern bool CloseHandle(nint h);
    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    internal static extern bool CreateProcessW(string? app, string cmd, nint pa, nint ta, bool inherit, uint flags, nint env, string? dir, ref StartupInfo si, out ProcessInfo pi);
    [DllImport("kernel32.dll")] internal static extern bool WaitForDebugEvent(void* ev, uint ms);
    [DllImport("kernel32.dll")] internal static extern bool ContinueDebugEvent(int pid, int tid, uint status);
    [DllImport("dxgi.dll")] internal static extern int CreateDXGIFactory1(in Guid iid, out nint factory);
    [DllImport("d3d11.dll")]
    internal static extern int D3D11CreateDevice(nint adapter, int type, nint sw, uint flags, nint levels, uint nlevels, uint sdk, out nint dev, out int level, out nint ctx);

    // COM vtable slot
    internal static void* M(nint o, int i) => (*(void***)o)[i];
    internal static void Release(nint o) { if (o != 0) ((delegate* unmanaged<nint, uint>)M(o, 2))(o); }
    internal static int QI(nint o, Guid g, out nint r)
    {
        nint x;
        int hr = ((delegate* unmanaged<nint, Guid*, nint*, int>)M(o, 0))(o, &g, &x);
        r = x;
        return hr;
    }
}
