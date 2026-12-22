using System.IO;
using Xunit;

[assembly: AssemblyFixture(typeof(ReTasked.TestSupport.DesktopLock))]

namespace ReTasked.TestSupport;

/// <summary>The test projects run at the same time, but there is one mouse, one keyboard and one window in front: a project that
/// uses real input or shows windows keeps the others out while it runs. An open file and not a semaphore: Windows closes it
/// also when a test process crashes.</summary>
public sealed class DesktopLock : IDisposable
{
    private readonly FileStream _desktop;

    public DesktopLock()
    {
        var path = Path.Combine(Path.GetTempPath(), "ReTasked.Tests.Desktop.lock");
        var end = DateTime.UtcNow.AddMinutes(15);
        while (true)
        {
            try
            {
                _desktop = new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
                return;
            }
            catch (IOException) when (DateTime.UtcNow < end)
            {
                Thread.Sleep(100);
            }
        }
    }

    public void Dispose() => _desktop.Dispose();
}
