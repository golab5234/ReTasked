using System.Windows.Controls;
using ReTasked.Storage;
using ReTasked.Themes;
using Xunit;

namespace ReTasked.UiSnapshots;

public class BarOptionsTests
{
    [WpfFact]
    public void M2_038_A_typed_loop_count_counts_without_leaving_the_field()
    {
        var window = new MainWindow(ThemeResources.Create(AppTheme.Dark));
        var settings = new AppSettings();
        window.Bind(settings);
        var saved = 0;
        window.SettingsChanged += (_, _) => saved++;
        var loops = Assert.IsType<TextBox>(window.FindName("LoopsBox"));
        loops.Text = "5"; // typed, then Play or exit straight away: the field never lost focus
        Assert.Equal(5, settings.Loops);
        Assert.True(saved > 0);
        loops.Text = "";
        Assert.Equal(5, settings.Loops); // an empty or bad value while typing is not taken
    }
}

public class BarAdvancedPlacementTests
{
    [System.Runtime.CompilerServices.UnsafeAccessor(System.Runtime.CompilerServices.UnsafeAccessorKind.Method, Name = "MoveToSpot")]
    private static extern void MoveToSpot(MainWindow window, ReTasked.Core.Bar.BarSpot spot);

    private static async Task Settle()
    {
        for (var i = 0; i < 5; i++)
        {
            await Task.Delay(60, TestContext.Current.CancellationToken);
            await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        }
    }

    [WpfFact]
    public async Task M2_038_Opening_the_advanced_panel_at_the_bottom_does_not_move_the_bar_for_good()
    {
        var window = new MainWindow(ThemeResources.Create(AppTheme.Dark));
        window.Bind(new AppSettings());
        window.Show();
        try
        {
            await Settle();
            MoveToSpot(window, ReTasked.Core.Bar.BarSpot.BottomCenter);
            await Settle();
            var home = ReTasked.Platform.Shell.BarNative.WindowRect(window.Handle);
            var advanced = Assert.IsType<Button>(window.FindName("AdvancedButton"));
            advanced.RaiseEvent(new System.Windows.RoutedEventArgs(Button.ClickEvent));
            await Settle();
            var open = ReTasked.Platform.Shell.BarNative.WindowRect(window.Handle);
            Assert.True(open.Y < home.Y && open.Bottom <= home.Bottom, $"the open panel stays on screen ({home} -> {open})");
            advanced.RaiseEvent(new System.Windows.RoutedEventArgs(Button.ClickEvent));
            await Settle();
            var closed = ReTasked.Platform.Shell.BarNative.WindowRect(window.Handle);
            Assert.Equal((home.X, home.Y), (closed.X, closed.Y));
        }
        finally
        {
            window.Close();
        }
    }
}
