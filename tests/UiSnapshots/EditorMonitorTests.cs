using System.Windows;
using System.Windows.Controls;
using ReTasked.Core.Model;
using ReTasked.Editor;
using ReTasked.Platform.Monitors;
using ReTasked.Themes;
using Xunit;

namespace ReTasked.UiSnapshots;

public class EditorMonitorTests
{
    [WpfFact]
    public void M2_034_Typed_coordinates_belong_to_the_monitor_that_is_there_now()
    {
        // Recorded on a monitor that is not connected any more; its old area still contains the typed point.
        var gone = new MonitorInfo(@"\\.\DISPLAY9", new PixelRect(0, 0, 800, 600), 96, true);
        var source = new Macro { Actions = { new MouseMoveAction(0, MouseTarget.FromScreen(10, 10, gone)), new WheelAction(100, 120, false) } };
        Macro? applied = null;
        var w = new EditorWindow(source, m => { applied = m; return true; }, ThemeResources.Create(AppTheme.Dark));
        var list = (ListBox)w.FindName("Timeline");
        list.SelectedIndex = 0;
        ((TextBox)w.FindName("First")).Text = "300";
        ((TextBox)w.FindName("Second")).Text = "200";
        ((Button)w.FindName("Apply")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert.NotNull(applied);
        var move = Assert.IsType<MouseMoveAction>(applied.Actions[0]);
        var now = Win32MonitorSource.Current().Monitors.First(m => m.Bounds.Contains(300, 200));
        Assert.Equal(now, move.Target.Monitor);
        Assert.Equal((300, 200), (move.Target.X, move.Target.Y));
    }
}
