using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using ReTasked.Core.Safety;
using ReTasked.Localization;
using ReTasked.Platform.Safety;
using ReTasked.Storage;

namespace ReTasked.Preferences;

/// <summary>The first-run introduction: hotkeys with a conflict counter, mouse mode with a test, look and notification icon.
/// Choices are applied at once; finishing, skipping or closing the window ends it for good.</summary>
public partial class OnboardingWindow : Window
{
    public const int Steps = 3;

    private readonly AppSettings _settings;
    private readonly IReadOnlyList<HotkeyRegistration> _hotkeys;
    private readonly Action _apply;
    private readonly Action _test;
    private readonly bool _ready;

    public OnboardingWindow(AppSettings settings, IReadOnlyList<HotkeyRegistration> hotkeys, Action apply, Action test, ResourceDictionary? themeResources = null)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(hotkeys);
        ArgumentNullException.ThrowIfNull(apply);
        ArgumentNullException.ThrowIfNull(test);
        if (themeResources is not null)
        {
            Resources.MergedDictionaries.Add(themeResources);
        }

        InitializeComponent();
        _settings = settings;
        _hotkeys = hotkeys;
        _apply = apply;
        _test = test;
        (settings.MouseMode switch { "desktop" => DesktopRadio, "game" => GameRadio, _ => AutoRadio }).IsChecked = true;
        Appearance.Bind(settings, () =>
        {
            _apply();
            ShowTexts();
        });
        _ready = true;
        ShowStep(1);
    }

    public int Step { get; private set; }

    public int Conflicts => _hotkeys.Count(h => !h.Registered);

    public void ShowStep(int step)
    {
        Step = Math.Clamp(step, 1, Steps);
        HotkeysPage.Visibility = Step == 1 ? Visibility.Visible : Visibility.Collapsed;
        MousePage.Visibility = Step == 2 ? Visibility.Visible : Visibility.Collapsed;
        LookPage.Visibility = Step == 3 ? Visibility.Visible : Visibility.Collapsed;
        BackButton.IsEnabled = Step > 1;
        NextButton.Visibility = Step < Steps ? Visibility.Visible : Visibility.Collapsed;
        FinishButton.Visibility = Step == Steps ? Visibility.Visible : Visibility.Collapsed;
        NextButton.IsDefault = Step < Steps;
        FinishButton.IsDefault = Step == Steps;
        ShowTexts();
    }

    private static string NameKey(HotkeyCommand command) => command switch
    {
        HotkeyCommand.EmergencyStop => "Intro.EmergencyStop",
        HotkeyCommand.MoveBar => "Bar.MoveNext",
        _ => "Bar." + command,
    };

    /// <summary>The texts built in code (XAML strings follow the language by themselves).</summary>
    private void ShowTexts()
    {
        StepText.Text = string.Format(CultureInfo.CurrentCulture, Loc.Get("Intro.Step"), Step, Steps);
        ConflictText.Text = Conflicts == 0
            ? Loc.Get("Intro.NoConflicts")
            : string.Format(CultureInfo.CurrentCulture, Loc.Get("Intro.Conflicts"), Conflicts);
        HotkeyList.Children.Clear();
        foreach (var h in _hotkeys)
        {
            var row = new DockPanel();
            var key = new TextBlock { Text = h.Key.ToString(), Style = (Style)FindResource("Text.Body"), MinWidth = (double)FindResource("Intro.KeyWidth") };
            DockPanel.SetDock(key, Dock.Right);
            row.Children.Add(key);
            var name = Loc.Get(NameKey(h.Command));
            if (!h.Registered)
            {
                name += " - " + string.Format(CultureInfo.CurrentCulture, Loc.Get(h.Command <= HotkeyCommand.EmergencyStop ? "Intro.TakenWorks" : "Intro.Taken"), h.ProbableUser ?? Loc.Get("Warn.UnknownUser"));
            }

            var label = new TextBlock { Text = name, Style = (Style)FindResource("Text.Body"), TextWrapping = TextWrapping.Wrap };
            if (!h.Registered)
            {
                label.SetResourceReference(TextBlock.ForegroundProperty, "Brush.State.Paused");
            }

            row.Children.Add(label);
            HotkeyList.Children.Add(row);
        }
    }

    private void OnMouseMode(object sender, RoutedEventArgs e)
    {
        if (_ready && sender is RadioButton { Tag: string mode })
        {
            _settings.MouseMode = mode;
            _apply();
        }
    }

    private void OnTest(object sender, RoutedEventArgs e) => _test();

    private void OnBack(object sender, RoutedEventArgs e) => ShowStep(Step - 1);

    private void OnNext(object sender, RoutedEventArgs e) => ShowStep(Step + 1);

    private void OnFinish(object sender, RoutedEventArgs e) => Close();
}
