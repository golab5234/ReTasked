using System.Reflection;
using System.Runtime.Versioning;
using ReTasked.Platform.Shell;
using Xunit;

namespace ReTasked.Tests;

/// <summary>The oldest Windows the program is built for: Windows 10 version 2004 (build 19041).</summary>
public sealed class WindowsSupportTests
{
    [Fact]
    public void M2_060_Every_part_of_the_program_is_built_for_Windows_10_build_19041()
    {
        foreach (var part in new[] { typeof(App).Assembly, typeof(BarNative).Assembly })
        {
            Assert.Equal("Windows10.0.19041.0", part.GetCustomAttribute<SupportedOSPlatformAttribute>()?.PlatformName);
            Assert.Equal("Windows10.0.19041.0", part.GetCustomAttribute<TargetPlatformAttribute>()?.PlatformName);
        }
    }

    [Fact]
    public void M2_060_An_unsupported_window_attribute_is_ignored()
    {
        BarNative.SetDarkTitleBar(0, true); // no such window: Windows answers with an error code, not an exception
        BarNative.SetDarkTitleBar(-1, false);
    }
}
