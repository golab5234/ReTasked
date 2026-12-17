using System.Globalization;
using System.Text;

namespace ReTasked.Core.Diagnostics;

/// <summary>The text behind "Copy diagnostic information" in the error window and in the error log: exception chain and
/// stack, program version and Windows build, redacted. Nothing is sent anywhere; "Report a problem" only opens the issue form.</summary>
public static class ErrorReport
{
    public const string IssueFormUrl = "https://github.com/golab5234/ReTasked/issues/new?template=bug_report.yml";

    public static string Build(Exception error, string version, string windowsBuild, DateTime utc, Redactor redactor)
    {
        ArgumentNullException.ThrowIfNull(error);
        ArgumentNullException.ThrowIfNull(redactor);
        var sb = new StringBuilder();
        sb.Append("ReTasked error report").Append('\n');
        sb.Append("- version: ").Append(redactor.Redact(version)).Append('\n');
        sb.Append("- windows: ").Append(redactor.Redact(windowsBuild)).Append('\n');
        sb.Append("- time (UTC): ").Append(utc.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)).Append('\n');
        var depth = 0;
        for (var e = error; e is not null && depth < 8; e = e.InnerException, depth++)
        {
            sb.Append('\n').Append(depth == 0 ? "Exception: " : "Caused by: ").Append(e.GetType().FullName).Append('\n');
            sb.Append(redactor.Redact(e.Message)).Append('\n');
            sb.Append(redactor.Redact(e.StackTrace)).Append('\n');
        }

        return sb.ToString();
    }

    /// <summary>The issue form with only the version filled in (no personal data in the address); the user pastes the copied report.</summary>
    public static string IssueUrl(string version) => IssueFormUrl + "&version=" + Uri.EscapeDataString(version);
}
