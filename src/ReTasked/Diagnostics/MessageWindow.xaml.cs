using System.Windows;
using System.Windows.Controls;
using ReTasked.Localization;

namespace ReTasked.Diagnostics;

/// <summary>The app's own message box (same API shape as MessageBox.Show): themed, with the app's buttons, keyboard and screen-reader support.
/// Severity is told by a coloured bar AND by the text of the message; the affirmative button is the primary one.</summary>
public partial class MessageWindow : Window
{
    private MessageBoxResult _result = MessageBoxResult.None;
    private readonly MessageBoxResult _closeResult;

    private MessageWindow(string text, string title, MessageBoxButton buttons, MessageBoxImage image, MessageBoxResult defaultResult, ResourceDictionary? themeResources)
    {
        if (themeResources is not null) { Resources.MergedDictionaries.Add(themeResources); }
        InitializeComponent();
        Title = title;
        BodyText.Text = text;
        Kind.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, image switch
        {
            MessageBoxImage.Warning => "Brush.State.Paused",
            MessageBoxImage.Error => "Brush.State.Recording",
            _ => "Brush.Accent",
        });

        var set = buttons switch
        {
            MessageBoxButton.OKCancel => new[] { (MessageBoxResult.OK, "Common.Ok"), (MessageBoxResult.Cancel, "Common.Cancel") },
            MessageBoxButton.YesNo => new[] { (MessageBoxResult.Yes, "Common.Yes"), (MessageBoxResult.No, "Common.No") },
            MessageBoxButton.YesNoCancel => new[] { (MessageBoxResult.Yes, "Common.Yes"), (MessageBoxResult.No, "Common.No"), (MessageBoxResult.Cancel, "Common.Cancel") },
            _ => new[] { (MessageBoxResult.OK, "Common.Ok") },
        };
        _closeResult = buttons switch
        {
            MessageBoxButton.OK => MessageBoxResult.OK,
            MessageBoxButton.YesNo => MessageBoxResult.No,
            _ => MessageBoxResult.Cancel,
        };

        Button? focus = null;
        var chosen = Array.Exists(set, s => s.Item1 == defaultResult) ? defaultResult : set[0].Item1;
        foreach (var (result, key) in set)
        {
            var affirmative = result is MessageBoxResult.OK or MessageBoxResult.Yes;
            var button = new Button { Content = Loc.Get(key), MinWidth = 88, Tag = result };
            if (affirmative && TryFindResource("PrimaryButton") is Style primary)
            {
                button.Style = primary;
            }

            button.IsCancel = result == _closeResult && buttons != MessageBoxButton.OK;
            button.Click += (_, _) =>
            {
                _result = result;
                Close();
            };
            Buttons.Children.Add(button);
            if (result == chosen)
            {
                focus = button;
                button.IsDefault = true;
            }
        }

        ContentRendered += (_, _) => focus?.Focus();
    }

    public static MessageBoxResult Show(Window? owner, string text, string title, MessageBoxButton buttons, MessageBoxImage image = MessageBoxImage.None, MessageBoxResult defaultResult = MessageBoxResult.None, ResourceDictionary? themeResources = null)
    {
        var window = new MessageWindow(text, title, buttons, image, defaultResult, themeResources);
        if (owner is { IsVisible: true })
        {
            window.Owner = owner;
            window.WindowStartupLocation = WindowStartupLocation.CenterOwner;
        }
        else
        {
            window.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        }

        window.ShowDialog();
        return window._result == MessageBoxResult.None ? window._closeResult : window._result;
    }

    public static MessageBoxResult Show(string text, string title, MessageBoxButton buttons, MessageBoxImage image = MessageBoxImage.None, MessageBoxResult defaultResult = MessageBoxResult.None) =>
        Show(null, text, title, buttons, image, defaultResult);
}
