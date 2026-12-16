using System.Diagnostics;
using System.Runtime.InteropServices;
using ReTasked.Core.Recording;
using ReTasked.Platform.Native;

namespace ReTasked.Platform.Input;

/// <summary>The dedicated hook thread: installs the low-level keyboard and mouse hooks and runs their message loop.
/// The callbacks only copy a <see cref="HookRecord"/> into a lock-free single-producer ring and return; a consumer thread drains the ring
/// and calls <see cref="Handler"/> (filtering, recording and hotkeys happen there, never in the callback). The callbacks are static
/// function pointers, so no delegate can be collected. One instance per process.</summary>
public sealed unsafe class HookThread : IDisposable
{
    private const int RingSize = 1 << 14;
    private const uint WmReinstall = User32.WmApp + 0x21;
    private const uint WmSimulateRemoval = User32.WmApp + 0x22;
    private static HookThread? s_current;
    private readonly HookRecord[] _ring = new HookRecord[RingSize];
    private readonly AutoResetEvent _signal = new(false);
    private readonly ManualResetEventSlim _ready = new();
    private readonly ManualResetEventSlim _reinstalled = new();
    private Thread? _thread;
    private Thread? _consumer;
    private volatile bool _stopping;
    private long _head; // written by the hook thread only
    private long _tail; // written by the consumer only
    private long _dropped;
    private long _lastKeyboard;
    private long _lastMouse;
    private uint _threadId;
    private nint _keyboard;
    private nint _mouse;
    private int _error;
    private int _installs;

    public bool KeyboardInstalled => _keyboard != 0;

    public bool MouseInstalled => _mouse != 0;

    /// <summary>Win32 error of the last failed SetWindowsHookEx, 0 when both hooks are installed.</summary>
    public int LastError => _error;

    /// <summary>The native id of the hook thread (a reinstall must happen on this same thread).</summary>
    public uint ThreadId => _threadId;

    /// <summary>How many times the hooks were installed (1 + reinstalls).</summary>
    public int Installs => Volatile.Read(ref _installs);

    /// <summary>QPC of the last keyboard hook callback, for the hook guard.</summary>
    public long LastKeyboardQpc => Interlocked.Read(ref _lastKeyboard);

    /// <summary>QPC of the last mouse hook callback, for the hook guard.</summary>
    public long LastMouseQpc => Interlocked.Read(ref _lastMouse);

    /// <summary>Records lost because the consumer fell behind by a full ring (should stay 0).</summary>
    public long Dropped => Interlocked.Read(ref _dropped);

    /// <summary>Called on the consumer thread for every hook event.</summary>
    public Action<HookRecord>? Handler { get; set; }


    /// <summary>LowLevelHooksTimeout from HKCU\Control Panel\Desktop (Diagnostics); null = absent (Windows default).</summary>
    public static string? LowLevelHooksTimeout() =>
        Microsoft.Win32.Registry.GetValue(@"HKEY_CURRENT_USER\Control Panel\Desktop", "LowLevelHooksTimeout", null)?.ToString();

    /// <summary>Starts the hook thread and the consumer and waits until both hooks are installed or have failed.</summary>
    public bool Start(TimeSpan timeout)
    {
        if (_thread is not null)
        {
            throw new InvalidOperationException("The hook thread is already running.");
        }

        if (Interlocked.CompareExchange(ref s_current, this, null) is not null)
        {
            throw new InvalidOperationException("Only one hook thread per process.");
        }

        _consumer = new Thread(Consume) { IsBackground = true, Name = "ReTasked hook consumer" };
        _consumer.Start();
        _thread = new Thread(Run) { IsBackground = true, Name = "ReTasked hooks", Priority = ThreadPriority.Highest };
        _thread.Start();
        return _ready.Wait(timeout) && KeyboardInstalled && MouseInstalled;
    }

    /// <summary>Unhooks and installs both hooks again ON THE HOOK THREAD (a hook has thread affinity). Returns true when both are installed.</summary>
    public bool Reinstall(TimeSpan timeout)
    {
        _reinstalled.Reset();
        if (!User32.PostThreadMessageW(_threadId, WmReinstall, 0, 0))
        {
            return false;
        }

        return _reinstalled.Wait(timeout) && KeyboardInstalled && MouseInstalled;
    }

    /// <summary>Test support: unhooks the keyboard hook on the hook thread but keeps the handle, exactly the state after Windows removed
    /// the hook silently (a timed-out callback). Measured: Windows does not time out a callback for input injected by our own process,
    /// so the removal cannot be provoked from a test.</summary>
    internal void SimulateSilentRemoval() => User32.PostThreadMessageW(_threadId, WmSimulateRemoval, 0, 0);

