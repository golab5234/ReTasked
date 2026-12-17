using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text.Json.Nodes;
using System.Windows;
using ReTasked.Core.Playback;
using ReTasked.Platform.Timing;

namespace ReTasked.Smoke;

/// <summary><c>--timing &lt;seconds&gt; &lt;visible|minimised|hidden&gt; &lt;file.json&gt;</c>: the playback wait measured with the main window in one state.
/// Deadlines are absolute QPC times 1-5 ms apart, waited on with <see cref="HighResWaiter"/> exactly like playback
/// (power throttling opt-out on, no timeBeginPeriod); the error is the QPC time after the wait minus the deadline.</summary>
public static class TimingBaseline
{
    public static (int Seconds, string State, string File)? Parse(string[] args)
    {
        ArgumentNullException.ThrowIfNull(args);
        var i = Array.IndexOf(args, "--timing");
        if (i < 0)
        {
            return null;
        }

        if (i + 3 >= args.Length || !int.TryParse(args[i + 1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var s) || s is < 1 or > 600)
        {
            throw new ArgumentException("--timing <seconds 1-600> <visible|minimised|hidden> <file.json>");
        }

        return (s, args[i + 2], args[i + 3]);
    }

    public static void Run(Window window, int seconds, string state, string file, Action done)
    {
        switch (state)
        {
            case "minimised":
                window.WindowState = WindowState.Minimized;
                break;
            case "hidden":
                window.Hide();
                break;
        }

        var thread = new Thread(() =>
        {
            try
            {
                File.WriteAllText(file, Measure(seconds, state).ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
            }
            finally
            {
                window.Dispatcher.BeginInvoke(done);
            }
        })
        {
            IsBackground = true,
            Name = "ReTasked timing baseline",
            Priority = ThreadPriority.Highest,
        };
        thread.Start();
    }

    private static JsonObject Measure(int seconds, string state)
    {
        var f = Stopwatch.Frequency;
        var errors = new List<long>(seconds * 400);
        var overshoots = new List<long>(seconds * 400);
        var throttling = PowerThrottling.Check();
        PowerThrottling.OptOut();
        try
        {
            using var stop = new StopFlag();
            long lastOvershoot = -1;
            using var waiter = new HighResWaiter(stop) { TimerOvershoot = o => { overshoots.Add(o); lastOvershoot = o; } };
            var started = Process.GetCurrentProcess().StartTime;
            var rng = new Random(1);
            var warmEnd = Stopwatch.GetTimestamp() + (f / 5);
            for (var w = Stopwatch.GetTimestamp(); w < warmEnd; w += f / 500)
            {
                waiter.WaitUntil(w); // warm-up: JIT and timer path before the first measured deadline
            }

            overshoots.Clear();
            var gc0 = GC.CollectionCount(0);
            var gc2 = GC.CollectionCount(2);
            var pause = GC.GetTotalPauseDuration();
            var late = new JsonArray();
            var due = Stopwatch.GetTimestamp() + (f / 10);
            var end = due + (seconds * f);
            while (due < end)
            {
                lastOvershoot = -1;
                waiter.WaitUntil(due);
                var error = Stopwatch.GetTimestamp() - due;
                errors.Add(error);
                if (error > f / 500 && late.Count < 20)
                {
                    // Where the time went: the timer wake-up itself (overshoot) or the spin after it; and what the runtime did meanwhile.
                    late.Add(new JsonObject
                    {
                        ["sample"] = errors.Count - 1,
                        ["us"] = error * 1_000_000 / f,
                        ["sinceProcessStartMs"] = (long)(DateTime.Now - started).TotalMilliseconds,
                        ["timerOvershootUs"] = lastOvershoot < 0 ? null : lastOvershoot * 1_000_000 / f,
                        ["gcGen0"] = GC.CollectionCount(0) - gc0,
                        ["gcPauseMs"] = Math.Round((GC.GetTotalPauseDuration() - pause).TotalMilliseconds, 2),
                        ["jitMethods"] = System.Runtime.JitInfo.GetCompiledMethodCount(),
                        ["jitMs"] = Math.Round(System.Runtime.JitInfo.GetCompilationTime().TotalMilliseconds, 1),
                        ["lockContention"] = Monitor.LockContentionCount,
                    });
                }
                due += f * rng.Next(1000, 5001) / 1_000_000;
            }

            return new JsonObject
            {
                ["state"] = state,
                ["seconds"] = seconds,
                ["samples"] = errors.Count,
                ["errorUs"] = Stats(errors, f),
                ["timerOvershootUs"] = Stats(overshoots, f),
                ["finalMarginUs"] = waiter.MarginUs,
                ["over2msSamples"] = late,
                ["gcGen0"] = GC.CollectionCount(0) - gc0,
                ["gcGen2"] = GC.CollectionCount(2) - gc2,
                ["gcPauseMs"] = Math.Round((GC.GetTotalPauseDuration() - pause).TotalMilliseconds, 2),
                ["throttlingWarnings"] = new JsonArray([.. throttling.Select(t => (JsonNode)t)]),
                ["os"] = Environment.OSVersion.VersionString,
            };
        }
        finally
        {
            PowerThrottling.Restore();
        }
    }

    private static JsonObject Stats(List<long> ticks, long f)
    {
        if (ticks.Count == 0)
        {
            return [];
        }

        var us = ticks.Select(t => t * 1_000_000.0 / f).Order().ToArray();
        double P(double q) => Math.Round(us[Math.Min(us.Length - 1, (int)(q * us.Length))], 1);
        return new JsonObject
        {
            ["p50"] = P(0.50),
            ["p99"] = P(0.99),
            ["p999"] = P(0.999),
            ["max"] = Math.Round(us[^1], 1),
            ["over1ms"] = us.Count(v => v > 1000),
            ["over2ms"] = us.Count(v => v > 2000),
        };
    }
}
