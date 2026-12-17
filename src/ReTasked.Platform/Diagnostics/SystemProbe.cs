using System.Diagnostics;
using System.Globalization;
using Microsoft.Win32;
using ReTasked.Platform.Native;

namespace ReTasked.Platform.Diagnostics;

/// <summary>Facts for the Diagnostics window. Read-only: nothing here changes a Windows setting.</summary>
public static unsafe class SystemProbe
{
    private const uint SpiGetMouse = 0x0003;
    private const uint SpiGetMouseSpeed = 0x0070;

    /// <summary>Pointer speed 1-20 (10 = default) and "Enhance pointer precision".</summary>
    public static (int Speed, bool EnhancePrecision) Mouse()
    {
        int speed = 0;
        var values = stackalloc int[3];
        var okSpeed = User32.SystemParametersInfoW(SpiGetMouseSpeed, 0, &speed, 0);
        var okMouse = User32.SystemParametersInfoW(SpiGetMouse, 0, values, 0);
        return (okSpeed ? speed : -1, okMouse && values[2] != 0);
    }

    /// <summary>The keyboard layout handle of the foreground thread as hex (for example 04150415 = Polish).</summary>
    public static string KeyboardLayout()
    {
        var fg = User32.GetForegroundWindow();
        var thread = fg == 0 ? 0 : User32.GetWindowThreadProcessId(fg, out _);
        return ((long)User32.GetKeyboardLayout(thread)).ToString("X8", CultureInfo.InvariantCulture);
    }

    /// <summary>Smart App Control: Off, On (enforcement), Evaluation or unknown.</summary>
    public static string SmartAppControl()
    {
        var v = Registry.GetValue(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Control\CI\Policy", "VerifiedAndReputablePolicyState", null);
        return v switch
        {
            0 => "Off",
            1 => "On (enforcement)",
            2 => "Evaluation",
            null => "unknown",
            _ => "state " + Convert.ToString(v, CultureInfo.InvariantCulture),
        };
    }

    /// <summary>Display adapters with their driver versions (registry display class; no WMI).</summary>
    public static IReadOnlyList<string> GpuDrivers()
    {
        var result = new List<string>();
        try
        {
            using var cls = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}");
            foreach (var name in cls?.GetSubKeyNames() ?? [])
            {
                if (name.Length != 4 || !name.All(char.IsAsciiDigit))
                {
                    continue;
                }

                try
                {
                    using var k = cls!.OpenSubKey(name);
                    if (k?.GetValue("DriverDesc") is string desc)
                    {
                        result.Add(desc + ", driver " + (k.GetValue("DriverVersion") as string ?? "?") + ", " + (k.GetValue("DriverDate") as string ?? "?"));
                    }
                }
                catch (System.Security.SecurityException)
                {
                    // a protected adapter key; skip it
                }
            }
        }
        catch (System.Security.SecurityException)
        {
            result.Add("not readable");
        }

        return result;
    }

    public static (int X, int Y) CursorPos() => User32.GetCursorPos(out var p) ? (p.X, p.Y) : (int.MinValue, int.MinValue);

    /// <summary>Handles, threads and private memory of this process (for the 1-hour growth check).</summary>
    public static (int Handles, int Threads, long PrivateMb, string Priority) Process()
    {
        using var p = System.Diagnostics.Process.GetCurrentProcess();
        return (p.HandleCount, p.Threads.Count, p.PrivateMemorySize64 / (1024 * 1024), p.PriorityClass.ToString());
    }

    /// <summary>Lateness of the playback wait (HighResWaiter, no timeBeginPeriod) for <paramref name="duration"/>, in QPC ticks.</summary>
    public static List<long> MeasureTimer(TimeSpan duration)
    {
        var f = Stopwatch.Frequency;
        var late = new List<long>(8192);
        using var stop = new Core.Playback.StopFlag();
        using var waiter = new Timing.HighResWaiter(stop);
        var rng = new Random(1);
        var warmEnd = Stopwatch.GetTimestamp() + (f / 10);
        for (var w = Stopwatch.GetTimestamp(); w < warmEnd; w += f / 500)
        {
            waiter.WaitUntil(w);
        }

        var due = Stopwatch.GetTimestamp() + (f / 50);
        var end = due + (long)(duration.TotalSeconds * f);
        while (due < end)
        {
            waiter.WaitUntil(due);
            late.Add(Stopwatch.GetTimestamp() - due);
            due += f * rng.Next(1000, 5001) / 1_000_000;
        }

        return late;
    }
}
