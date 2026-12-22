using System.Runtime.InteropServices;

namespace ReTasked.Platform.Native;

[StructLayout(LayoutKind.Sequential)]
internal struct MouseInput
{
    public int Dx;
    public int Dy;
    public uint MouseData;
    public uint DwFlags;
    public uint Time;
    public nuint DwExtraInfo;
}

[StructLayout(LayoutKind.Sequential)]
internal struct KeybdInput
{
    public ushort WVk;
    public ushort WScan;
    public uint DwFlags;
    public uint Time;
    public nuint DwExtraInfo;
}

/// <summary>INPUT (40 bytes on x64: the union starts at offset 8).</summary>
[StructLayout(LayoutKind.Explicit, Size = 40)]
internal struct Input
{
    [FieldOffset(0)]
    public uint Type;

    [FieldOffset(8)]
    public MouseInput Mi;

    [FieldOffset(8)]
    public KeybdInput Ki;
}

[StructLayout(LayoutKind.Sequential)]
internal struct KbdLlHookStruct
{
    public uint VkCode;
    public uint ScanCode;
    public uint Flags;
    public uint Time;
    public nuint DwExtraInfo;
}

[StructLayout(LayoutKind.Sequential)]
internal struct MsLlHookStruct
{
    public int X;
    public int Y;
    public uint MouseData;
    public uint Flags;
    public uint Time;
    public nuint DwExtraInfo;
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
internal struct WndClassEx
{
    public uint CbSize;
    public uint Style;
    public nint LpfnWndProc;
    public int CbClsExtra;
    public int CbWndExtra;
    public nint HInstance;
    public nint HIcon;
    public nint HCursor;
    public nint HbrBackground;
    public nint LpszMenuName;
    public nint LpszClassName;
    public nint HIconSm;
}

[StructLayout(LayoutKind.Sequential)]
internal struct Point
{
    public int X;
    public int Y;
}

[StructLayout(LayoutKind.Sequential)]
internal struct Rect
{
    public int Left;
    public int Top;
    public int Right;
    public int Bottom;
}

[StructLayout(LayoutKind.Sequential)]
internal struct MonitorInfoEx
{
    public uint CbSize;
    public Rect RcMonitor;
    public Rect RcWork;
    public uint DwFlags;
    public unsafe fixed char SzDevice[32];
}

[StructLayout(LayoutKind.Sequential)]
internal struct CursorInfo
{
    public uint CbSize;
    public uint Flags;
    public nint HCursor;
    public Point PtScreenPos;
}

/// <summary>Input, window, hotkey and desktop functions of user32.dll.</summary>
internal static unsafe partial class User32
{
    public const uint InputMouse = 0;
    public const uint InputKeyboard = 1;
    public const uint KeyeventfExtendedKey = 0x0001;
    public const uint KeyeventfKeyUp = 0x0002;
    public const uint KeyeventfUnicode = 0x0004;
    public const uint KeyeventfScanCode = 0x0008;
    public const uint MouseeventfMove = 0x0001;
    public const uint MouseeventfLeftDown = 0x0002;
    public const uint MouseeventfLeftUp = 0x0004;
    public const uint MouseeventfRightDown = 0x0008;
    public const uint MouseeventfRightUp = 0x0010;
    public const uint MouseeventfMiddleDown = 0x0020;
    public const uint MouseeventfMiddleUp = 0x0040;
    public const uint MouseeventfXDown = 0x0080;
    public const uint MouseeventfXUp = 0x0100;
    public const uint MouseeventfWheel = 0x0800;
    public const uint MouseeventfHWheel = 0x1000;
    public const uint MouseeventfMoveNoCoalesce = 0x2000;
    public const uint MouseeventfVirtualDesk = 0x4000;
    public const uint MouseeventfAbsolute = 0x8000;

