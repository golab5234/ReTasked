using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using ReTasked.Core.Model;
using ReTasked.Localization;

namespace ReTasked.Editor;

/// <summary>Asks for the tolerance of a simpler mouse path and shows at once how many actions would stay. Changes nothing by itself.</summary>
public partial class SimplifyWindow : Window
{
    private readonly int _actions;
    private readonly Func<int, int> _stay;

    /// <param name="actions">Actions in the macro.</param>
    /// <param name="selectedRows">Null = the whole macro.</param>
    /// <param name="stay">How many actions stay with a tolerance.</param>
    /// <param name="themeResources">Theme for tests; the running program has it in its own resources.</param>
    public SimplifyWindow(int actions, int? selectedRows, Func<int, int> stay, ResourceDictionary? themeResources = null)
    {
        if (themeResources is not null)
        {
            Resources.MergedDictionaries.Add(themeResources);
        }

        _actions = actions;
        _stay = stay;
        InitializeComponent();
        Scope.Text = selectedRows is { } rows
            ? string.Format(CultureInfo.CurrentCulture, Loc.Get("Editor.Simplify.Selection"), rows)
            : Loc.Get("Editor.Simplify.All");
        Show(ToleranceBox.Text);
        Loaded += (_, _) =>
        {
            ToleranceBox.Focus();
            ToleranceBox.SelectAll();
        };
    }

    public int Tolerance { get; private set; } = -1;

    private void OnTolerance(object sender, TextChangedEventArgs e)
    {
        if (_stay is not null && Preview is not null)
        {
            Show(ToleranceBox.Text);
        }
    }

    private void Show(string text)
    {
        var valid = int.TryParse(text, NumberStyles.None, CultureInfo.CurrentCulture, out var tolerance) && tolerance <= MacroEditor.MaxTolerance;
        var stay = valid ? _stay(tolerance) : _actions;
        Tolerance = valid ? tolerance : -1;
        Do.IsEnabled = stay < _actions;
        Preview.Text = valid
            ? string.Format(CultureInfo.CurrentCulture, Loc.Get("Editor.Simplify.Preview"), stay, _actions, _actions - stay)
            : Loc.Get("Editor.Simplify.Invalid");
    }

    private void OnDo(object sender, RoutedEventArgs e) => DialogResult = true;
}
