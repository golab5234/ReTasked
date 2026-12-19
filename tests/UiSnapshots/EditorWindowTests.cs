using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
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
    [InlineData(AppTheme.Dark, "pl")]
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
            Assert.NotNull(list.ItemContainerGenerator.ContainerFromIndex(0));
            Assert.Null(list.ItemContainerGenerator.ContainerFromIndex(99_999));
            list.SelectedIndex = 99_999;
            list.ScrollIntoView(list.SelectedItem);
            window.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            window.UpdateLayout();
            Assert.Null(list.ItemContainerGenerator.ContainerFromIndex(0));
            Assert.NotNull(list.ItemContainerGenerator.ContainerFromIndex(99_999));
            foreach (double scale in new[] { 1.0, 1.5, 2.5 })
            {
                var image = Snapshot.Render((FrameworkElement)VisualTreeHelper.GetChild(window, 0), scale, scale);
                Snapshot.SavePng(image, Path.Combine(Repo.Artifacts("ui"), $"editor-{theme}-{(int)(scale * 100)}.png"));
            }

            var delay = (TextBox)window.FindName("Delay");
            delay.Text = "-1";
            Click("Apply");
            Assert.Null(applied);
            delay.Text = "5";
            Click("Insert");
            Assert.Equal(100_001, list.Items.Count);
            Click("Remove");
            Assert.Equal(100_000, list.Items.Count);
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
