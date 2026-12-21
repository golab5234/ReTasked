using System.Globalization;
using System.Windows;
using ReTasked.Core.Model;
using ReTasked.Localization;

namespace ReTasked.Diagnostics;

/// <summary>The faithful preview of a macro that came from a file: every action, and a summary computed from the parsed actions.
/// Cancel is the default button; a macro with critical unknown actions cannot be played.</summary>
public partial class PreviewWindow : Window
{
    public PreviewWindow(Macro macro)
    {
        ArgumentNullException.ThrowIfNull(macro);
        InitializeComponent();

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
        if (s.PixelWaits > 0)
        {
            SummaryText.Text += Environment.NewLine + string.Format(CultureInfo.CurrentCulture, Loc.Get("Preview.PixelWaits"), s.PixelWaits);
        }
        var game = Core.Playback.ActionTranslator.IsGameMode(macro.Actions);
        Actions.ItemsSource = macro.Actions.Select(action => MacroPreview.Describe(action, game)).ToList();
        if (s.HasCriticalUnknown)
        {
            CriticalText.Visibility = Visibility.Visible;
            PlayButton.IsEnabled = false;
        }
    }

    private void OnPlay(object sender, RoutedEventArgs e) => DialogResult = true;
}
