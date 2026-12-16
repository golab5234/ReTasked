using System.Runtime.Loader;

namespace ModuleProbe.Module;

public partial class ProbeView
{
    public ProbeView()
    {
        InitializeComponent();
        Info.Text = "Wpf.Ui ALC: " + AssemblyLoadContext.GetLoadContext(typeof(Wpf.Ui.Controls.Button).Assembly)?.Name
            + "; module ALC: " + AssemblyLoadContext.GetLoadContext(typeof(ProbeView).Assembly)?.Name;
    }
}

public sealed class ProbeModule : Contracts.IProbeModule
{
    public string Name => "probe";

    public System.Windows.FrameworkElement CreateView() => new ProbeView();
}
