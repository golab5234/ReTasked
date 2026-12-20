using System.Globalization;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Win32;
using ReTasked.Core.Diagnostics;

namespace ReTasked.Diagnostics;

/// <summary>Global exception handling: every unhandled exception is written (redacted) to LocalAppData\ReTasked\logs and, on the UI
/// thread, shown in the <see cref="ErrorWindow"/>; the program keeps running where it can.</summary>
public sealed class ErrorHandling
{
    private readonly string _logFolder;
    private readonly Redactor _redactor = Redactor.ForCurrentUser();
    private int _showing;

    public ErrorHandling(string logFolder) => _logFolder = logFolder;

    public static string Version => typeof(ErrorHandling).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "unknown";

    /// <summary>"26300.1000 (26H2)" from the registry; never personal.</summary>
    public static string WindowsBuild()
    {
        using var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion");
        var build = key?.GetValue("CurrentBuild") as string ?? Environment.OSVersion.Version.Build.ToString(CultureInfo.InvariantCulture);
        var ubr = key?.GetValue("UBR") is int u ? u.ToString(CultureInfo.InvariantCulture) : "?";
        var display = key?.GetValue("DisplayVersion") as string ?? string.Empty;
        return build + "." + ubr + (display.Length > 0 ? " (" + display + ")" : string.Empty);
    }

    public void Install(Application app)
    {
        ArgumentNullException.ThrowIfNull(app);
        app.DispatcherUnhandledException += (_, e) =>
        {
            e.Handled = true;
            Show(e.Exception);
        };
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Log(e.ExceptionObject as Exception ?? new InvalidOperationException("Unknown error object"));
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            e.SetObserved();
            Log(e.Exception);
        };
    }

    public string Build(Exception e) => ErrorReport.Build(e, Version, WindowsBuild(), DateTime.UtcNow, _redactor);

    /// <summary>Writes the redacted report; returns it.</summary>
    public string Log(Exception e)
    {
        var report = Build(e);
        try
        {
            Directory.CreateDirectory(_logFolder);
            File.AppendAllText(Path.Combine(_logFolder, "error-" + DateTime.Now.ToString("yyyyMMdd", CultureInfo.InvariantCulture) + ".log"), report + "\n");
        }
        catch (Exception io) when (io is IOException or UnauthorizedAccessException)
        {
            // the window still shows the report
        }

        return report;
    }

    /// <summary>Logs the error and shows the error window (one at a time).</summary>
    public void Show(Exception e)
    {
        var report = Log(e);
        if (Interlocked.Exchange(ref _showing, 1) == 1)
        {
            return; // one window at a time; the log has every report
        }

        try
        {
            new ErrorWindow(report, Version).ShowDialog();
        }
        finally
        {
            Interlocked.Exchange(ref _showing, 0);
        }
    }
}
