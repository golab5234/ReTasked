using System.Runtime.InteropServices;
using ReTasked.Platform.Native;

namespace ReTasked.Platform.Input;

/// <summary>The dedicated hook thread: installs the low-level keyboard and mouse hooks and runs their message loop.
/// The callbacks only pass events on for now; recording, hotkeys and the hook guard build on this thread.</summary>
public sealed unsafe class HookThread : IDisposable
{
    private readonly ManualResetEventSlim _ready = new();
    private Thread? _thread;
    private uint _threadId;
    private nint _keyboard;
    private nint _mouse;
    private int _error;

    public bool KeyboardInstalled => _keyboard != 0;

    public bool MouseInstalled => _mouse != 0;

    /// <summary>Win32 error of the last failed SetWindowsHookEx, 0 when both hooks are installed.</summary>
    public int LastError => _error;

    /// <summary>Starts the thread and waits until both hooks are installed or have failed.</summary>
    public bool Start(TimeSpan timeout)
    {
        if (_thread is not null)
        {
            throw new InvalidOperationException("The hook thread is already running.");
        }

        _thread = new Thread(Run) { IsBackground = true, Name = "ReTasked hooks" };
        _thread.Start();
        return _ready.Wait(timeout) && KeyboardInstalled && MouseInstalled;
    }

    public void Dispose()
    {
        if (_thread is { IsAlive: true })
        {
            User32.PostThreadMessageW(_threadId, User32.WmQuit, 0, 0);
            _thread.Join(TimeSpan.FromSeconds(2));
        }

        _ready.Dispose();
    }

    private void Run()
    {
        _threadId = Kernel32.GetCurrentThreadId();
        var module = Kernel32.GetModuleHandleW(null);
        _keyboard = User32.SetWindowsHookExW(User32.WhKeyboardLl, &PassThrough, module, 0);
        if (_keyboard == 0)
        {
            _error = Marshal.GetLastPInvokeError();
        }

        _mouse = User32.SetWindowsHookExW(User32.WhMouseLl, &PassThrough, module, 0);
        if (_mouse == 0)
        {
            _error = Marshal.GetLastPInvokeError();
        }

        _ready.Set();
        while (User32.GetMessageW(out var msg, 0, 0, 0) > 0)
        {
            User32.TranslateMessage(in msg);
            User32.DispatchMessageW(in msg);
        }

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

    [UnmanagedCallersOnly]
    private static nint PassThrough(int code, nint wParam, nint lParam) => User32.CallNextHookEx(0, code, wParam, lParam);
}
