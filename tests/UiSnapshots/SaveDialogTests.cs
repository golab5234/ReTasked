using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using ReTasked.Storage;
using ReTasked.Themes;
using Xunit;

namespace ReTasked.UiSnapshots;

/// <summary>The real save-flow dialogs, answered with the keyboard default (Enter).</summary>
public class SaveDialogTests
{
    /// <summary>Presses Enter in the next message window: clicks its default button.</summary>
    private static void PressEnterInNextDialog() =>
        Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () =>
        {
            var window = PresentationSource.CurrentSources.OfType<PresentationSource>().Select(s => s.RootVisual).OfType<Window>()
                .Single(w => w.GetType().Name == "MessageWindow");
            var button = ((Panel)window.FindName("Buttons")).Children.OfType<Button>().Single(b => b.IsDefault);
            button.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        });

    [WpfFact]
    public void M2_025_Enter_in_the_replace_question_keeps_the_existing_file()
    {
        var dialogs = new WpfSaveDialogs(() => null, Path.GetTempPath(), ThemeResources.Create(AppTheme.Dark));
        PressEnterInNextDialog();
        Assert.False(dialogs.ConfirmOverwrite(Path.Combine(Path.GetTempPath(), "Recording.retask")));
    }
}
