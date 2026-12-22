using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;

namespace ReTasked.Editor;

/// <summary>One labelled input of the editor: name, unit, a short explanation and, when the value is wrong, what to type instead.
/// Screen readers get all of it from the input itself.</summary>
public sealed class Field : HeaderedContentControl
{
    public static readonly DependencyProperty UnitProperty = Text(nameof(Unit));
    public static readonly DependencyProperty HelpProperty = Text(nameof(Help));
    public static readonly DependencyProperty ErrorProperty = Text(nameof(Error));

    public string? Unit
    {
        get => (string?)GetValue(UnitProperty);
        set => SetValue(UnitProperty, value);
    }

    public string? Help
    {
        get => (string?)GetValue(HelpProperty);
        set => SetValue(HelpProperty, value);
    }

    public string? Error
    {
        get => (string?)GetValue(ErrorProperty);
        set => SetValue(ErrorProperty, value);
    }

    private static DependencyProperty Text(string name) =>
        DependencyProperty.Register(name, typeof(string), typeof(Field), new PropertyMetadata(null, (d, _) => ((Field)d).Describe()));

    protected override void OnHeaderChanged(object oldHeader, object newHeader)
    {
        base.OnHeaderChanged(oldHeader, newHeader);
        Describe();
    }

    protected override void OnContentChanged(object oldContent, object newContent)
    {
        base.OnContentChanged(oldContent, newContent);
        Describe();
    }

    public override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        Describe(); // a panel gets its inputs after it became the content
    }

    /// <summary>The input the error is about, when the field has more than one.</summary>
    public Control? Wrong
    {
        get => _wrong;
        set
        {
            if (_wrong == value) { return; }
            _wrong = value;
            Describe();
        }
    }

    private Control? _wrong;

    private static IEnumerable<Control> Inputs(object? content) => content switch
    {
        Button => [], // it has a name of its own
        Control input => [input],
        Panel panel => panel.Children.OfType<UIElement>().SelectMany(Inputs),
        _ => [],
    };

    private void Describe()
    {
        var help = string.Join(" ", new[] { Error, Help }.Where(t => !string.IsNullOrEmpty(t)));
        foreach (var input in Inputs(Content))
        {
            AutomationProperties.SetName(input, string.Join(" ", new[] { Header, input.Tag }.OfType<string>()) + (string.IsNullOrEmpty(Unit) ? "" : " (" + Unit + ")"));
            AutomationProperties.SetHelpText(input, help);
            if (string.IsNullOrEmpty(Error) || (Wrong is not null && Wrong != input))
            {
                input.ClearValue(BorderBrushProperty);
                input.ClearValue(BorderThicknessProperty);
                continue;
            }

            input.SetResourceReference(BorderBrushProperty, "Brush.State.Recording");
            input.BorderThickness = new Thickness(2);
        }

        if (!string.IsNullOrEmpty(Error) && GetTemplateChild("ErrorText") is TextBlock text) { Announce(text); }
    }

    /// <summary>Names of several inputs in one field: the header and the label of each.</summary>
    public void Label(TextBlock label, Control input, string text)
    {
        label.Text = text;
        input.Tag = text;
        Describe();
    }

    /// <summary>Tells a screen reader that a live text has changed.</summary>
    internal static void Announce(UIElement text)
    {
        if (AutomationPeer.ListenerExists(AutomationEvents.LiveRegionChanged))
        {
            UIElementAutomationPeer.CreatePeerForElement(text)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
        }
    }
}
