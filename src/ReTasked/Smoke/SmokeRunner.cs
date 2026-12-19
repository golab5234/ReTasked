using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Threading;

namespace ReTasked.Smoke;

/// <summary><c>ReTasked.exe --smoke &lt;folder&gt;</c>: the app starts normally; this writes &lt;folder&gt;/smoke.json and a PNG of the main
/// window, then exits by itself (0 = every check passed, 1 = an error, also after the 10 s watchdog).</summary>
public sealed class SmokeRunner(string folder)
{
    public const string ScreenshotName = "main-window.png";
    public const string DiagnosticsShotName = "diagnostics.png";
    private static readonly TimeSpan Watchdog = TimeSpan.FromSeconds(10);

    private readonly List<string> _errors = [];
    private bool _finished;
    private bool _trayCreated;
    private bool _hooksInstalled;
    private bool _windowShown;
    private bool _barStyles;
    private string? _screenshot;
    private string? _diagnosticsShot;
    private bool _diagnosticsRedacted;

    public string Folder { get; } = folder;

    /// <summary>When set, the Diagnostics window is opened after the main window, captured and its report checked for personal data.</summary>
    public Func<Diagnostics.DiagnosticsWindow>? DiagnosticsFactory { get; set; }

    /// <summary>When set, these windows are shown and captured (file name, window) together with the Diagnostics window.</summary>
    public Func<IReadOnlyList<(string File, Window Window)>>? ExtraWindows { get; set; }

    public static string? ParseFolder(string[] args)
    {
        ArgumentNullException.ThrowIfNull(args);
        var i = Array.IndexOf(args, "--smoke");
        return i < 0 ? null : i + 1 < args.Length && !string.IsNullOrWhiteSpace(args[i + 1]) ? args[i + 1] : throw new ArgumentException("--smoke needs a folder");
    }

    public void Error(string message) => _errors.Add(message);

    /// <summary>Waits until the window is rendered, captures it and exits.</summary>
    public void Run(MainWindow window, bool trayCreated, bool hooksInstalled)
    {
        ArgumentNullException.ThrowIfNull(window);
        _trayCreated = trayCreated;
        _hooksInstalled = hooksInstalled;
        var watchdog = new DispatcherTimer { Interval = Watchdog };
        watchdog.Tick += (_, _) =>
        {
            watchdog.Stop();
            Error("the smoke run did not finish within " + Watchdog.TotalSeconds + " s");
            Finish();
        };
        watchdog.Start();
        window.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () =>
        {
            try
            {
                _windowShown = window.IsVisible && window.IsLoaded && window.SnapshotRoot.ActualWidth > 0;
                if (!_windowShown)
                {
                    Error("the main window is not visible");
                }

                // The compact bar keeps its taskbar button without taking focus on click.
                var ex = Platform.Shell.BarNative.ExStyle(window.Handle);
                _barStyles = window.ShowInTaskbar && (ex & 0x8000000) != 0 && (ex & 0x40000) != 0
                    && (ex & 0x80) == 0 && Platform.Shell.BarNative.DisplayAffinity(window.Handle) == 0x11;
                if (!_barStyles)
                {
                    Error("the bar failed the taskbar, no-activate or capture exclusion check");
                }

                Directory.CreateDirectory(Folder);
                Snapshot.SavePng(Snapshot.Render(window.SnapshotRoot), Path.Combine(Folder, ScreenshotName));
                _screenshot = ScreenshotName;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
            {
                Error("screenshot failed: " + e.Message);
            }

            if (DiagnosticsFactory is { } factory)
            {
                var diagnostics = factory();
                diagnostics.Show();
                var extra = ExtraWindows?.Invoke() ?? [];
                foreach (var (_, w) in extra)
                {
                    w.Show();
                }
                window.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () =>
                {
                    try
                    {
                        Snapshot.SavePng(Snapshot.Render(diagnostics.SnapshotRoot), Path.Combine(Folder, DiagnosticsShotName));
                        _diagnosticsShot = DiagnosticsShotName;
                        var report = diagnostics.ReportTextValue;
                        _diagnosticsRedacted = report.Length > 0
                            && (Environment.UserName.Length < 3 || !report.Contains(Environment.UserName, StringComparison.OrdinalIgnoreCase))
                            && !report.Contains(Environment.MachineName, StringComparison.OrdinalIgnoreCase);
                        if (!_diagnosticsRedacted)
                        {
                            Error("the diagnostic report is empty or contains the user or machine name");
                        }
                    }
                    catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
                    {
                        Error("diagnostics screenshot failed: " + e.Message);
                    }

                    foreach (var (file, w) in extra)
                    {
                        try
                        {
                            Snapshot.SavePng(Snapshot.Render((FrameworkElement)System.Windows.Media.VisualTreeHelper.GetChild(w, 0)), Path.Combine(Folder, file));
                        }
                        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
                        {
                            Error(file + " screenshot failed: " + e.Message);
                        }

                        w.Close();
                    }

                    diagnostics.Close();
                    watchdog.Stop();
                    Finish();
                });
                return;
            }

            watchdog.Stop();
            Finish();
        });
    }

    /// <summary>A startup exception: recorded, smoke.json written, exit 1.</summary>
    public void Fail(Exception e)
    {
        ArgumentNullException.ThrowIfNull(e);
        Error(e.GetType().Name + ": " + e.Message);
        Finish();
    }

    private void Finish()
    {
        if (_finished)
        {
            return;
        }

        _finished = true;
        var ok = _errors.Count == 0 && _windowShown && _trayCreated && _hooksInstalled && _screenshot is not null
            && (DiagnosticsFactory is null || (_diagnosticsShot is not null && _diagnosticsRedacted));
        var json = new JsonObject
        {
            ["ok"] = ok,
            ["version"] = typeof(SmokeRunner).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "unknown",
            ["mainWindowShown"] = _windowShown,
            ["barNoActivateToolExcluded"] = _barStyles,
            ["trayCreated"] = _trayCreated,
            ["hooksInstalled"] = _hooksInstalled,
            ["screenshot"] = _screenshot,
            ["diagnosticsScreenshot"] = _diagnosticsShot,
            ["diagnosticsRedacted"] = _diagnosticsRedacted,
            ["errors"] = new JsonArray([.. _errors.Select(e => (JsonNode?)JsonValue.Create(e))]),
        };
        try
        {
            Directory.CreateDirectory(Folder);
            File.WriteAllText(Path.Combine(Folder, "smoke.json"), json.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            ok = false;
        }

        Application.Current.Shutdown(ok ? 0 : 1);
    }
}
