using ReTasked.Platform.Elevation;

namespace ReTasked.InputHelper;

/// <summary>The elevated input helper: started by ReTasked (with the user's consent and a UAC prompt) only when a window with
/// administrator rights must receive input. Everything it does is in <see cref="HelperHost"/>.</summary>
internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        var parsed = HelperArgs.Parse(args);
        return parsed is null ? (int)HelperExit.BadArguments : (int)HelperHost.Run(parsed);
    }
}
