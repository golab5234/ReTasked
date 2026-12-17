using System.Globalization;
using System.Text;

namespace ReTasked.Core.Diagnostics;

/// <summary>Timer accuracy for one window state: lateness of the playback wait after the deadline.</summary>
public sealed record TimerStats(string State, int Samples, double P50Us, double P99Us, double MaxUs, IReadOnlyList<int> Buckets)
{
    public static readonly string[] BucketNames = ["<10 us", "10-100 us", "0.1-1 ms", "1-2 ms", "2-5 ms", ">5 ms"];

    public static TimerStats From(string state, IReadOnlyList<long> lateTicks, long frequency)
    {
        ArgumentNullException.ThrowIfNull(lateTicks);
        var us = lateTicks.Select(t => Math.Max(0, t) * 1_000_000.0 / frequency).Order().ToArray();
        var buckets = new int[BucketNames.Length];
        foreach (var v in us)
        {
            buckets[v switch { < 10 => 0, < 100 => 1, < 1000 => 2, < 2000 => 3, < 5000 => 4, _ => 5 }]++;
        }

        double P(double q) => us.Length == 0 ? 0 : Math.Round(us[Math.Min(us.Length - 1, (int)(q * us.Length))], 1);
        return new TimerStats(state, us.Length, P(0.5), P(0.99), us.Length == 0 ? 0 : Math.Round(us[^1], 1), buckets);
    }
}

/// <summary>The "Copy report" text. Only named facts are added (no free-form dumps), and every value passes the
/// <see cref="Redactor"/> when the text is built, so personal data cannot reach it by construction.</summary>
public sealed class DiagnosticReport
{
    private readonly List<(string Section, string Key, string Value)> _lines = [];
    private readonly List<TimerStats> _timers = [];

    public IReadOnlyList<TimerStats> Timers => _timers;

    public void Add(string section, string key, string? value) => _lines.Add((section, key, value ?? "unknown"));

    public void Add(string section, string key, long value) => Add(section, key, value.ToString(CultureInfo.InvariantCulture));

    /// <summary>Adds or replaces the measurement for a window state.</summary>
    public void SetTimer(TimerStats stats)
    {
        ArgumentNullException.ThrowIfNull(stats);
        _timers.RemoveAll(t => t.State == stats.State);
        _timers.Add(stats);
    }

    public string ToText(Redactor redactor)
    {
        ArgumentNullException.ThrowIfNull(redactor);
        var sb = new StringBuilder();
        sb.Append("ReTasked diagnostic report").Append('\n');
        foreach (var section in _lines.Select(l => l.Section).Distinct())
        {
            sb.Append('\n').Append("## ").Append(section).Append('\n');
            foreach (var (_, key, value) in _lines.Where(l => l.Section == section))
            {
                sb.Append("- ").Append(key).Append(": ").Append(redactor.Redact(value)).Append('\n');
            }
        }

        sb.Append('\n').Append("## Timer accuracy per window state").Append('\n');
        if (_timers.Count == 0)
        {
            sb.Append("- not measured yet").Append('\n');
        }

        foreach (var t in _timers)
        {
            sb.Append(CultureInfo.InvariantCulture, $"- {redactor.Redact(t.State)}: {t.Samples} samples, p50 {t.P50Us} us, p99 {t.P99Us} us, max {t.MaxUs} us; ");
            sb.AppendJoin(", ", TimerStats.BucketNames.Select((n, i) => n + " " + t.Buckets[i].ToString(CultureInfo.InvariantCulture)));
            sb.Append('\n');
        }

        return sb.ToString();
    }
}
