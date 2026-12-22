using Xunit;

[assembly: AssemblyFixture(typeof(ReTasked.TestSupport.DesktopLock))]

namespace ReTasked.TestSupport;

/// <summary>The test projects run at the same time, but there is one mouse, one keyboard and one window in front: a project that
/// uses real input or shows windows keeps the others out while it runs. A semaphore, not a mutex: the fixture may end on another thread.</summary>
public sealed class DesktopLock : IDisposable
{
    private readonly Semaphore _desktop = new(1, 1, @"Local\ReTasked.Tests.Desktop");

    public DesktopLock()
    {
        if (!_desktop.WaitOne(TimeSpan.FromMinutes(15)))
        {
            _desktop.Dispose();
            throw new TimeoutException("Another test project did not release the mouse and the keyboard.");
        }
    }

    public void Dispose()
    {
        _desktop.Release();
        _desktop.Dispose();
    }
}
