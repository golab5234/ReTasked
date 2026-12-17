using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using ReTasked.Localization;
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

    public event EventHandler? ShowRequested;

    public event EventHandler? ExitRequested;

    public nint Hwnd => _window?.Handle ?? 0;

    public int ReaddCount => _icon?.ReaddCount ?? 0;

    public bool Visible => _icon?.Visible ?? false;

    public bool Create(ResourceDictionary resources, string tooltip)
    {
        _window = new HwndSource(new HwndSourceParameters("ReTasked notification icon") { WindowStyle = WsPopup, Width = 0, Height = 0 });
        _window.AddHook(WndProc);
        _hicon = AppIcon.CreateHandle(resources, IconHandle.SmallIconSize);
        _icon = new NotifyIcon(_window.Handle, 1, CallbackMessage);
        return _icon.Add(_hicon.DangerousGetHandle(), tooltip);
    }

    public void SetTooltip(string tooltip) => _icon?.SetTip(tooltip);

    public void Dispose()
    {
        _icon?.Dispose();
        _hicon?.Dispose();
        _window?.Dispose();
    }

    private nint WndProc(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
    {
        if ((uint)msg == NotifyIcon.TaskbarCreatedMessage && _icon is not null)
        {
            _icon.Readd();
        }
        else if ((uint)msg == CallbackMessage)
        {
            switch ((int)(lParam & 0xFFFF))
            {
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
        var exit = new MenuItem { Header = Loc.Get("Tray.Exit") };
        exit.Click += (_, _) => ExitRequested?.Invoke(this, EventArgs.Empty);
        _icon?.BringOwnerToForeground(); // without this the menu does not close when the user clicks elsewhere
        var menu = new ContextMenu { Items = { show, exit }, Placement = PlacementMode.MousePoint };
        menu.IsOpen = true;
    }
}
