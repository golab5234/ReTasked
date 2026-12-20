using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Threading;
using ReTasked.Localization;
using ReTasked.Input;
using ReTasked.Platform.Shell;

namespace ReTasked.Tray;

/// <summary>The notification-area icon. Owns a hidden top-level window (so the TaskbarCreated broadcast after an Explorer restart
/// arrives and the icon is added again) and a small menu: Show, Exit.</summary>
public sealed class TrayHost : IDisposable
{
    private const uint CallbackMessage = 0x8001; // WM_APP + 1
    private const int WmContextMenu = 0x007B, WmLButtonUp = 0x0202, WmRButtonUp = 0x0205, NinSelect = 0x0400, NinKeySelect = 0x0401;
    private const int WsPopup = unchecked((int)0x80000000);

    private HwndSource? _window;
    private NotifyIcon? _icon;
    private IconHandle? _hicon;
    private readonly DispatcherTimer _retry = new() { Interval = TimeSpan.FromSeconds(2) };

    public event EventHandler? ShowRequested;

    public event EventHandler? ExitRequested;

    public event EventHandler? PreferencesRequested;

    public event EventHandler? StopRequested;

    public nint Hwnd => _window?.Handle ?? 0;

    public int ReaddCount => _icon?.ReaddCount ?? 0;

    public bool Visible => _icon?.Visible ?? false;

    public bool Create(ResourceDictionary resources, string tooltip, bool beta = false, bool temporary = false)
    {
        _window = new HwndSource(new HwndSourceParameters("ReTasked notification icon") { WindowStyle = WsPopup, Width = 0, Height = 0 });
        _window.AddHook(WndProc);
        _hicon = AppIcon.CreateHandle(resources, IconHandle.SmallIconSize);
        var identity = beta ? new Guid("1e678088-22b2-4864-82dc-3bb5a725a843") : new Guid("0776e408-fcfb-4270-9940-483725768de5");
        _icon = new NotifyIcon(_window.Handle, 1, CallbackMessage, temporary ? Guid.Empty : identity);
        _retry.Tick += (_, _) => Recover();
        if (!_icon.Add(_hicon.DangerousGetHandle(), tooltip))
        {
            _retry.Start();
        }
        return Visible;
    }

    private void Recover()
    {
        if (_icon?.Readd() == true)
        {
            _retry.Stop();
        }
        else
        {
            _retry.Start();
        }
    }

    public bool Balloon(string message) => _icon?.Balloon(message) == true;

    private SessionMode _shown;

    public void SetState(SessionMode mode, string tooltip, ResourceDictionary resources)
    {
        if (_shown == mode)
        {
            _icon?.SetTip(tooltip);
            return;
        }

        var previous = _hicon;
        _hicon = AppIcon.CreateHandle(resources, IconHandle.SmallIconSize, mode);
        _icon?.SetTip(tooltip, _hicon.DangerousGetHandle());
        _shown = mode;
        previous?.Dispose();
    }

    public void Dispose()
    {
        _retry.Stop();
        _icon?.Dispose();
        _hicon?.Dispose();
        _window?.Dispose();
    }

    private nint WndProc(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
    {
        if ((uint)msg == NotifyIcon.TaskbarCreatedMessage && _icon is not null)
        {
            Recover();
        }
        else if ((uint)msg == CallbackMessage)
        {
            switch ((int)(lParam & 0xFFFF))
            {
                case 0x0405: // NIN_BALLOONUSERCLICK
                    PreferencesRequested?.Invoke(this, EventArgs.Empty);
                    handled = true;
                    break;
                case WmLButtonUp or NinSelect or NinKeySelect:
                    ShowRequested?.Invoke(this, EventArgs.Empty);
                    handled = true;
                    break;
                case WmContextMenu or WmRButtonUp:
                    ShowMenu();
                    handled = true;
                    break;
            }
        }

        return 0;
    }

    private void ShowMenu()
    {
        var show = new MenuItem { Header = Loc.Get("Tray.Show") };
        show.Click += (_, _) => ShowRequested?.Invoke(this, EventArgs.Empty);
        var stop = new MenuItem { Header = Loc.Get("Bar.Stop") };
        stop.Click += (_, _) => StopRequested?.Invoke(this, EventArgs.Empty);
        var settings = new MenuItem { Header = Loc.Get("Prefs.Title") };
        settings.Click += (_, _) => PreferencesRequested?.Invoke(this, EventArgs.Empty);
        var exit = new MenuItem { Header = Loc.Get("Tray.Exit") };
        exit.Click += (_, _) => ExitRequested?.Invoke(this, EventArgs.Empty);
        _icon?.BringOwnerToForeground(); // without this the menu does not close when the user clicks elsewhere
        var menu = new ContextMenu { Items = { show, stop, settings, exit }, Placement = PlacementMode.MousePoint };
        menu.IsOpen = true;
    }
}
