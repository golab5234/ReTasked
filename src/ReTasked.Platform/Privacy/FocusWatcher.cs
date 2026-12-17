using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using ReTasked.Core.Recording;

namespace ReTasked.Platform.Privacy;

/// <summary>Is the focused element a password field? One process-wide CUIAutomation8 client on its own MTA worker thread with
/// ConnectionTimeout 500 ms and TransactionTimeout 1000 ms (measured defaults are 2000/20000 ms), a FocusChanged handler that only
/// signals (no UIA calls on the event thread), and an IsHungAppWindow pre-check. Every failure answers <see cref="FocusClass.Unknown"/>,
/// which the privacy gate treats like a password field. The vtable is called directly (slots from UIAutomationClient.h), so no
/// interop assembly ships with the program.</summary>
public sealed unsafe partial class FocusWatcher : IDisposable
{
    public const int ConnectionTimeoutMs = 500;
    public const int TransactionTimeoutMs = 1000;

    // IUIAutomation (IUnknown 0-2, then the interface methods in header order) and IUIAutomation2.
    private const int SlotElementFromPoint = 7;
    private const int SlotGetFocusedElement = 8;
    private const int SlotAddFocusChangedEventHandler = 39;
    private const int SlotRemoveAllEventHandlers = 41;
    private const int SlotGetConnectionTimeout = 60;
    private const int SlotPutConnectionTimeout = 61;
    private const int SlotGetTransactionTimeout = 62;
    private const int SlotPutTransactionTimeout = 63;

    // IUIAutomationElement
    private const int SlotCurrentIsPassword = 35;

    private static readonly Guid ClsidCUIAutomation8 = new("e22ad333-b25f-460c-83d0-0581107395c9");
    private static readonly Guid IidIUIAutomation2 = new("34723aff-0c9d-49d0-9896-7ab52df8cd8a");
    private static readonly Guid IidFocusChangedHandler = new("c270f6b5-5c69-4290-9745-7a7f97169468");

    private readonly AutoResetEvent _wake = new(false);
    private readonly ManualResetEventSlim _started = new(false);
    private readonly Thread _worker;
    private volatile bool _stopping;
    private readonly System.Collections.Concurrent.ConcurrentQueue<(Func<nint, FocusClass> Job, TaskCompletionSource<FocusClass> Done)> _jobs = new();
    private int _requested;
    private int _hasRequest;

    public FocusWatcher()
    {
        _worker = new Thread(Work) { IsBackground = true, Name = "ReTasked UIA worker" };
        _worker.SetApartmentState(ApartmentState.MTA);
    }

    /// <summary>UIA reported a focus change. Called on a UIA thread; must be quick. Returns the generation to classify.</summary>
    public Func<int>? FocusMoved { get; set; }

    /// <summary>(generation, classification) on the worker thread.</summary>
    public Action<int, FocusClass>? Classified { get; set; }

    /// <summary>False when UIA could not be started: every request is answered Unknown.</summary>
    public bool Available { get; private set; }

    public int ConnectionTimeout { get; private set; }

    public int TransactionTimeout { get; private set; }

    public bool Start(TimeSpan timeout)
    {
        _worker.Start();
        _started.Wait(timeout);
        return Available;
    }

    /// <summary>Classify the element focused now (for example at recording start).</summary>
    public void Request(int generation)
    {
        Volatile.Write(ref _requested, generation);
        Volatile.Write(ref _hasRequest, 1);
        _wake.Set();
    }

    /// <summary>Classifies the focused element on the worker (diagnostics).</summary>
    public Task<FocusClass> ClassifyFocusedAsync() => Enqueue(Classify);

    /// <summary>Classifies the element at a screen point on the worker (tests: the same element calls without needing keyboard focus).</summary>
    public Task<FocusClass> ClassifyAtAsync(int x, int y) => Enqueue(a => ClassifyPoint(a, x, y));
    public void Dispose()
    {
        _stopping = true;
        _wake.Set();
        if ((_worker.ThreadState & ThreadState.Unstarted) == 0)
        {
            _worker.Join(TimeSpan.FromSeconds(3));
        }
        _wake.Dispose();
        _started.Dispose();
    }

    private static nint Vtbl(nint obj, int slot) => (*(nint**)obj)[slot];

    private static uint Release(nint obj) => obj == 0 ? 0 : ((delegate* unmanaged<nint, uint>)Vtbl(obj, 2))(obj);

