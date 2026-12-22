using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using ReTasked.Core.Mapping;
using ReTasked.Core.Model;
using ReTasked.Diagnostics;
using ReTasked.Editor;
using ReTasked.Localization;
using ReTasked.Themes;
using Xunit;

namespace ReTasked.UiSnapshots;

/// <summary>Window positions in the editor and the preview, rendered to artifacts/ui/window-*.png.</summary>
public class WindowPositionWindowTests
{
    [WpfFact]
    public void M2_058_An_action_inserted_before_the_first_position_stays_in_the_window()
    {
        var at = MouseTarget.ForWindow(new WindowPoint(new WindowRef("Game", "Game", "game.exe", 800, 600, 96), 5, 5));
        Macro? applied = null;
        var editor = new EditorWindow(new Macro { Actions = { new WheelAction(0, 120, false), new MouseMoveAction(10_000, at) } }, m =>
        {
            applied = m;
            return true;
        }, ThemeResources.Create(AppTheme.Dark));
        editor.Show();
        ((ComboBox)editor.FindName("Kind")).SelectedIndex = 1;
        ((Button)editor.FindName("Insert")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); // after the wheel, before the first position
        ((Button)editor.FindName("Apply")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert.Equal(3, applied!.Actions.Count);
        var inserted = WindowMapper.TargetOf(applied.Actions[1])!.InWindow!;
        Assert.Equal((400, 300, "Game"), (inserted.X, inserted.Y, inserted.Window.Title));
    }

    [WpfTheory]
    [InlineData(AppTheme.Dark, "pl")]
    [InlineData(AppTheme.Light, "en")]
    [InlineData(AppTheme.HighContrast, "pl")]
    public void M2_058_The_editor_edits_offsets_and_the_preview_names_the_window(AppTheme theme, string language)
    {
        var culture = Loc.Culture;
        Loc.Culture = CultureInfo.GetCultureInfo(language);
        try
        {
            var window = new WindowRef("Notatki \u017C\u00F3\u0142w - Notatnik", "Notepad", "Notepad.exe", 800, 600, 96);
            var at = MouseTarget.ForWindow(new WindowPoint(window, 120, 45));
            Macro? applied = null;
            var editor = new EditorWindow(new Macro { Actions = { new MouseButtonAction(0, MouseButton.Left, true, at), new MouseButtonAction(80_000, MouseButton.Left, false, at) } }, m =>
            {
                applied = m;
                return true;
            }, ThemeResources.Create(theme));
            editor.Show();
            var x = (TextBox)editor.FindName("First");
            Assert.True(x.IsEnabled);
            x.Text = "300";
            ((ComboBox)editor.FindName("Kind")).SelectedIndex = 1;
            ((Button)editor.FindName("Insert")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); // a new move stays in the same window
            Assert.Contains("Notatnik", ((TextBlock)editor.FindName("WindowInfo")).Text, StringComparison.Ordinal);
            TypeTextWindowTests.Snap(editor, $"window-editor-{theme}-{language}");
            ((Button)editor.FindName("Apply")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Equal([(300, 45), (300, 45), (400, 300)], applied!.Actions.Select(a => WindowMapper.TargetOf(a)!.InWindow!).Select(p => (p.X, p.Y)));

            var preview = new PreviewWindow(applied, themeResources: ThemeResources.Create(theme));
            preview.Show();
            Assert.Contains("Notepad.exe", ((TextBlock)preview.FindName("SummaryText")).Text, StringComparison.Ordinal);
            TypeTextWindowTests.Snap(preview, $"window-preview-{theme}-{language}");
            preview.Close();
        }
        finally
        {
            Loc.Culture = culture;
        }
    }
}