    public const uint WmApp = 0x8000;
    public const uint WmHotkey = 0x0312;
    public const uint WmInput = 0x00FF;
    public const uint WmPowerBroadcast = 0x0218;
    public const uint WmWtsSessionChange = 0x02B1;
    public const nint PbtApmResumeAutomatic = 0x12;
    public const uint ModNoRepeat = 0x4000;
    public const uint RidevInputSink = 0x00000100;
    public const uint RidInput = 0x10000003;
    public const uint WsPopup = 0x80000000;
    public const uint WsExToolWindow = 0x00000080;
    public const uint WsExAppWindow = 0x00040000;
    public const uint SpiGetScreenSaverRunning = 0x0072;
    public const uint SpiGetStickyKeys = 0x003A;
    public const int SmRemoteSession = 0x1000;
    public const int SmXVirtualScreen = 76;
    public const int SmYVirtualScreen = 77;
    public const int SmCxVirtualScreen = 78;
    public const int SmCyVirtualScreen = 79;
    public const uint UoiName = 2;
    public const uint DesktopReadObjects = 0x0001;

    [LibraryImport("user32.dll", SetLastError = true)]
    public static partial uint SendInput(uint cInputs, Input* pInputs, int cbSize);

    [LibraryImport("user32.dll")]
    public static partial short GetAsyncKeyState(int vKey);

    [LibraryImport("user32.dll")]
    public static partial nint GetMessageExtraInfo();

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool GetCursorPos(out Point lpPoint);

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool RegisterHotKey(nint hWnd, int id, uint fsModifiers, uint vk);

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool UnregisterHotKey(nint hWnd, int id);

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool RegisterRawInputDevices(RawInputDevice* pRawInputDevices, uint uiNumDevices, uint cbSize);

    [LibraryImport("user32.dll")]
    public static partial uint GetRawInputData(nint hRawInput, uint uiCommand, void* pData, ref uint pcbSize, uint cbSizeHeader);

    [LibraryImport("user32.dll")]
    public static partial uint GetRawInputBuffer(void* pData, ref uint pcbSize, uint cbSizeHeader);

    [LibraryImport("user32.dll", SetLastError = true)]
    public static partial ushort RegisterClassExW(in WndClassEx lpwcx);

    [LibraryImport("user32.dll", SetLastError = true)]
    public static partial nint CreateWindowExW(uint dwExStyle, nint lpClassName, nint lpWindowName, uint dwStyle, int x, int y, int w, int h, nint parent, nint menu, nint instance, nint param);

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool DestroyWindow(nint hWnd);

    [LibraryImport("user32.dll")]
    public static partial nint DefWindowProcW(nint hWnd, uint msg, nint wParam, nint lParam);

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool PostMessageW(nint hWnd, uint msg, nint wParam, nint lParam);

    [LibraryImport("user32.dll")]
    public static partial nint GetForegroundWindow();

    [LibraryImport("user32.dll")]
    public static partial uint GetWindowThreadProcessId(nint hWnd, out uint lpdwProcessId);

    [LibraryImport("user32.dll")]
    public static partial nint GetKeyboardLayout(uint idThread);

    [LibraryImport("user32.dll")]
    public static partial uint MapVirtualKeyExW(uint code, uint mapType, nint layout);

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool SystemParametersInfoW(uint uiAction, uint uiParam, void* pvParam, uint fWinIni);

    [LibraryImport("user32.dll", SetLastError = true)]
    public static partial nint OpenInputDesktop(uint dwFlags, [MarshalAs(UnmanagedType.Bool)] bool fInherit, uint dwDesiredAccess);

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool CloseDesktop(nint hDesktop);

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool GetUserObjectInformationW(nint hObj, uint nIndex, void* pvInfo, uint nLength, out uint lpnLengthNeeded);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool IsIconic(nint hWnd);

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool GetCursorInfo(ref CursorInfo pci);

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool GetClipCursor(out Rect lpRect);

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool EnumDisplayMonitors(nint hdc, nint lprcClip, delegate* unmanaged<nint, nint, Rect*, nint, int> lpfnEnum, nint dwData);

    [LibraryImport("user32.dll", EntryPoint = "GetMonitorInfoW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool GetMonitorInfoW(nint hMonitor, ref MonitorInfoEx lpmi);
}
