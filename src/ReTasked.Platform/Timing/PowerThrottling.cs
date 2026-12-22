using ReTasked.Core.Ports;
using ReTasked.Core.Safety;
using ReTasked.Platform.Native;

namespace ReTasked.Platform.Timing;

/// <summary>Process power throttling: during playback opt out of EXECUTION_SPEED and IGNORE_TIMER_RESOLUTION throttling
/// (HighQoS), afterwards hand control back to Windows. Also reads our own priority class and EcoQoS state for Diagnostics.</summary>
public static unsafe class PowerThrottling
{
    private const uint Both = Kernel32.ProcessPowerThrottlingExecutionSpeed | Kernel32.ProcessPowerThrottlingIgnoreTimerResolution;

    /// <summary>HighQoS for the playback duration.</summary>
    public static bool OptOut() => OptOut(Set);

    /// <summary>Windows 10 does not know IGNORE_TIMER_RESOLUTION and refuses the whole call, so it gets the part it knows
    /// (it never ignores the timer resolution of a hidden window anyway).</summary>
    internal static bool OptOut(Func<uint, uint, bool> set) => set(Both, 0) || set(Kernel32.ProcessPowerThrottlingExecutionSpeed, 0);

    /// <summary>Back to the default: Windows decides.</summary>
    public static bool Restore() => Set(0, 0);

    /// <summary>Turns EcoQoS on for this process (used by the self-test of the detection).</summary>
    internal static bool ForceEcoQos() => Set(Kernel32.ProcessPowerThrottlingExecutionSpeed, Kernel32.ProcessPowerThrottlingExecutionSpeed);

    /// <summary>True when execution-speed throttling (EcoQoS) is explicitly on for this process.</summary>
    public static bool IsEcoQos()
    {
        var s = new ProcessPowerThrottlingState { Version = Kernel32.ProcessPowerThrottlingCurrentVersion };
        return Kernel32.GetProcessInformation(Kernel32.GetCurrentProcess(), Kernel32.ProcessPowerThrottling, &s, (uint)sizeof(ProcessPowerThrottlingState))
            && (s.ControlMask & Kernel32.ProcessPowerThrottlingExecutionSpeed) != 0
            && (s.StateMask & Kernel32.ProcessPowerThrottlingExecutionSpeed) != 0;
    }

    public static int PriorityClass() => (int)Kernel32.GetPriorityClass(Kernel32.GetCurrentProcess());

    /// <summary>The Diagnostics lines for our current priority and EcoQoS state (empty = not throttled).</summary>
    public static IReadOnlyList<string> Check() => ThrottleReport.Explain(PriorityClass(), IsEcoQos());

    private static bool Set(uint control, uint state)
    {
        var s = new ProcessPowerThrottlingState { Version = Kernel32.ProcessPowerThrottlingCurrentVersion, ControlMask = control, StateMask = state };
        return Kernel32.SetProcessInformation(Kernel32.GetCurrentProcess(), Kernel32.ProcessPowerThrottling, &s, (uint)sizeof(ProcessPowerThrottlingState));
    }
}

/// <summary>Keep-awake during playback only (PowerCreateRequest: not tied to a thread, released with the handle at exit).</summary>
public sealed unsafe class KeepAwake : IKeepAwake, IDisposable
{
    private readonly nint _request;
    private bool _held;

    public KeepAwake()
    {
        fixed (char* reason = "ReTasked is playing a macro")
        {
            var ctx = new ReasonContext { Version = Kernel32.PowerRequestContextVersion, Flags = Kernel32.PowerRequestContextSimpleString, SimpleReasonString = (nint)reason };
            _request = Kernel32.PowerCreateRequest(in ctx);
        }
    }

    public bool IsHeld => _held;

    public void Acquire()
    {
        if (_held || _request == -1 || _request == 0)
        {
            return;
        }

        _held = Kernel32.PowerSetRequest(_request, Kernel32.PowerRequestSystemRequired)
            & Kernel32.PowerSetRequest(_request, Kernel32.PowerRequestDisplayRequired);
    }

    public void Release()
    {
        if (!_held)
        {
            return;
        }

        Kernel32.PowerClearRequest(_request, Kernel32.PowerRequestSystemRequired);
        Kernel32.PowerClearRequest(_request, Kernel32.PowerRequestDisplayRequired);
        _held = false;
    }

    public void Dispose()
    {
        Release();
        if (_request is not 0 and not -1)
        {
            Kernel32.CloseHandle(_request);
        }
    }
}
