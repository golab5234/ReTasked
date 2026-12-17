using System.Diagnostics;
using System.Windows;
using ReTasked.Core.Diagnostics;

namespace ReTasked.Diagnostics;

/// <summary>"Something went wrong": the redacted report, "Copy diagnostic information" and "Report a problem" (opens the issue
/// form in the browser; nothing is sent by the program).</summary>
public partial class ErrorWindow : Window
{
    private readonly string _version;

    public ErrorWindow(string report, string version)
    {
        InitializeComponent();
        _version = version;
        ReportText.Text = report;
    }

    public string Report => ReportText.Text;

    private void OnCopy(object sender, RoutedEventArgs e) => Clipboard.SetText(ReportText.Text);

    private void OnReport(object sender, RoutedEventArgs e) =>
        Process.Start(new ProcessStartInfo(ErrorReport.IssueUrl(_version)) { UseShellExecute = true })?.Dispose();

    private void OnClose(object sender, RoutedEventArgs e) => Close();
}
