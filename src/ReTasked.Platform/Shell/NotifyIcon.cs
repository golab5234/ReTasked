using ReTasked.Platform.Native;

namespace ReTasked.Platform.Shell;

/// <summary>A notification-area icon through Shell_NotifyIcon (version 4). The owner window must be a hidden TOP-LEVEL window:
/// the "TaskbarCreated" broadcast after an Explorer restart never reaches message-only windows. Call <see cref="Readd"/> on it.</summary>
public sealed unsafe class NotifyIcon(nint ownerHwnd, uint id, uint callbackMessage) : IDisposable
{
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
        var data = Data(0);
        Shell32.Shell_NotifyIconW(Shell32.NimDelete, in data);
        ReaddCount++;
        return Add(_icon, _tip);
    }

    /// <summary>Changes the tooltip (the recording indicator in the notification area).</summary>
    public bool SetTip(string tip)
    {
        _tip = tip ?? string.Empty;
        var data = Data(Shell32.NifTip | Shell32.NifShowTip);
        return Visible && Shell32.Shell_NotifyIconW(Shell32.NimModify, in data);
    }

    /// <summary>The documented way to make a notification-area menu close on an outside click.</summary>
    public void BringOwnerToForeground() => User32.SetForegroundWindow(ownerHwnd);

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
            UFlags = flags,
            UCallbackMessage = callbackMessage,
            HIcon = _icon,
        };
        var n = Math.Min(_tip.Length, 127);
        for (var i = 0; i < n; i++)
        {
            d.SzTip[i] = _tip[i];
        }

        return d;
    }
}
