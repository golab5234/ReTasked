using System.Diagnostics;
using ReTasked.Core.Playback;
using ReTasked.Core.Ports;
using ReTasked.Platform.Native;

namespace ReTasked.Platform.Timing;

/// <summary>QPC as the playback clock.</summary>
public sealed class QpcClock : IClock
{
    public static readonly QpcClock Instance = new();

    public long Now => Stopwatch.GetTimestamp();

    public long Frequency => Stopwatch.Frequency;
}

/// <summary>The playback wait: a high-resolution waitable timer and the stop event are waited on together until
/// due - margin, then QPC is spun (checking the stop flag) up to the deadline. No timeBeginPeriod. The margin starts at 1 ms and adapts
/// between 0.3 and 2 ms to the largest recent timer overshoot + 50 us. One instance per playback thread (not thread-safe).</summary>
public sealed unsafe class HighResWaiter : IWaiter, IDisposable
{
    private const long MinMarginUs = 300;
    private const long MaxMarginUs = 2000;
    private readonly StopFlag _stop;
    private readonly nint _timer;
    private readonly long _freq = Stopwatch.Frequency;
    private long _marginTicks;
    private long _windowMaxOvershoot;
    private int _windowCount;

    public HighResWaiter(StopFlag stop)
    {
        _stop = stop;
        _timer = Kernel32.CreateWaitableTimerExW(0, 0, Kernel32.CreateWaitableTimerHighResolution, Kernel32.TimerAllAccess);
        if (_timer == 0)
        {
            throw new InvalidOperationException("CreateWaitableTimerExW(HIGH_RESOLUTION) failed: " + System.Runtime.InteropServices.Marshal.GetLastPInvokeError());
        }

        _marginTicks = _freq / 1000;
    }

    public long MarginUs => _marginTicks * 1_000_000 / _freq;

    /// <summary>Called with the overshoot of every timer wake (ticks past due - margin); used by the timing baseline.</summary>
    public Action<long>? TimerOvershoot { get; set; }

    internal static long RelativeTime(long ticks, long frequency) => -Math.Max(1, (long)((Int128)ticks * 10_000_000 / frequency));

    public bool WaitUntil(long dueTicks)
    {
        var wakeAt = dueTicks - _marginTicks;
        var now = Stopwatch.GetTimestamp();
        if (wakeAt - now > _freq / 10_000)
        {
            // relative due time in 100 ns units, negative = relative
            var relative = RelativeTime(wakeAt - now, _freq);
            if (!Kernel32.SetWaitableTimerEx(_timer, in relative, 0, 0, 0, 0, 0))
            {
                throw new InvalidOperationException("SetWaitableTimerEx failed: " + System.Runtime.InteropServices.Marshal.GetLastPInvokeError());
            }

            var handles = stackalloc nint[2];
            handles[0] = _timer;
            handles[1] = _stop.Event.SafeWaitHandle.DangerousGetHandle();
            var r = Kernel32.WaitForMultipleObjects(2, handles, false, Kernel32.Infinite);
            if (r == Kernel32.WaitObject0 + 1 || _stop.IsSet)
            {
                return false;
            }

            Adapt(Stopwatch.GetTimestamp() - wakeAt);
        }

        while (Stopwatch.GetTimestamp() < dueTicks)
        {
            if (_stop.IsSet)
            {
                return false;
            }

            Thread.SpinWait(8);
        }

        return !_stop.IsSet;
    }

    public void Dispose() => Kernel32.CloseHandle(_timer);

    private void Adapt(long overshoot)
    {
        TimerOvershoot?.Invoke(overshoot);
        _windowMaxOvershoot = Math.Max(_windowMaxOvershoot, overshoot);
        if (++_windowCount < 200)
        {
            // grow at once when an overshoot eats the margin, shrink only after a window of 200 wakes
            if (overshoot + (_freq * 50 / 1_000_000) > _marginTicks)
            {
                SetMargin(overshoot + (_freq * 50 / 1_000_000));
            }

            return;
        }

        SetMargin(_windowMaxOvershoot + (_freq * 50 / 1_000_000));
        _windowMaxOvershoot = 0;
        _windowCount = 0;
    }

    private void SetMargin(long ticks) =>
        _marginTicks = Math.Clamp(ticks, _freq * MinMarginUs / 1_000_000, _freq * MaxMarginUs / 1_000_000);
}
