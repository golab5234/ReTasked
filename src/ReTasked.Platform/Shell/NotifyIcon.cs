using ReTasked.Platform.Native;

namespace ReTasked.Platform.Shell;

/// <summary>A notification-area icon through Shell_NotifyIcon (version 4). The owner window must be a hidden TOP-LEVEL window:
/// the "TaskbarCreated" broadcast after an Explorer restart never reaches message-only windows. Call <see cref="Readd"/> on it.</summary>
public sealed unsafe class NotifyIcon(nint ownerHwnd, uint id, uint callbackMessage, Guid identity = default) : IDisposable
{
    private Guid _identity = identity;
    private nint _icon;
    private string _tip = string.Empty;

    /// <summary>The registered "TaskbarCreated" message id.</summary>
    public static uint TaskbarCreatedMessage { get; } = User32.RegisterWindowMessageW("TaskbarCreated");

    public bool Visible { get; private set; }

    /// <summary>How many times the icon was added again after a TaskbarCreated broadcast.</summary>
    public int ReaddCount { get; private set; }

    public bool Add(nint hIcon, string tip)
    {
        _icon = hIcon;
        _tip = tip;
        var data = Data(Shell32.NifMessage | Shell32.NifIcon | Shell32.NifTip | Shell32.NifShowTip);
        Visible = Shell32.Shell_NotifyIconW(Shell32.NimAdd, in data);
        if (!Visible && _identity != Guid.Empty)
        {
            // Explorer may associate an unsigned icon's GUID with a different install path.
            _identity = Guid.Empty;
            data = Data(data.UFlags & ~Shell32.NifGuid);
            Visible = Shell32.Shell_NotifyIconW(Shell32.NimAdd, in data);
        }
        if (Visible)
        {
            data.UVersion = Shell32.NotifyIconVersion4;
            Shell32.Shell_NotifyIconW(Shell32.NimSetVersion, in data);
        }

        return Visible;
    }

    /// <summary>Explorer restarted (TaskbarCreated): the old icon is gone, add it again.</summary>
    public bool Readd()
    {
        if (Visible)
        {
            var data = Data(0);
            Shell32.Shell_NotifyIconW(Shell32.NimDelete, in data);
        }
        ReaddCount++;
        return Add(_icon, _tip);
    }

    /// <summary>Changes the tooltip (the recording indicator in the notification area).</summary>
    public bool SetTip(string tip, nint icon = 0)
    {
        _tip = tip ?? string.Empty;
        if (icon != 0) { _icon = icon; }
        var data = Data(Shell32.NifTip | Shell32.NifShowTip | Shell32.NifIcon);
        return Visible && Shell32.Shell_NotifyIconW(Shell32.NimModify, in data);
    }

    /// <summary>The documented way to make a notification-area menu close on an outside click.</summary>
    public void BringOwnerToForeground() => User32.SetForegroundWindow(ownerHwnd);

    public bool Balloon(string message)
    {
        var data = Data(Shell32.NifInfo);
        const string title = "ReTasked";
        for (var i = 0; i < title.Length; i++)
        {
            data.SzInfoTitle[i] = title[i];
        }
        for (var i = 0; i < Math.Min(message.Length, 255); i++)
        {
            data.SzInfo[i] = message[i];
        }
        data.DwInfoFlags = 0x01 | 0x80; // NIIF_INFO | NIIF_RESPECT_QUIET_TIME
        return Visible && Shell32.Shell_NotifyIconW(Shell32.NimModify, in data);
    }

    public void Dispose()
    {
        if (Visible)
        {
            var data = Data(0);
            Shell32.Shell_NotifyIconW(Shell32.NimDelete, in data);
            Visible = false;
        }
    }

    private NotifyIconData Data(uint flags)
    {
        var d = new NotifyIconData
        {
            CbSize = (uint)sizeof(NotifyIconData),
            HWnd = ownerHwnd,
            UId = id,
            UFlags = flags | (_identity == Guid.Empty ? 0 : Shell32.NifGuid),
            GuidItem = _identity,
            UCallbackMessage = callbackMessage,
            HIcon = _icon,
        };
        var n = Math.Min(_tip.Length, 60);
        for (var i = 0; i < n; i++)
        {
            d.SzTip[i] = _tip[i];
        }

        return d;
    }
}
