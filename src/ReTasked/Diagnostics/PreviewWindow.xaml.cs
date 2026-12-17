using System.Globalization;
using System.Windows;
using ReTasked.Core.Model;
using ReTasked.Localization;

namespace ReTasked.Diagnostics;

/// <summary>The faithful preview of a macro that came from a file: every action, and a summary computed from the parsed actions.
/// Cancel is the default button; a macro with critical unknown actions cannot be played.</summary>
public partial class PreviewWindow : Window
{
    /// <param name="viewOnly">The bar's Editor command: the same faithful list without the Play button (editing comes in a later version).</param>
    public PreviewWindow(Macro macro, bool viewOnly = false)
    {
        ArgumentNullException.ThrowIfNull(macro);
        InitializeComponent();
        if (viewOnly)
        {
            Title = Loc.Get("Editor.Title");
            IntroText.Visibility = Visibility.Collapsed;
            PlayButton.Visibility = Visibility.Collapsed;
        }

        var s = MacroPreview.Summarise(macro.Actions);
        SummaryText.Text = string.Format(
            CultureInfo.CurrentCulture,
            Loc.Get("Preview.Summary"),
            s.KeyPresses,
            s.Clicks,
            s.Moves,
            s.WindowSwitchKeys,
            s.UnknownActions,
            (s.DurationUs / 1_000_000.0).ToString("0.0", CultureInfo.CurrentCulture));
        Actions.ItemsSource = macro.Actions.Select(MacroPreview.Describe).ToList();
        if (s.HasCriticalUnknown)
        {
            CriticalText.Visibility = Visibility.Visible;
            PlayButton.IsEnabled = false;
        }
    }

    private void OnPlay(object sender, RoutedEventArgs e) => DialogResult = true;
}
