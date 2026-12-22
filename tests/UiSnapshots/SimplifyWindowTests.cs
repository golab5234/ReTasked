using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using ReTasked.Core.Model;
using ReTasked.Editor;
using ReTasked.Localization;
using ReTasked.Themes;
using Xunit;

namespace ReTasked.UiSnapshots;

/// <summary>The command that simplifies the mouse path, rendered to artifacts/ui/simplify-*.png.</summary>
public class SimplifyWindowTests
{
    private static readonly MonitorInfo Screen = new("A", new PixelRect(0, 0, 2560, 1440), 96, true);

    private static Macro Path(int points)
    {
        var m = new Macro();
        for (var i = 0; i < points; i++)
        {
            m.Actions.Add(new MouseMoveAction(i * 8000, MouseTarget.FromScreen(i * 5, 100 + (i % 2), Screen)));
        }

        return m;
    }

    [WpfTheory]
    [InlineData(AppTheme.Dark, "pl")]
    [InlineData(AppTheme.Light, "en")]
    [InlineData(AppTheme.HighContrast, "pl")]
    public void M2_059_The_editor_previews_simplifies_and_undoes(AppTheme theme, string language)
    {
        var culture = Loc.Culture;
        Loc.Culture = CultureInfo.GetCultureInfo(language);
        try
        {
            var editor = new EditorWindow(Path(60), _ => true, ThemeResources.Create(theme));
            editor.Show();
            var list = (ListBox)editor.FindName("Timeline");
            Assert.Single(list.Items);
            Points(); // one movement; opened, it lists every point
            Assert.Equal(61, list.Items.Count);
            editor.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () =>
            {
                var ask = Assert.IsType<SimplifyWindow>(Assert.Single(editor.OwnedWindows.Cast<Window>()));
                var box = (TextBox)ask.FindName("ToleranceBox");
                var go = (Button)ask.FindName("Do");
                foreach (var bad in new[] { "", "-1", "101", "2,5", "x" })
                {
                    box.Text = bad;
                    Assert.False(go.IsEnabled);
                    Assert.Equal(-1, ask.Tolerance);
                }

                box.Text = "2";
                var text = ((TextBlock)ask.FindName("Preview")).Text;
                Assert.Contains("60", text, StringComparison.Ordinal);
                Assert.Contains("58", text, StringComparison.Ordinal);
                TypeTextWindowTests.Snap(ask, $"simplify-{theme}-{language}");
                go.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            });
            ((Button)editor.FindName("Simplify")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Equal(2, list.Items.Count); // so far apart in time that they are two steps
            TypeTextWindowTests.Snap(editor, $"simplify-editor-{theme}-{language}");
            ((Button)editor.FindName("Undo")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Equal(61, list.Items.Count);
            Assert.False(((Button)editor.FindName("Undo")).IsEnabled); // one step
            editor.Close();

            void Points() => ((Button)editor.FindName("ShowPoints")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }
        finally
        {
            Loc.Culture = culture;
        }
    }

    [WpfFact]
    public void M2_059_The_command_is_off_in_game_mode_and_without_moves()
    {
        foreach (var actions in new MacroAction[][] { [new MouseDeltaAction(0, 1, 1), new MouseDeltaAction(8000, 1, 1)], [new WheelAction(0, 120, false)] })
        {
            var m = new Macro();
            m.Actions.AddRange(actions);
            var editor = new EditorWindow(m, _ => true, ThemeResources.Create(AppTheme.Dark));
            editor.Show();
            Assert.False(((Button)editor.FindName("Simplify")).IsEnabled);
            editor.Close();
        }
    }
}
