using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using ReTasked.Core.Model;
using ReTasked.Core.Safety;
using ReTasked.Editor;
using ReTasked.Localization;
using ReTasked.Platform.Monitors;
using ReTasked.Platform.Safety;
using ReTasked.Preferences;
using ReTasked.Smoke;
using ReTasked.Storage;
using ReTasked.Themes;
using Xunit;

namespace ReTasked.UiSnapshots;

/// <summary>The Shortcuts settings page and the colour wait in the editor, rendered to artifacts/ui/hotkeys-*.png and pixel-*.png.</summary>
public class HotkeysAndPixelTests
{
    private static void Snap(Window window, string name)
    {
        window.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
        window.UpdateLayout();
        foreach (var scale in new[] { 1.0, 1.5, 2.5 })
        {
            var image = Snapshot.Render((FrameworkElement)VisualTreeHelper.GetChild(window, 0), scale, scale);
            Snapshot.SavePng(image, Path.Combine(Repo.Artifacts("ui"), $"{name}-{(int)(scale * 100)}.png"));
        }
    }

    [WpfTheory]
    [InlineData(AppTheme.Dark, "pl")]
    [InlineData(AppTheme.Light, "en")]
    [InlineData(AppTheme.HighContrast, "pl")]
    [InlineData(AppTheme.HighContrast, "en")]
    public void M2_045_Shortcuts_page_takes_a_pressed_shortcut_refuses_rule_breaks_and_restores_shortcuts_after_typing(AppTheme theme, string language)
    {
        var culture = Loc.Culture;
        Loc.Culture = CultureInfo.GetCultureInfo(language);
        var window = new SettingsWindow(new AppSettings(), () => { }, ThemeResources.Create(theme));
        var applied = new List<HotkeySettings>();
        var suspended = new List<bool>();
        try
        {
            window.BindHotkeys(HotkeySettings.Default, repaired: false, keys =>
            {
                applied.Add(keys);
                return keys.Assigned().Select(a => new HotkeyRegistration(a.Command, a.Key, a.Key.Vk != Hotkey.VkF12, 0, null)).ToList();
            }, suspended.Add, () => true);
            window.Show();
            window.ShowPage(true);
            var panel = (HotkeysPanel)window.FindName("Hotkeys");

            // Typing a shortcut suspends every global shortcut; leaving the field (or the window) always restores them.
            var row = FindButton(panel, "Hotkey.play");
            row.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.True(panel.Capturing);
            Assert.Equal([true], suspended);
            Snap(window, $"hotkeys-capture-{theme}-{language}");
            panel.EndCapture();
            Assert.False(panel.Capturing);
            Assert.Equal([true, false], suspended);

            panel.Change(HotkeyCommand.Play, new Hotkey('P', HotkeyModifiers.Control));
            Assert.Equal(new Hotkey('P', HotkeyModifiers.Control), Assert.Single(applied).Play);
            Assert.Equal("Ctrl+P", (string)row.Content);

            foreach (var refused in new Hotkey[]
            {
                new('A'), new(Hotkey.VkF12), new(0x20), new('R', HotkeyModifiers.Win), new('R', HotkeyModifiers.Control | HotkeyModifiers.Alt),
                new(0x13), new(Hotkey.VkF12, HotkeyModifiers.Control), new('P', HotkeyModifiers.Control),
            })
            {
                panel.Change(HotkeyCommand.Record, refused);
                Assert.Single(applied);
                Assert.False(string.IsNullOrEmpty(((TextBlock)panel.FindName("Message")).Text));
            }

            Snap(window, $"hotkeys-refused-{theme}-{language}");
            panel.Change(HotkeyCommand.EmergencyStop, null);
            Assert.Null(applied[^1].EmergencyStop);
            var warnings = (TextBlock)panel.FindName("Warnings");
            Assert.Contains(Loc.Get("Hotkeys.Warn.StopOff"), warnings.Text, StringComparison.Ordinal);
            FindButton(panel, "HotkeysResetAll").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Equal(HotkeySettings.Default.Play, applied[^1].Play);
            Assert.Equal(HotkeySettings.Default.EmergencyStop, applied[^1].EmergencyStop);
            Assert.Contains(Loc.Get("Hotkeys.Warn.F12"), warnings.Text, StringComparison.Ordinal);

            row.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.True(panel.Capturing);
        }
        finally
        {
            window.Close();
            Loc.Culture = culture;
        }

        Assert.False(suspended[^1]); // closing the window while typing brings the shortcuts back
    }

