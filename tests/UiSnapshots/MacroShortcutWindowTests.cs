using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using ReTasked.Core.Model;
using ReTasked.Core.Safety;
using ReTasked.Core.Storage;
using ReTasked.Library;
using ReTasked.Localization;
using ReTasked.Platform.Safety;
using ReTasked.Smoke;
using ReTasked.Themes;
using Xunit;

namespace ReTasked.UiSnapshots;

/// <summary>The library with shortcuts and the window that sets one, rendered to artifacts/ui/library-*.png and shortcut-*.png.</summary>
public class MacroShortcutWindowTests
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
    public void M2_049_The_library_shows_shortcuts_and_the_shortcut_window_sets_refuses_and_removes_them(AppTheme theme, string language)
    {
        var culture = Loc.Culture;
        Loc.Culture = CultureInfo.GetCultureInfo(language);
        var root = Path.Combine(Path.GetTempPath(), "retasked-lib-" + Guid.NewGuid().ToString("N"));
        try
        {
            var library = new MacroLibrary(Path.Combine(root, "macros"));
            foreach (var name in new[] { "Farm loop", "\u017B\u00F3\u0142ty przycisk", "Fishing" })
            {
                AtomicFile.WriteMacro(Path.Combine(library.Folder, name + ".retask"), new Macro { Name = name, Actions = { new WheelAction(0, 120, false) } });
            }

            var suspended = new List<bool>();
            var shortcuts = new MacroShortcuts(LibraryIndex.Load(Path.Combine(root, "library.json")), library)
            {
                Apply = keys => [.. keys.Select(k => new MacroHotkeyRegistration(k, k.Vk != 0x77, null))],
                Suspend = suspended.Add,
            };
            shortcuts.Set("Farm loop.retask", new Hotkey(0x75));
            shortcuts.Set("gone.retask", new Hotkey(0x76, HotkeyModifiers.Control));

            var window = new LibraryWindow(library, _ => { }, () => { }, shortcuts, ThemeResources.Create(theme));
            window.Show();
            var list = (ListView)window.FindName("List");
            Assert.Equal(4, list.Items.Count); // the missing file stays visible
            Assert.Contains("F6", list.Items.Cast<object>().Select(i => i.ToString()!).First(t => t.StartsWith("Farm loop", StringComparison.Ordinal)), StringComparison.Ordinal);
            list.SelectedIndex = 3;
            Assert.False(((Button)window.FindName("OpenBtn")).IsEnabled);
            Assert.True(((Button)window.FindName("ShortcutBtn")).IsEnabled);
            Snap(window, $"library-{theme}-{language}");
            window.Close();

            var dialog = new ShortcutWindow(shortcuts, "Fishing.retask", ThemeResources.Create(theme));
            dialog.Show();
            var key = (Button)dialog.FindName("KeyButton");
            key.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.True(dialog.Capturing);
            Assert.Equal([true], suspended);
            key.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Equal([true, false], suspended);

            foreach (var refused in new Hotkey[] { new(Hotkey.VkF12), new(0x13), new('A'), new(0x75) })
            {
                dialog.Change(refused);
                Assert.Null(shortcuts.Of("Fishing.retask"));
                Assert.NotEmpty(((TextBlock)dialog.FindName("Message")).Text);
            }

            Snap(dialog, $"shortcut-refused-{theme}-{language}");
            dialog.Change(new Hotkey(0x77)); // another program owns F8
            Assert.Contains("F8", ((TextBlock)dialog.FindName("Message")).Text, StringComparison.Ordinal);
            dialog.Change(null);
            Assert.Null(shortcuts.Of("Fishing.retask"));
            key.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            dialog.Close(); // closed while typing: the global shortcuts come back
            Assert.False(suspended[^1]);
        }
        finally
        {
            Loc.Culture = culture;
            Directory.Delete(root, recursive: true);
        }
    }
}
