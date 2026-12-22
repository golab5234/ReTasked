using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using ReTasked.Core.Diagnostics;
using ReTasked.Core.Recording;
using ReTasked.Input;
using ReTasked.Platform.Diagnostics;
using ReTasked.Platform.Input;
using ReTasked.Platform.Monitors;
using ReTasked.Platform.Privacy;
using ReTasked.Platform.Timing;

namespace ReTasked.Diagnostics;

/// <summary>Results of the input measurement in the Diagnostics window, kept per (pointer speed, enhance precision).</summary>
public sealed record InputMeasurement(int PointerSpeed, bool EnhancePrecision, int Sent, int RawReceived, int CursorMoved, double SendCallP50Us, double DeliveryP50Us, double DeliveryP99Us, int Lost);

/// <summary>Builds the diagnostic report from named facts only (no key history, no file names from the user's folders).</summary>
public static class DiagnosticsCollector
{
    public static DiagnosticReport Collect(MacroSession? session, HookThread? hooks, bool helperConnected, IEnumerable<TimerStats> timers, IEnumerable<InputMeasurement> inputs)
    {
        var r = new DiagnosticReport();
        r.Add("System", "ReTasked", ErrorHandling.Version);
        r.Add("System", "Windows build", ErrorHandling.WindowsBuild());
        r.Add("System", "Architecture", RuntimeInformation.OSArchitecture.ToString());
        r.Add("System", ".NET", RuntimeInformation.FrameworkDescription);
        r.Add("System", "Smart App Control", SystemProbe.SmartAppControl());
        foreach (var gpu in SystemProbe.GpuDrivers())
        {
            r.Add("System", "Display adapter", gpu);
        }

        var proc = SystemProbe.Process();
        r.Add("Process", "Priority class", proc.Priority);
        r.Add("Process", "Throttling", string.Join(" ", PowerThrottling.Check()) is { Length: > 0 } w ? w : PowerThrottling.CanRead ? "none detected" : "efficiency mode cannot be read on this Windows");
        r.Add("Process", "Handles", proc.Handles);
        r.Add("Process", "Threads", proc.Threads);
        r.Add("Process", "Private memory (MB)", proc.PrivateMb);

        r.Add("Hooks", "LowLevelHooksTimeout", HookThread.LowLevelHooksTimeout() ?? "not set (Windows default)");
        if (hooks is not null)
        {
            r.Add("Hooks", "Keyboard hook", hooks.KeyboardInstalled ? "installed" : "NOT installed");
            r.Add("Hooks", "Mouse hook", hooks.MouseInstalled ? "installed" : "NOT installed");
            r.Add("Hooks", "Hook thread priority", "Highest");
            r.Add("Hooks", "Installs (1 + reinstalls)", hooks.Installs);
            r.Add("Hooks", "Dropped records", hooks.Dropped);
        }

        if (session is not null)
        {
            foreach (var h in session.HotkeyResults)
            {
                r.Add("Hotkeys", h.Command + " (" + h.Key + ")", h.Registered ? "registered" : "not registered (hook layer still works)");
            }

            r.Add("Privacy", "Password-field detection (UI Automation)", session.FocusClassifierAvailable ? "available" : "NOT available: keys are not recorded");
            r.Add("Privacy", "UIA timeouts (connection / transaction ms)", FocusWatcher.ConnectionTimeoutMs.ToString(CultureInfo.InvariantCulture) + " / " + FocusWatcher.TransactionTimeoutMs.ToString(CultureInfo.InvariantCulture));
            r.Add("Privacy", "Pause keyboard recording key", "Pause");
        }

        r.Add("Input helper", "State", helperConnected ? "connected (administrator)" : "not running");

        var layout = Win32MonitorSource.Current();
        foreach (var m in layout.Monitors)
        {
            r.Add("Monitors", m.Id, string.Create(CultureInfo.InvariantCulture, $"{m.Bounds.Width}x{m.Bounds.Height} at ({m.Bounds.X}, {m.Bounds.Y}), {m.Dpi} dpi ({m.Dpi * 100 / 96}%){(m.Primary ? ", primary" : string.Empty)}"));
        }

        var mouse = SystemProbe.Mouse();
        r.Add("Input", "Keyboard layout", SystemProbe.KeyboardLayout());
        r.Add("Input", "Pointer speed (1-20)", mouse.Speed);
        r.Add("Input", "Enhance pointer precision", mouse.EnhancePrecision ? "on" : "off");
        r.Add("Input", "Mouse mode at the cursor", CursorProbe.AutoMode().ToString());
        foreach (var i in inputs)
        {
            r.Add(
                "Input test",
                string.Create(CultureInfo.InvariantCulture, $"speed {i.PointerSpeed}, precision {(i.EnhancePrecision ? "on" : "off")}"),
                string.Create(CultureInfo.InvariantCulture, $"sent {i.Sent} px, raw received {i.RawReceived}, cursor moved {i.CursorMoved}; SendInput call p50 {i.SendCallP50Us} us; delivery to our hook p50 {i.DeliveryP50Us} us, p99 {i.DeliveryP99Us} us, lost {i.Lost}"));
        }

        foreach (var t in timers)
        {
            r.SetTimer(t);
        }

        return r;
    }

    public static double Percentile(List<long> ticks, double q)
    {
        if (ticks.Count == 0)
        {
            return 0;
        }

        var us = ticks.Select(t => t * 1_000_000.0 / Stopwatch.Frequency).Order().ToArray();
        return Math.Round(us[Math.Min(us.Length - 1, (int)(q * us.Length))], 1);
    }
}
