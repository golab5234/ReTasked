namespace ReTasked.Diagnostics;

/// <summary>A failure while the program starts is reported and ends the process. Without this the error window closes and an
/// invisible process stays behind holding the single-instance lock, so every later start only hands its files to it.</summary>
internal static class StartupGuard
{
    /// <summary>Runs the start; false when it failed, was reported and the shutdown was requested.</summary>
    public static bool Run(Action start, Action<Exception> report, Action<int> shutdown)
    {
        ArgumentNullException.ThrowIfNull(start);
        ArgumentNullException.ThrowIfNull(report);
        ArgumentNullException.ThrowIfNull(shutdown);
        try
        {
            start();
            return true;
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            report(e);
            shutdown(1);
            return false;
        }
    }
}
