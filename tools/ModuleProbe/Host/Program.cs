// Module-loading probe. Usage: Host <shared|isolated> <path to Module.dll> <output folder>
//   shared   - the module ALC returns null for assemblies already loaded in Default (contracts, Wpf.Ui): one copy
//   isolated - the module ALC shares only the contracts and loads its own copy of Wpf.Ui from the module folder
using System.IO;
using System.Reflection;
using System.Runtime.Loader;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ModuleProbe.Contracts;

internal sealed class ModuleContext : AssemblyLoadContext
{
    private readonly AssemblyDependencyResolver resolver;
    private readonly bool shareAll;

    public ModuleContext(string modulePath, bool shareAll)
        : base("module", isCollectible: false)
    {
        resolver = new AssemblyDependencyResolver(modulePath);
        this.shareAll = shareAll;
    }

    protected override Assembly? Load(AssemblyName name)
    {
        bool inDefault = Default.Assemblies.Any(a => AssemblyName.ReferenceMatchesDefinition(a.GetName(), name));
        if (inDefault && (shareAll || name.Name == "Contracts"))
        {
            return null; // fall back to Default: one copy of the type
        }
        string? path = resolver.ResolveAssemblyToPath(name);
        return path == null ? null : LoadFromAssemblyPath(path);
    }

    protected override IntPtr LoadUnmanagedDll(string unmanagedDllName)
    {
        string? path = resolver.ResolveUnmanagedDllToPath(unmanagedDllName);
        return path == null ? IntPtr.Zero : LoadUnmanagedDllFromPath(path);
    }
}

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        string mode = args[0];
        string modulePath = Path.GetFullPath(args[1]);
        string outDir = Path.GetFullPath(args[2]);
        Directory.CreateDirectory(outDir);
        var log = new StringBuilder();
        void W(string s)
        {
            Console.WriteLine(s);
            log.AppendLine(s);
        }

        int rc = 0;
        W($"ModuleProbe {mode} {DateTime.Now:yyyy-MM-dd HH:mm:ss} {System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription}");
        try
        {
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            // The host uses Wpf.Ui first, as the real application does (registers its dependency properties in Default).
            _ = new Wpf.Ui.Controls.TextBlock { Text = "host" };
            W("Host: Wpf.Ui loaded in " + AssemblyLoadContext.GetLoadContext(typeof(Wpf.Ui.Controls.TextBlock).Assembly)?.Name);

            var alc = new ModuleContext(modulePath, mode == "shared");
            Assembly asm = alc.LoadFromAssemblyPath(modulePath);
            Type t = asm.GetType("ModuleProbe.Module.ProbeModule", throwOnError: true)!;
            var module = (IProbeModule)Activator.CreateInstance(t)!;
            W($"Module '{module.Name}' created; contract cast OK");

            FrameworkElement view = module.CreateView();
            var win = new Window { Content = view, SizeToContent = SizeToContent.WidthAndHeight, Title = "ModuleProbe " + mode, ShowActivated = false };
            win.Show();
            view.UpdateLayout();
            var rtb = new RenderTargetBitmap((int)view.ActualWidth, (int)view.ActualHeight, 96, 96, PixelFormats.Pbgra32);
            rtb.Render(view);
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(rtb));
            string png = Path.Combine(outDir, $"module-{mode}.png");
            using (FileStream fs = File.Create(png))
            {
                enc.Save(fs);
            }
            W($"View rendered {view.ActualWidth}x{view.ActualHeight} -> {png}");
            W("Wpf.Ui copies loaded: " + AppDomain.CurrentDomain.GetAssemblies().Count(a => a.GetName().Name == "Wpf.Ui"));
            win.Close();
            app.Shutdown();
        }
        catch (Exception ex)
        {
            rc = 1;
            Exception e = ex;
            while (e.InnerException != null)
            {
                e = e.InnerException;
            }
            W($"FAILED: {ex.GetType().Name}: {ex.Message}");
            W($"Innermost: {e.GetType().Name}: {e.Message}");
        }
        File.WriteAllText(Path.Combine(outDir, $"module-{mode}.txt"), log.ToString());
        return rc;
    }
}
