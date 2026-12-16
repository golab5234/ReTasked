using System.Windows;

namespace ReTasked;

public partial class MainWindow : Window
{
    /// <param name="themeResources">Only for hosting without App (UI snapshot tests): the theme dictionary to use.</param>
    public MainWindow(ResourceDictionary? themeResources = null)
    {
        if (themeResources is not null)
        {
            Resources.MergedDictionaries.Add(themeResources);
        }

        InitializeComponent();
    }

    /// <summary>The element rendered into screenshots (the window content, without the system title bar).</summary>
    public FrameworkElement SnapshotRoot => Root;
}
