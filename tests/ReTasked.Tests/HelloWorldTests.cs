using Xunit;

namespace ReTasked.Tests;

// Toolchain check: proves that both runners (plain and STA/WPF) execute on this computer.
public class HelloWorldTests
{
    [Fact]
    public void S0_000_Test_runner_executes() => Assert.Equal("ReTasked", typeof(App).Assembly.GetName().Name);

    [WpfFact]
    public void S0_001_Main_window_can_be_created() => Assert.Equal("ReTasked", new MainWindow().Title);
}
