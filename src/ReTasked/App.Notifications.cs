using System.ComponentModel;
using System.Diagnostics;
using System.Net.Http;
using System.Windows.Threading;
using Microsoft.Win32;
using ReTasked.Input;
using ReTasked.Localization;
using ReTasked.Notifications;
using ReTasked.Platform.Input;
using ReTasked.Platform.Monitors;
using ReTasked.Platform.Shell;
using ReTasked.Tray;
using ReTasked.Updates;

namespace ReTasked;

public partial class App
{
    private INotifier? _notifier;
    private string? _lastNotice;
    private ReleaseNotice? _release;
    private string? _channel;
    private DispatcherTimer? _updateTimer;
    private HttpClient? _updateClient;

    private static bool InstallerOptIn()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\ReTasked");
            return key?.GetValue("CheckUpdates") is 1
                && key.GetValue("InstallDir") is string folder
                && string.Equals(folder, AppContext.BaseDirectory.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or System.IO.IOException)
        {
            return false;
        }
    }

    private void StartNotifications(MainWindow window, MacroSession session, TrayHost tray)
    {
        _notifier = new NotificationRouter(() => InGame(session), key => tray.Balloon(Loc.Get(key)), window.ShowOverlay, key =>
        {
            if (key != "Updates.Available")
            {
                _lastNotice = key;
            }
            RefreshNotices();
        });
        session.Changed += (_, key, _) =>
        {
            var notice = key switch
            {
                "State.Done" or "State.Blocked" or "State.TargetGone" or "Draft.Failed" or "State.Limit" or "Helper.Lost"
                    or "State.KeyMismatch" or "State.MixedMoves" => key,
                "Pause.Elevated" => "Notice.Elevated",
                "State.Failed" => "Notice.Failed",
                _ => null,
            };
            if (notice is not null)
            {
                Dispatcher.BeginInvoke(() => _notifier.Notify(notice));
            }
        };
        _updateTimer = new DispatcherTimer(TimeSpan.FromHours(1), DispatcherPriority.Background, (_, _) => CheckUpdates(), Dispatcher);
    }

    private static bool InGame(MacroSession session)
    {
        if (session.RecordMouseMode == Core.Recording.MouseRecordMode.Game || CursorProbe.IsHiddenOrConfined())
        {
            return true;
        }

        var rect = BarNative.WindowRect(KeyState.ForegroundWindow());
        return Win32MonitorSource.Current().Monitors.Any(m => rect.X <= m.Bounds.X && rect.Y <= m.Bounds.Y
            && rect.Right >= m.Bounds.Right && rect.Bottom >= m.Bounds.Bottom);
    }

    private void RefreshNotices()
    {
        _preferences?.ShowRelease(_release);
        if (_lastNotice is { } key)
        {
            _preferences?.ShowNotice(key, key is "State.Blocked" or "Notice.Elevated" && _session?.HelperConnected != true);
        }
    }

    private async void CheckUpdates()
    {
        var channel = _settings.UpdateChannel;
        if (_channel != channel)
        {
            _updateClient?.Dispose();
            _updateClient = null;
            _channel = channel;
            _release = null;
        }
        RefreshNotices();
        if (_closing || !_settings.OnboardingDone || channel == "off" || _instance is null)
        {
            return;
        }

        var client = _updateClient ??= UpdateChecker.CreateClient();
        var current = typeof(App).Assembly.GetName().Version!;
        var release = await UpdateChecker.CheckAsync(client, _settings, current, DateTimeOffset.UtcNow, SaveSettings, CancellationToken.None);
        if (!_closing && release is not null && client == _updateClient)
        {
            _release = release;
            _notifier?.Notify("Updates.Available");
        }
    }

    private void OpenRelease()
    {
        if (_release is null)
        {
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo(_release.Page.AbsoluteUri) { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            _preferences?.ShowNotice("Updates.BrowserFailed", false);
        }
    }
}