    private void Work()
    {
        nint automation = 0;
        nint handlerPtr = 0;
        nint handlerUnknown = 0;
        var comInit = Ole32.CoInitializeEx(0, Ole32.CoinitMultithreaded);
        try
        {
            var clsid = ClsidCUIAutomation8;
            var iid = IidIUIAutomation2;
            if (Ole32.CoCreateInstance(&clsid, 0, Ole32.ClsctxInprocServer, &iid, &automation) < 0 || automation == 0)
            {
                return;
            }

            ((delegate* unmanaged<nint, uint, int>)Vtbl(automation, SlotPutConnectionTimeout))(automation, ConnectionTimeoutMs);
            ((delegate* unmanaged<nint, uint, int>)Vtbl(automation, SlotPutTransactionTimeout))(automation, TransactionTimeoutMs);
            uint ct = 0;
            uint tt = 0;
            ((delegate* unmanaged<nint, uint*, int>)Vtbl(automation, SlotGetConnectionTimeout))(automation, &ct);
            ((delegate* unmanaged<nint, uint*, int>)Vtbl(automation, SlotGetTransactionTimeout))(automation, &tt);
            ConnectionTimeout = (int)ct;
            TransactionTimeout = (int)tt;

            var handler = new FocusHandler(OnFocusEvent);
            handlerUnknown = Wrappers.GetOrCreateComInterfaceForObject(handler, CreateComInterfaceFlags.None);
            var hiid = IidFocusChangedHandler;
            if (Marshal.QueryInterface(handlerUnknown, in hiid, out handlerPtr) < 0)
            {
                return;
            }

            var hr = ((delegate* unmanaged<nint, nint, nint, int>)Vtbl(automation, SlotAddFocusChangedEventHandler))(automation, 0, handlerPtr);
            Available = hr >= 0;
            _started.Set();
            while (!_stopping)
            {
                _wake.WaitOne();
                if (_stopping)
                {
                    break;
                }

                while (_jobs.TryDequeue(out var job))
                {
                    job.Done.TrySetResult(job.Job(automation));
                }

                if (Interlocked.Exchange(ref _hasRequest, 0) == 1)
                {
                    var gen = Volatile.Read(ref _requested);
                    Classified?.Invoke(gen, Classify(automation));
                }
            }
        }
        finally
        {
            _started.Set();
            if (automation != 0)
            {
                ((delegate* unmanaged<nint, int>)Vtbl(automation, SlotRemoveAllEventHandlers))(automation);
            }

            Release(handlerPtr);
            Release(handlerUnknown);
            Release(automation);
            if (comInit >= 0)
            {
                Ole32.CoUninitialize();
            }

            Available = false;
            while (_jobs.TryDequeue(out var job))
            {
                job.Done.TrySetResult(FocusClass.Unknown);
            }
        }
    }

    private Task<FocusClass> Enqueue(Func<nint, FocusClass> job)
    {
        var done = new TaskCompletionSource<FocusClass>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!Available)
        {
            done.SetResult(FocusClass.Unknown);
            return done.Task;
        }

        _jobs.Enqueue((job, done));
        _wake.Set();
        return done.Task;
    }

    private static FocusClass ClassifyPoint(nint automation, int x, int y)
    {
        nint element = 0;
        try
        {
            var point = new Point(x, y);
            return ((delegate* unmanaged<nint, Point, nint*, int>)Vtbl(automation, SlotElementFromPoint))(automation, point, &element) < 0 || element == 0
                ? FocusClass.Unknown
                : IsPassword(element);
        }
        finally
        {
            Release(element);
        }
    }

    private static FocusClass IsPassword(nint element)
    {
        int isPassword = 0;
        return ((delegate* unmanaged<nint, int*, int>)Vtbl(element, SlotCurrentIsPassword))(element, &isPassword) < 0
            ? FocusClass.Unknown
            : isPassword != 0 ? FocusClass.Password : FocusClass.Normal;
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct Point(int X, int Y);

    private void OnFocusEvent()
    {
        if (FocusMoved is { } moved)
        {
            Request(moved());
        }
    }

    private static FocusClass Classify(nint automation)
    {
        var foreground = Native.User32.GetForegroundWindow();
        if (foreground != 0 && Native.User32.IsHungAppWindow(foreground))
        {
            return FocusClass.Unknown;
        }

        nint element = 0;
        try
        {
            if (((delegate* unmanaged<nint, nint*, int>)Vtbl(automation, SlotGetFocusedElement))(automation, &element) < 0 || element == 0)
            {
                return FocusClass.Unknown;
            }

            return IsPassword(element);
        }
        finally
        {
            Release(element);
        }
    }

    private static readonly StrategyBasedComWrappers Wrappers = new();

    [GeneratedComInterface]
    [Guid("c270f6b5-5c69-4290-9745-7a7f97169468")]
    internal partial interface IFocusChangedEventHandler
    {
        [PreserveSig]
        int HandleFocusChangedEvent(nint sender);
    }

    [GeneratedComClass]
    internal sealed partial class FocusHandler(Action onFocus) : IFocusChangedEventHandler
    {
        public int HandleFocusChangedEvent(nint sender)
        {
            onFocus();
            return 0;
        }
    }

    private static partial class Ole32
    {
        public const uint CoinitMultithreaded = 0x0;
        public const uint ClsctxInprocServer = 0x1;

        [LibraryImport("ole32.dll")]
        public static partial int CoInitializeEx(nint reserved, uint coInit);

        [LibraryImport("ole32.dll")]
        public static partial void CoUninitialize();

        [LibraryImport("ole32.dll")]
        public static partial int CoCreateInstance(Guid* clsid, nint outer, uint context, Guid* iid, nint* result);
    }
}
