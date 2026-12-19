using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using ReTasked.Localization;
using ReTasked.Platform.Input;
using ReTasked.Platform.Shell;

namespace ReTasked.Notifications;

public partial class NoticeOverlay : Window
{
    private readonly DispatcherTimer _timeout = new() { Interval = TimeSpan.FromSeconds(5) };

    public NoticeOverlay(string key, ResourceDictionary resources)
    {
        Resources.MergedDictionaries.Add(resources);
        InitializeComponent();
        OverlayNotice.Text = Loc.Get(key);
        _timeout.Tick += (_, _) => Close();
        Closed += (_, _) => _timeout.Stop();
        Loaded += (_, _) => _timeout.Start();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var hwnd = new WindowInteropHelper(this).Handle;
        BarNative.SetBarStyles(hwnd, noActivate: true);
        BarNative.SetClickThrough(hwnd, true);
        BarNative.ExcludeFromCapture(hwnd);
        var foreground = BarNative.WindowRect(KeyState.ForegroundWindow());
        var areas = BarNative.WorkAreas();
        var area = areas.FirstOrDefault(a => a.Work.Contains(foreground.X + foreground.Width / 2,
            foreground.Y + foreground.Height / 2), areas.FirstOrDefault(a => a.Primary)).Work;
        SizeChanged += (_, _) =>
        {
            var box = BarNative.WindowRect(hwnd);
            BarNative.MoveTo(hwnd, area.X + Math.Max(0, (area.Width - box.Width) / 2), Math.Max(area.Y, area.Bottom - box.Height));
        };
    }
}