    public void Dispose()
    {
        _stopping = true;
        if (_thread is { IsAlive: true })
        {
            User32.PostThreadMessageW(_threadId, User32.WmQuit, 0, 0);
            _thread.Join(TimeSpan.FromSeconds(2));
        }

        _signal.Set();
        _consumer?.Join(TimeSpan.FromSeconds(2));
        Interlocked.CompareExchange(ref s_current, null, this);
        _ready.Dispose();
        _reinstalled.Dispose();
        _signal.Dispose();
    }

    [UnmanagedCallersOnly]
    private static nint KeyboardProc(int code, nint wParam, nint lParam)
    {
        if (code >= 0 && s_current is { } self)
        {

            var k = (KbdLlHookStruct*)lParam;
            var fg = User32.GetWindowThreadProcessId(User32.GetForegroundWindow(), out _);
            self.Push(new HookRecord(HookKind.Key, Stopwatch.GetTimestamp(), (int)wParam, (int)k->VkCode, (int)k->ScanCode, (int)k->Flags, k->DwExtraInfo, User32.GetKeyboardLayout(fg), 0, 0, 0));
        }

        return User32.CallNextHookEx(0, code, wParam, lParam);
    }

    [UnmanagedCallersOnly]
    private static nint MouseProc(int code, nint wParam, nint lParam)
    {
        if (code >= 0 && s_current is { } self)
        {
            var m = (MsLlHookStruct*)lParam;
            self.Push(new HookRecord(HookKind.Mouse, Stopwatch.GetTimestamp(), (int)wParam, 0, 0, (int)m->Flags, m->DwExtraInfo, 0, m->X, m->Y, (int)m->MouseData));
        }

        return User32.CallNextHookEx(0, code, wParam, lParam);
    }

    /// <summary>Producer side (hook thread only): no allocation, no lock, no I/O.</summary>
    private void Push(in HookRecord r)
    {
        if (r.Kind == HookKind.Key)
        {
            Volatile.Write(ref _lastKeyboard, r.Qpc);
        }
        else
        {
            Volatile.Write(ref _lastMouse, r.Qpc);
        }

        var head = _head;
        if (head - Volatile.Read(ref _tail) >= RingSize)
        {
            Interlocked.Increment(ref _dropped);
            return;
        }

        _ring[head & (RingSize - 1)] = r;
        Volatile.Write(ref _head, head + 1);
        _signal.Set();
    }

    private void Consume()
    {
        while (!_stopping)
        {
            _signal.WaitOne(100);
            var head = Volatile.Read(ref _head);
            while (_tail < head)
            {
                var r = _ring[_tail & (RingSize - 1)];
                Volatile.Write(ref _tail, _tail + 1);
                try
                {
                    Handler?.Invoke(r);
                }
                catch (Exception)
                {
                    // A failing handler must not stop the consumer; the hooks keep working.
                }
            }
        }
    }

    private void Install()
    {
        var module = Kernel32.GetModuleHandleW(null);
        _error = 0;
        _keyboard = User32.SetWindowsHookExW(User32.WhKeyboardLl, &KeyboardProc, module, 0);
        if (_keyboard == 0)
        {
            _error = Marshal.GetLastPInvokeError();
        }

        _mouse = User32.SetWindowsHookExW(User32.WhMouseLl, &MouseProc, module, 0);
        if (_mouse == 0)
        {
            _error = Marshal.GetLastPInvokeError();
        }

        Interlocked.Increment(ref _installs);
    }

    private void Uninstall()
    {
        if (_keyboard != 0)
        {
            User32.UnhookWindowsHookEx(_keyboard);
            _keyboard = 0;
        }

        if (_mouse != 0)
        {
            User32.UnhookWindowsHookEx(_mouse);
            _mouse = 0;
        }
    }

    private void Run()
    {
        _threadId = Kernel32.GetCurrentThreadId();
        Install();
        _ready.Set();
        while (User32.GetMessageW(out var msg, 0, 0, 0) > 0)
        {
            if (msg.Hwnd == 0 && msg.Message == WmSimulateRemoval)
            {
                User32.UnhookWindowsHookEx(_keyboard);
                continue;
            }

            if (msg.Hwnd == 0 && msg.Message == WmReinstall)
            {
                Uninstall();
                Install();
                _reinstalled.Set();
                continue;
            }

            User32.TranslateMessage(in msg);
            User32.DispatchMessageW(in msg);
        }

        Uninstall();
    }
}
