using System.Windows;

namespace ReTasked.Themes;

/// <summary>Attached state of a bar button: "" (none), "Recording" and "Playing" (the button is filled with the state colour and its icon
/// becomes the stop square), "On" (a toggle that is switched on: accent icon). The state is never colour alone: the icon and the tooltip change too.</summary>
public static class BarProps
{
    public static readonly DependencyProperty StateProperty = DependencyProperty.RegisterAttached(
        "State", typeof(string), typeof(BarProps), new FrameworkPropertyMetadata(string.Empty));

    public static string GetState(DependencyObject o)
    {
        ArgumentNullException.ThrowIfNull(o);
        return (string)o.GetValue(StateProperty);
    }

    public static void SetState(DependencyObject o, string value)
    {
        ArgumentNullException.ThrowIfNull(o);
        o.SetValue(StateProperty, value);
    }
}
