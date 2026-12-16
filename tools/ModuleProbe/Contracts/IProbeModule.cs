namespace ModuleProbe.Contracts;

public interface IProbeModule
{
    string Name { get; }

    System.Windows.FrameworkElement CreateView();
}