    private static Button FindButton(DependencyObject root, string automationId) =>
        Logical(root).OfType<Button>().FirstOrDefault(b => System.Windows.Automation.AutomationProperties.GetAutomationId(b) == automationId)
        ?? throw new InvalidOperationException(automationId + " not found");

    private static IEnumerable<DependencyObject> Logical(DependencyObject root)
    {
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
        {
            yield return child;
            foreach (var inner in Logical(child))
            {
                yield return inner;
            }
        }
    }

    [WpfTheory]
    [InlineData(AppTheme.Dark, "pl")]
    [InlineData(AppTheme.Light, "en")]
    [InlineData(AppTheme.HighContrast, "en")]
    public void M2_048_Editor_edits_a_colour_wait_and_warns_when_it_sits_inside_a_held_key(AppTheme theme, string language)
    {
        var monitor = Win32MonitorSource.Current().Primary;
        var x = monitor.Bounds.X + 10;
        var y = monitor.Bounds.Y + 10;
        var source = new Macro
        {
            Actions =
            {
                new KeyAction(0, 65, 30, false, true),
                new PixelWaitAction(1000, x, y, monitor, 0x336699, 10, 30_000, PixelTimeoutAction.Stop, false),
                new KeyAction(2000, 65, 30, false, false),
            },
        };
        Macro? applied = null;
        var culture = Loc.Culture;
        Loc.Culture = CultureInfo.GetCultureInfo(language);
        var window = new EditorWindow(source, m => { applied = m; return true; }, ThemeResources.Create(theme));
        try
        {
            window.Show();
            window.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            var list = (ListBox)window.FindName("Timeline");
            Assert.Equal(3, list.Items.Count); // a wait between a press and its release keeps the pair apart
            list.SelectedIndex = 1;
            window.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            Assert.Equal(Visibility.Visible, ((FrameworkElement)window.FindName("PixelPanel")).Visibility);
            Assert.Equal("#336699", ((TextBox)window.FindName("ColorBox")).Text);
            var info = ((TextBlock)window.FindName("PixelInfo")).Text;
            Assert.Contains(Loc.Get("Editor.Pixel.Held"), info, StringComparison.Ordinal);
            Assert.Contains(Loc.Get("Editor.Pixel.HoverHint"), info, StringComparison.Ordinal);
            Snap(window, $"pixel-editor-{theme}-{language}");

            ((TextBox)window.FindName("ToleranceBox")).Text = "300";
            Click("Apply");
            Assert.Null(applied);
            ((TextBox)window.FindName("ToleranceBox")).Text = "20";
            ((TextBox)window.FindName("TimeoutBox")).Text = "2.5".Replace(".", CultureInfo.CurrentCulture.NumberFormat.NumberDecimalSeparator, StringComparison.Ordinal);
            ((ComboBox)window.FindName("OnTimeoutChoice")).SelectedIndex = 1;
            Click("Apply");
            var wait = Assert.IsType<PixelWaitAction>(Assert.IsType<Macro>(applied).Actions[1]);
            Assert.Equal((20, 2500, PixelTimeoutAction.Continue, x, y), (wait.Tolerance, wait.TimeoutMs, wait.OnTimeout, wait.X, wait.Y));
        }
        finally
        {
            window.Close();
            Loc.Culture = culture;
        }

        void Click(string name) => ((Button)window.FindName(name)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    }

    [WpfFact]
    public void M2_048_Editor_inserts_a_colour_wait_with_the_defaults()
    {
        Macro? applied = null;
        var window = new EditorWindow(new Macro { Actions = { new WheelAction(0, 120, false) } }, m => { applied = m; return true; }, ThemeResources.Create(AppTheme.Dark));
        try
        {
            window.Show();
            ((ComboBox)window.FindName("Kind")).SelectedIndex = 5;
            ((Button)window.FindName("Insert")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            ((Button)window.FindName("Apply")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var wait = Assert.IsType<PixelWaitAction>(Assert.IsType<Macro>(applied).Actions[^1]);
            Assert.Equal((PixelWaitAction.DefaultTolerance, PixelWaitAction.DefaultTimeoutMs, PixelTimeoutAction.Stop),
                (wait.Tolerance, wait.TimeoutMs, wait.OnTimeout));
        }
        finally
        {
            window.Close();
        }
    }
}
