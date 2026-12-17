using ReTasked.Core.Diagnostics;
using Xunit;

namespace ReTasked.Core.Tests.Diagnostics;

public sealed class RedactionTests
{
    // The Users folder comes from this machine at run time, so no profile path is written into the repository.
    private static readonly string UsersRoot = Path.GetDirectoryName(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile))!;
    private static readonly string Home = Path.Combine(UsersRoot, "Jan.Kowalski");
    private static readonly Redactor Sample = new("Jan.Kowalski", "DESKTOP-ABC123", "CORP", Home, @"D:\OneDrive - Firma\Dokumenty");

    private static string Expand(string text) => text
        .Replace("{home}", Home, StringComparison.Ordinal)
        .Replace("{users}", UsersRoot, StringComparison.Ordinal)
        .Replace("{users-slash-lower}", UsersRoot.Replace('\\', '/').ToLowerInvariant(), StringComparison.Ordinal);

    [Theory]
    [InlineData(@"Could not open {home}\Documents\ReTasked\a.retask", "Jan.Kowalski")]
    [InlineData(@"path {users-slash-lower}/jan.kowalski/AppData/Local/ReTasked", "kowalski")]
    [InlineData(@"{users}\someoneelse\x", "someoneelse")]
    [InlineData(@"D:\OneDrive - Firma\Dokumenty\macro.retask", "OneDrive - Firma")]
    [InlineData("machine DESKTOP-ABC123 joined to CORP", "DESKTOP-ABC123")]
    [InlineData("machine DESKTOP-ABC123 joined to CORP", "CORP")]
    [InlineData(@"\\DESKTOP-ABC123\share\file", "DESKTOP-ABC123")]
    [InlineData(@"\\fileserver7\share\file", "fileserver7")]
    [InlineData("contact jan.kowalski@example.com now", "example.com")]
    public void M1_022_Redactor_removes_personal_data(string input, string secret)
    {
        var output = Sample.Redact(Expand(input));
        Assert.DoesNotContain(secret, output, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void M1_022_Redactor_keeps_ordinary_text()
    {
        Assert.Equal("Windows 11 build 26300.1000, CORPORATE policy", Sample.Redact("Windows 11 build 26300.1000, CORPORATE policy"));
    }

    [Fact]
    public void M1_022_Redacted_report_lists_timer_histogram_per_window_state()
    {
        var report = new DiagnosticReport();
        report.Add("System", "Windows", "26300.1000");
        report.Add("Files", "Macros folder", Path.Combine(Home, "Documents", "ReTasked"));
        report.Add("Input", "Keyboard layout", "00000415");
        report.SetTimer(TimerStats.From("visible", [10, 20, 1500, 3000], 1_000_000));
        report.SetTimer(TimerStats.From("minimised", [5, 6, 7], 1_000_000));
        report.SetTimer(TimerStats.From("hidden", [200], 1_000_000));
        report.SetTimer(TimerStats.From("visible", [1, 2], 1_000_000)); // re-run replaces

        var text = report.ToText(Sample);

        Assert.DoesNotContain("Kowalski", text, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("<folder>", text, StringComparison.Ordinal);
        Assert.Contains("- visible: 2 samples", text, StringComparison.Ordinal);
        Assert.Contains("- minimised: 3 samples", text, StringComparison.Ordinal);
        Assert.Contains("- hidden: 1 samples", text, StringComparison.Ordinal);
        Assert.Contains("0.1-1 ms 1", text, StringComparison.Ordinal);
        Assert.Equal(3, report.Timers.Count);
    }

    [Fact]
    public void M1_022_Timer_buckets_and_percentiles()
    {
        var s = TimerStats.From("visible", [5, 50, 500, 1500, 2500, 9000, -3], 1_000_000);
        Assert.Equal([2, 1, 1, 1, 1, 1], s.Buckets);
        Assert.Equal(9000, s.MaxUs);
        Assert.Equal(7, s.Samples);
    }

    [Fact]
    public void M1_022_Current_user_and_machine_are_redacted()
    {
        var r = Redactor.ForCurrentUser();
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var text = r.Redact("user " + Environment.UserName + " on " + Environment.MachineName + " at " + Path.Combine(profile, "x.txt"));
        if (Environment.UserName.Length >= 3)
        {
            Assert.DoesNotContain(Environment.UserName, text, StringComparison.OrdinalIgnoreCase);
        }

        Assert.DoesNotContain(Environment.MachineName, text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(profile, text, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void M1_037_Error_report_is_redacted_and_has_the_exception_chain()
    {
        Exception error;
        try
        {
            try
            {
                throw new FileNotFoundException(Path.Combine(Home, "Documents", "ReTasked", "secret plan.retask") + " was not found on DESKTOP-ABC123");
            }
            catch (FileNotFoundException inner)
            {
                throw new InvalidOperationException("Opening failed for Jan.Kowalski", inner);
            }
        }
        catch (InvalidOperationException e)
        {
            error = e;
        }

        var text = ErrorReport.Build(error, "0.1.0", "26300.1000", new DateTime(2026, 12, 16, 10, 0, 0, DateTimeKind.Utc), Sample);

        Assert.Contains("System.InvalidOperationException", text, StringComparison.Ordinal);
        Assert.Contains("Caused by: System.IO.FileNotFoundException", text, StringComparison.Ordinal);
        Assert.DoesNotContain("Kowalski", text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("DESKTOP-ABC123", text, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void M1_037_Issue_url_carries_no_personal_data()
    {
        var url = ErrorReport.IssueUrl("0.1.0");
        Assert.StartsWith("https://github.com/golab5234/ReTasked/issues/new?", url, StringComparison.Ordinal);
        Assert.EndsWith("&version=0.1.0", url, StringComparison.Ordinal);
    }
}
