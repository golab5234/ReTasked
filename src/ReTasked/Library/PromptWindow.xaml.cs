using System.Windows;

namespace ReTasked.Library;

/// <summary>One-line text prompt (used for renaming a macro).</summary>
public partial class PromptWindow : Window
{
    public PromptWindow(string title, string label, string initial)
    {
        InitializeComponent();
        Title = title;
        Label.Text = label;
        Input.Text = initial;
        Loaded += (_, _) =>
        {
            Input.Focus();
            Input.SelectAll();
        };
    }

    public string Value => Input.Text.Trim();

    private void OnOk(object sender, RoutedEventArgs e)
    {
        if (Value.Length > 0)
        {
            DialogResult = true;
        }
    }
}
