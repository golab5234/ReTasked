using System.Runtime.InteropServices;

[assembly: Xunit.CollectionBehavior(Xunit.CollectionBehavior.CollectionPerAssembly)]

namespace ReTasked.Platform.Tests;

/// <summary>A captured low-level event (keyboard: Vk, Scan, Flags; mouse: Message, X, Y, MouseData, Flags).</summary>
internal readonly record struct Captured(bool Keyboard, int Message, int Vk, int Scan, int Flags, ulong Extra, int X, int Y, int MouseData);

/// <summary>Real-input (T3) test harness: low-level hooks on their own thread that record and BLOCK every injected event while active,
/// so test input never reaches the desktop, the focused window or the key state. Install it BEFORE any hook under test
/// (the most recently installed hook is called first, so a hook under test still sees the events).</summary>
internal sealed unsafe partial class InputCapture : IDisposable
{
    private const int MaxEvents = 4096;
    private static InputCapture? s_current;
    private readonly Captured[] _events = new Captured[MaxEvents];
    private readonly ManualResetEventSlim _ready = new();
    private readonly Thread _thread;
    private int _count;
    private uint _threadId;
    private nint _kb;
    private nint _ms;

    public InputCapture()
    {
        if (Interlocked.CompareExchange(ref s_current, this, null) is not null)
        {
            throw new InvalidOperationException("One capture at a time.");
        }

        _thread = new Thread(Run) { IsBackground = true, Name = "test capture" };
        _thread.Start();
        if (!_ready.Wait(TimeSpan.FromSeconds(5)) || _kb == 0 || _ms == 0)
        {
            Dispose();
            throw new InvalidOperationException("The capture hooks could not be installed; no input is sent.");
        }
    }

    public int Count => Volatile.Read(ref _count);

    public IReadOnlyList<Captured> Events => _events[..Count];

    /// <summary>Waits until at least <paramref name="n"/> events were captured.</summary>
    public bool WaitFor(int n, int timeoutMs = 2000)
    {
        var until = Environment.TickCount64 + timeoutMs;
        while (Count < n)
        {
            if (Environment.TickCount64 > until)
            {
                return false;
            }

            Thread.Sleep(1);
        }

        return true;
    }

    public void Clear() => Volatile.Write(ref _count, 0);

    public void Dispose()
    {
        if (_threadId != 0)
        {
            PostThreadMessageW(_threadId, 0x0012, 0, 0);
            _thread.Join(TimeSpan.FromSeconds(2));
        }

        Interlocked.CompareExchange(ref s_current, null, this);
        _ready.Dispose();
    }

    [UnmanagedCallersOnly]
    private static nint KeyboardProc(int code, nint wParam, nint lParam)
    {
        if (code >= 0 && s_current is { } self)
        {
            var k = (uint*)lParam; // vkCode, scanCode, flags, time, (pad), dwExtraInfo at +16
            if ((k[2] & 0x10) != 0)
            {
                self.Add(new Captured(true, (int)wParam, (int)k[0], (int)k[1], (int)k[2], *(ulong*)((byte*)lParam + 16), 0, 0, 0));
                return 1;
            }
        }

        return CallNextHookEx(0, code, wParam, lParam);
    }

    [UnmanagedCallersOnly]
    private static nint MouseProc(int code, nint wParam, nint lParam)
    {
        if (code >= 0 && s_current is { } self)
        {
            var m = (int*)lParam; // x, y, mouseData, flags, time, (pad), dwExtraInfo at +24
            if ((m[3] & 0x1) != 0)
            {
                self.Add(new Captured(false, (int)wParam, 0, 0, m[3], *(ulong*)((byte*)lParam + 24), m[0], m[1], m[2]));
                return 1;
            }
        }

        return CallNextHookEx(0, code, wParam, lParam);
    }

    [LibraryImport("user32.dll", SetLastError = true)]
    private static partial nint SetWindowsHookExW(int idHook, delegate* unmanaged<int, nint, nint, nint> lpfn, nint hmod, uint dwThreadId);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool UnhookWindowsHookEx(nint hhk);

    [LibraryImport("user32.dll")]
    private static partial nint CallNextHookEx(nint hhk, int nCode, nint wParam, nint lParam);

    [LibraryImport("user32.dll")]
    private static partial int GetMessageW(out MsgStruct lpMsg, nint hWnd, uint min, uint max);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool PostThreadMessageW(uint idThread, uint msg, nint wParam, nint lParam);

    [LibraryImport("kernel32.dll")]
    private static partial uint GetCurrentThreadId();

    [LibraryImport("kernel32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint GetModuleHandleW(string? name);

    private void Add(in Captured c)
    {
        var i = _count;
        if (i < MaxEvents)
        {
            _events[i] = c;
            Volatile.Write(ref _count, i + 1);
        }
    }

    private void Run()
    {
        _threadId = GetCurrentThreadId();
        var module = GetModuleHandleW(null);
        _kb = SetWindowsHookExW(13, &KeyboardProc, module, 0);
        _ms = SetWindowsHookExW(14, &MouseProc, module, 0);
        _ready.Set();
        while (GetMessageW(out _, 0, 0, 0) > 0)
        {
        }

        if (_kb != 0)
        {
            UnhookWindowsHookEx(_kb);
        }

        if (_ms != 0)
        {
            UnhookWindowsHookEx(_ms);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MsgStruct
    {
        public nint Hwnd;
        public uint Message;
        public nint WParam;
        public nint LParam;
        public uint Time;
        public int PtX;
        public int PtY;
        public uint Private;
    }
}
