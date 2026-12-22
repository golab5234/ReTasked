using System.Globalization;
using System.Windows;
using ReTasked.Core.Model;
using ReTasked.Localization;

namespace ReTasked.Diagnostics;

/// <summary>The faithful preview of a macro that came from a file: every action, and a summary computed from the parsed actions.
/// Cancel is the default button; a macro with critical unknown actions cannot be played.</summary>
public partial class PreviewWindow : Window
{
    /// <param name="changed">The file was approved before and has other content now.</param>
    public PreviewWindow(Macro macro, bool changed = false, ResourceDictionary? themeResources = null)
    {
        ArgumentNullException.ThrowIfNull(macro);
        if (themeResources is not null)
        {
            Resources.MergedDictionaries.Add(themeResources);
        }

        InitializeComponent();
        if (changed)
        {
            IntroText.Text = Loc.Get("Preview.Changed");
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
        if (s.PixelWaits > 0)
        {
            SummaryText.Text += Environment.NewLine + string.Format(CultureInfo.CurrentCulture, Loc.Get("Preview.PixelWaits"), s.PixelWaits);
        }

        if (s.TypedCharacters > 0)
        {
            SummaryText.Text += Environment.NewLine + string.Format(CultureInfo.CurrentCulture, Loc.Get("Preview.TypedText"), s.TypedCharacters);
        }

        foreach (var w in Core.Mapping.WindowMapper.WindowsOf(macro.Actions))
        {
            SummaryText.Text += Environment.NewLine + string.Format(CultureInfo.CurrentCulture, Loc.Get("Preview.Window"), w, w.Width, w.Height);
        }

        Actions.ItemsSource = MacroPreview.Lines(macro.Actions).ToList();
        if (s.HasCriticalUnknown)
        {
            CriticalText.Visibility = Visibility.Visible;
            PlayButton.IsEnabled = false;
        }
    }

    private void OnPlay(object sender, RoutedEventArgs e) => DialogResult = true;
}
