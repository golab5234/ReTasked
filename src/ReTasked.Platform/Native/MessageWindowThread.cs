using System.Collections.Concurrent;
using System.Runtime.InteropServices;

namespace ReTasked.Platform.Native;

/// <summary>A dedicated thread with a hidden TOP-LEVEL window and its own message loop (message-only windows miss broadcasts such as
/// TaskbarCreated and WM_POWERBROADCAST). Messages, posted and sent, reach <see cref="OnMessage"/> on that thread.</summary>
public abstract unsafe class MessageWindowThread : IDisposable
{
    private const uint WmInvoke = User32.WmApp + 0x31;
    private static readonly ConcurrentDictionary<nint, MessageWindowThread> Windows = new();
    private static readonly Lock ClassLock = new();
    private static nint s_className;
    private readonly ConcurrentQueue<Action> _invokes = new();
    private readonly ManualResetEventSlim _ready = new();
    private readonly string _name;
    private Thread? _thread;

    protected MessageWindowThread(string name) => _name = name;

    public nint Hwnd { get; private set; }

    public uint ThreadId { get; private set; }

    public bool Start(TimeSpan timeout)
    {
        if (_thread is not null)
        {
            throw new InvalidOperationException("Already started.");
        }

        _thread = new Thread(Run) { IsBackground = true, Name = _name };
        _thread.Start();
        return _ready.Wait(timeout) && Hwnd != 0;
    }

    /// <summary>Runs <paramref name="action"/> on the window thread and waits for it.</summary>
    public void Invoke(Action action, TimeSpan timeout)
    {
        if (Environment.CurrentManagedThreadId == _thread?.ManagedThreadId)
        {
            action();
            return;
        }

        using var done = new ManualResetEventSlim();
        Exception? error = null;
        _invokes.Enqueue(() =>
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                error = ex;
            }
            finally
            {
                done.Set();
            }
        });
        User32.PostMessageW(Hwnd, WmInvoke, 0, 0);
        if (!done.Wait(timeout))
        {
            throw new TimeoutException(_name + " did not answer.");
        }

        if (error is not null)
        {
            throw new InvalidOperationException(_name + ": " + error.Message, error);
        }
    }

    public void Dispose()
    {
        if (Hwnd != 0 && _thread is { IsAlive: true })
        {
            User32.PostThreadMessageW(ThreadId, User32.WmQuit, 0, 0);
            _thread.Join(TimeSpan.FromSeconds(2));
        }

        _ready.Dispose();
        GC.SuppressFinalize(this);
    }

    /// <summary>Called on the window thread right after the window exists.</summary>
    protected virtual void OnCreated()
    {
    }

    /// <summary>Called on the window thread before the window is destroyed.</summary>
    protected virtual void OnClosing()
    {
    }

    /// <summary>Return a value to handle the message, null to pass it to DefWindowProc.</summary>
    protected abstract nint? OnMessage(uint msg, nint wParam, nint lParam);

    /// <summary>A message the loop takes from the queue before dispatching it; true = consumed.</summary>
    private protected virtual bool OnThreadMessage(in Msg msg) => false;

    [UnmanagedCallersOnly]
    private static nint WndProc(nint hwnd, uint msg, nint wParam, nint lParam)
    {
        if (!Windows.TryGetValue(hwnd, out var owner))
        {
            return User32.DefWindowProcW(hwnd, msg, wParam, lParam);
        }

        try
        {
            if (msg == WmInvoke)
            {
                while (owner._invokes.TryDequeue(out var a))
                {
                    a();
                }

                return 0;
            }

            return owner.OnMessage(msg, wParam, lParam) ?? User32.DefWindowProcW(hwnd, msg, wParam, lParam);
        }
        catch (Exception)
        {
            // An exception must never cross the native frame; the safety layers report through their own state.
            return User32.DefWindowProcW(hwnd, msg, wParam, lParam);
        }
    }

    private static nint ClassName()
    {
        lock (ClassLock)
        {
            if (s_className != 0)
            {
                return s_className;
            }

            var name = Marshal.StringToHGlobalUni("ReTasked.MessageWindow");
            var wc = new WndClassEx
            {
                CbSize = (uint)sizeof(WndClassEx),
                LpfnWndProc = (nint)(delegate* unmanaged<nint, uint, nint, nint, nint>)&WndProc,
                HInstance = Kernel32.GetModuleHandleW(null),
                LpszClassName = name,
            };
            if (User32.RegisterClassExW(in wc) == 0)
            {
                throw new InvalidOperationException("RegisterClassExW failed: " + Marshal.GetLastPInvokeError());
            }

            s_className = name;
            return name;
        }
    }

    private void Run()
    {
        ThreadId = Kernel32.GetCurrentThreadId();
        try
        {
            var hwnd = User32.CreateWindowExW(User32.WsExToolWindow, ClassName(), 0, User32.WsPopup, 0, 0, 0, 0, 0, 0, Kernel32.GetModuleHandleW(null), 0);
            if (hwnd != 0)
            {
                Windows[hwnd] = this;
                Hwnd = hwnd;
                OnCreated();
            }
        }
        finally
        {
            _ready.Set();
        }

        if (Hwnd == 0)
        {
            return;
        }

        while (User32.GetMessageW(out var msg, 0, 0, 0) > 0)
        {
            if (OnThreadMessage(in msg))
            {
                continue;
            }

            User32.TranslateMessage(in msg);
            User32.DispatchMessageW(in msg);
        }

        OnClosing();
        User32.DestroyWindow(Hwnd);
        Windows.TryRemove(Hwnd, out _);
    }
}
