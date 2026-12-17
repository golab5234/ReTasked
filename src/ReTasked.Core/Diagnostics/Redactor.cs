using System.Text.RegularExpressions;

namespace ReTasked.Core.Diagnostics;

/// <summary>Removes personal data from any text that leaves the program (diagnostic report, error window, log):
/// the profile folder, every path of a profile in the Users folder, the user, machine and domain names, e-mail addresses and UNC host names.</summary>
public sealed partial class Redactor
{
    private readonly string[] _paths;
    private readonly (string Value, string Mark)[] _words;

    /// <param name="userName">Environment.UserName.</param>
    /// <param name="machineName">Environment.MachineName.</param>
    /// <param name="domainName">Environment.UserDomainName.</param>
    /// <param name="paths">Folders that identify the user (profile, OneDrive, Documents); replaced by a placeholder.</param>
    public Redactor(string? userName, string? machineName, string? domainName, params string?[] paths)
    {
        _paths = [.. paths.Where(p => !string.IsNullOrWhiteSpace(p)).Select(p => p!.TrimEnd('\\', '/')).Where(p => p.Length > 3).OrderByDescending(p => p.Length)];
        var words = new List<(string, string)>();
        Add(words, userName, "<user>");
        Add(words, machineName, "<machine>");
        if (!string.Equals(domainName, machineName, StringComparison.OrdinalIgnoreCase))
        {
            Add(words, domainName, "<domain>");
        }

        _words = [.. words.OrderByDescending(w => w.Item1.Length)];
    }

    /// <summary>A redactor for the current user and computer.</summary>
    public static Redactor ForCurrentUser() => new(
        Environment.UserName,
        Environment.MachineName,
        Environment.UserDomainName,
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
        Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        Environment.GetEnvironmentVariable("OneDrive"));

    public string Redact(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return string.Empty;
        }

        var s = text;
        foreach (var p in _paths)
        {
            s = s.Replace(p, "<folder>", StringComparison.OrdinalIgnoreCase);
            s = s.Replace(p.Replace('\\', '/'), "<folder>", StringComparison.OrdinalIgnoreCase);
        }

        s = UsersPath().Replace(s, m => m.Groups[1].Value + "<user>");
        s = Email().Replace(s, "<email>");
        s = Unc().Replace(s, @"\\<host>\");
        foreach (var (value, mark) in _words)
        {
            s = Regex.Replace(s, @"(?<![\p{L}\p{N}])" + Regex.Escape(value) + @"(?![\p{L}\p{N}])", mark, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
        }

        return s;
    }

    private static void Add(List<(string, string)> words, string? value, string mark)
    {
        // One- and two-letter names would erase ordinary text; their paths are still caught by the path rules.
        if (!string.IsNullOrWhiteSpace(value) && value.Trim().Length >= 3)
        {
            words.Add((value.Trim(), mark));
        }
    }

    [GeneratedRegex(@"([A-Za-z]:[\\/]+Users[\\/]+)[^\\/\s""'<>|:*?]+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, 1000)]
    private static partial Regex UsersPath();

    [GeneratedRegex(@"[\p{L}\p{N}._%+-]+@[\p{L}\p{N}-]+(\.[\p{L}\p{N}-]+)+", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex Email();

    [GeneratedRegex(@"\\\\[^\\/\s]+\\", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex Unc();
}
