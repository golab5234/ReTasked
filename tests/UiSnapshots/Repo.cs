using System.IO;

namespace ReTasked.UiSnapshots;

internal static class Repo
{
    public static string Root { get; } = FindRoot();

    public static string Source(string relative) => Path.Combine(Root, relative);

    public static string Artifacts(string sub)
    {
        var dir = Path.Combine(Root, "artifacts", sub);
        Directory.CreateDirectory(dir);
        return dir;
    }

    private static string FindRoot()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
        {
            if (File.Exists(Path.Combine(d.FullName, "ReTasked.slnx")))
            {
                return d.FullName;
            }
        }

        throw new InvalidOperationException("ReTasked.slnx not found above " + AppContext.BaseDirectory);
    }
}
