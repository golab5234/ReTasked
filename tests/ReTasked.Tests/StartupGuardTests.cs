using ReTasked.Diagnostics;
using Xunit;

namespace ReTasked.Tests;

public sealed class StartupGuardTests
{
    [Fact]
    public void M2_035_A_start_error_is_reported_and_ends_the_process()
    {
        Exception? reported = null;
        int? exitCode = null;
        var ok = StartupGuard.Run(() => throw new InvalidOperationException("hooks"), e => reported = e, c => exitCode = c);
        Assert.False(ok);
        Assert.IsType<InvalidOperationException>(reported);
        Assert.Equal(1, exitCode);
    }

    [Fact]
    public void M2_035_A_good_start_keeps_running()
    {
        var started = false;
        Assert.True(StartupGuard.Run(() => started = true, _ => Assert.Fail("no report"), _ => Assert.Fail("no shutdown")));
        Assert.True(started);
    }
}
