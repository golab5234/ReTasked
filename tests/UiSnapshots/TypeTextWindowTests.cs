using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using ReTasked.Core.Model;
using ReTasked.Diagnostics;
using ReTasked.Editor;
using ReTasked.Localization;
using ReTasked.Smoke;
using ReTasked.Themes;
using Xunit;

namespace ReTasked.UiSnapshots;

/// <summary>Typed text in the editor and in the preview of a foreign macro, rendered to artifacts/ui/text-*.png.</summary>
public class TypeTextWindowTests
{
    internal static void Snap(Window window, string name)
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
    public void M2_054_The_editor_takes_several_lines_warns_about_passwords_and_the_preview_shows_all_of_it(AppTheme theme, string language)
    {
        var culture = Loc.Culture;
        Loc.Culture = CultureInfo.GetCultureInfo(language);
        try
        {
            Macro? applied = null;
            var editor = new EditorWindow(new Macro { Actions = { new WheelAction(0, 120, false) } }, m =>
            {
                applied = m;
                return true;
            }, ThemeResources.Create(theme));
            editor.Show();
            ((ComboBox)editor.FindName("Kind")).SelectedIndex = 6;
            ((Button)editor.FindName("Insert")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var box = (TextBox)editor.FindName("TypedText");
            Assert.True(box.IsVisible);
            Assert.Contains(language == "pl" ? "hase\u0142" : "passwords", ((TextBlock)editor.FindName("TextInfo")).Text, StringComparison.Ordinal);
            box.Text = "Dzie\u0144 dobry,\r\nza\u017C\u00F3\u0142\u0107 g\u0119\u015Bl\u0105 ja\u017A\u0144 \U0001F600";
            ((Button)editor.FindName("Undo")).Focus();
            Snap(editor, $"text-editor-{theme}-{language}");
            ((Button)editor.FindName("Apply")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Equal("Dzie\u0144 dobry,\nza\u017C\u00F3\u0142\u0107 g\u0119\u015Bl\u0105 ja\u017A\u0144 \U0001F600", Assert.IsType<TypeTextAction>(applied!.Actions[1]).Text);

            var preview = new PreviewWindow(applied, changed: true, ThemeResources.Create(theme));
            preview.Show();
            Snap(preview, $"text-preview-{theme}-{language}");
            preview.Close();
        }
        finally
        {
            Loc.Culture = culture;
        }
    }

    [WpfFact]
    public void M2_054_An_empty_or_broken_text_is_not_saved()
    {
        var editor = new EditorWindow(new Macro { Actions = { new TypeTextAction(0, "abc") } }, _ => false, ThemeResources.Create(AppTheme.Dark));
        editor.Show();
        var box = (TextBox)editor.FindName("TypedText");
        foreach (var bad in new[] { "", "a\u001Bb", "\uD83D" })
        {
            box.Text = bad;
            ((Button)editor.FindName("Apply")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.True(editor.IsVisible);
            Assert.Contains("100000", ((TextBlock)editor.FindName("TextInfo")).Text, StringComparison.Ordinal);
        }

        box.Text = "abc";
        editor.Close();
    }
}
