using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using ReTasked.Core.Model;
using ReTasked.Editor;
using ReTasked.Localization;
using ReTasked.Smoke;
using ReTasked.Themes;
using Xunit;

namespace ReTasked.UiSnapshots;

public class EditorWindowTests
{
    [WpfTheory]
    [InlineData(27, 1, false, 27)]
    [InlineData(9, 15, false, 9)]
    [InlineData(13, 28, false, 13)]
    [InlineData(13, 28, true, 13)]
    [InlineData(0x79, 68, false, 0x79)]
    [InlineData(0x12, 56, true, 0xA5)]
    public void M2_020_Capture_sets_both_edges_of_a_pair(int vk, int scan, bool extended, int expected)
    {
        var source = new Macro { Actions = { new KeyAction(0, 65, 30, false, true), new KeyAction(30, 65, 30, false, false) } };
        Macro? applied = null;
        var w = new EditorWindow(source, m => { applied = m; return true; }, ThemeResources.Create(AppTheme.Dark));
        ((Button)w.FindName("CaptureKey")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        if (expected == 0xA5)
        {
            var ctrl = new MSG { message = 0x100, wParam = 0x11, lParam = 29 << 16 };
            Assert.True(ComponentDispatcher.RaiseThreadMessage(ref ctrl));
        }
        var msg = new MSG { message = 0x100, wParam = vk, lParam = (scan << 16) | (extended ? 0x1000000 : 0) };
        Assert.True(ComponentDispatcher.RaiseThreadMessage(ref msg));
        ((Button)w.FindName("Apply")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert.NotNull(applied);
        Assert.All(applied.Actions, a =>
        {
            var key = Assert.IsType<KeyAction>(a);
            Assert.Equal((expected, scan, extended), (key.Vk, key.ScanCode, key.Extended));
        });
    }

    [WpfFact]
    public void M2_020_Selection_commits_valid_edits_and_rejects_bad_values_without_losing_them()
    {
        var source = new Macro { Actions = { new KeyAction(0, 65, 30, false, true),
            new KeyAction(100, 65, 30, false, false), new WheelAction(500, 120, false) } };
        Macro? applied = null;
        var w = new EditorWindow(source, m => { applied = m; return true; }, ThemeResources.Create(AppTheme.Dark));
        var list = (ListBox)w.FindName("Timeline");
        var delay = (TextBox)w.FindName("Delay");
        Assert.Equal(2, list.Items.Count);
        delay.Text = "invalid";
        list.SelectedIndex = 1;
        Assert.Equal(0, list.SelectedIndex);
        Assert.Equal("invalid", delay.Text);
        delay.Text = "9";
        list.SelectedIndex = 1;
        list.SelectedItems.Add(list.Items[0]);
        delay.Text = "5";
        void Click(string name) => ((Button)w.FindName(name)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Click("Undo");
        Click("Redo");
        Assert.Null(applied);
        Click("Apply");
        Assert.NotNull(applied);
        Assert.Equal([5000L, 5100L, 10100L], applied.Actions.Select(a => a.TimeUs));
        Assert.Equal(500, source.Actions[2].TimeUs);
    }

    [WpfTheory]
    [InlineData(AppTheme.Dark, "pl")]
    [InlineData(AppTheme.Dark, "en")]
    [InlineData(AppTheme.Light, "pl")]
    [InlineData(AppTheme.HighContrast, "en")]
    [InlineData(AppTheme.Light, "en")]
    [InlineData(AppTheme.HighContrast, "pl")]
    public void M2_017_Editor_virtualises_the_timeline_and_applies_only_valid_edits(AppTheme theme, string language)
    {
        var original = new Macro();
        for (int i = 0; i < 100_000; i++)
        {
            original.Actions.Add(new MouseDeltaAction(i * 1250L, i, -i));
        }

        Macro? applied = null;
        var culture = Loc.Culture;
        Loc.Culture = CultureInfo.GetCultureInfo(language);
        var window = new EditorWindow(original, m => { applied = m; return true; }, ThemeResources.Create(theme));
        try
        {
            window.Show();
            window.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            var list = (ListBox)window.FindName("Timeline");
            Assert.Single(list.Items); // one movement
            Click("ShowPoints");
            Assert.Equal(100_001, list.Items.Count);
            window.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            Assert.NotNull(list.ItemContainerGenerator.ContainerFromIndex(0));
            Assert.Null(list.ItemContainerGenerator.ContainerFromIndex(100_000));
            list.SelectedIndex = 100_000;
            list.ScrollIntoView(list.SelectedItem);
            window.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            window.UpdateLayout();
            Assert.Null(list.ItemContainerGenerator.ContainerFromIndex(0));
            Assert.NotNull(list.ItemContainerGenerator.ContainerFromIndex(100_000));
            foreach (double scale in new[] { 1.0, 1.5, 2.5 })
            {
                var image = Snapshot.Render((FrameworkElement)VisualTreeHelper.GetChild(window, 0), scale, scale);
                Snapshot.SavePng(image, Path.Combine(Repo.Artifacts("ui"), $"editor-{theme}-{(int)(scale * 100)}-{language}.png"));
            }

            var delay = (TextBox)window.FindName("Delay");
            delay.Text = "-1";
            Click("Apply");
            Assert.Null(applied);
            delay.Text = "5";
            Click("AddDelta");
            Assert.Equal(100_002, list.Items.Count);
            Click("Remove");
            Assert.Equal(100_001, list.Items.Count);
            ((TextBox)window.FindName("First")).Text = "123";
            Click("Apply");
            Assert.NotNull(applied);
            Assert.Equal(123, Assert.IsType<MouseDeltaAction>(applied.Actions[^1]).Dx);
            Assert.Equal(5000, applied.Actions[^1].TimeUs - applied.Actions[^2].TimeUs);
            Assert.Equal(99999, Assert.IsType<MouseDeltaAction>(original.Actions[^1]).Dx);
        }
        finally
        {
            window.Close();
            Loc.Culture = culture;
        }

        void Click(string name) => ((Button)window.FindName(name)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    }
}
