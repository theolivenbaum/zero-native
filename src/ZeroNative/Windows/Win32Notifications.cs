#if ZERO_NATIVE_HAS_WEBVIEW2
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using ZeroNative.Platform;

namespace ZeroNative.Windows;

/// <summary>
/// Dependency-free native notifications built on the Shell tray balloon
/// (<c>Shell_NotifyIconW</c> + <c>NIF_INFO</c>). This avoids a WinRT toast
/// dependency (which would require AppUserModelID packaging) while still
/// surfacing a real OS notification.
///
/// A single dedicated, icon-only tray entry is registered lazily and reused for
/// every notification; each <see cref="Show"/> rewrites its balloon text via
/// <c>NIM_MODIFY | NIF_INFO</c>. Balloon clicks come back as <c>WM_USER+2</c>
/// against the owner window, which the platform maps best-effort to
/// <see cref="PlatformEvent.NotificationActivated"/>.
/// </summary>
[SupportedOSPlatform("windows")]
internal sealed class Win32Notifications : IDisposable
{
    private const string Shell32 = "shell32.dll";
    private const string User32 = "user32.dll";

    private const uint NIM_ADD = 0;
    private const uint NIM_MODIFY = 1;
    private const uint NIM_DELETE = 2;
    private const uint NIF_MESSAGE = 0x01;
    private const uint NIF_ICON = 0x02;
    private const uint NIF_INFO = 0x10;

    // Balloon info-flag icons.
    private const uint NIIF_NONE = 0x00;
    private const uint NIIF_INFO = 0x01;
    private const uint NIIF_WARNING = 0x02;
    private const uint NIIF_ERROR = 0x03;
    private const uint NIIF_NOSOUND = 0x10;

    // Callback message for this notification icon (distinct from the tray's WM_USER+1).
    internal const uint WM_NOTIFICATION = 0x0400 + 2;
    // Shell balloon notification codes delivered in the LOWORD of lParam.
    private const uint NIN_BALLOONUSERCLICK = 0x0405;

    private const uint IMAGE_ICON = 1;
    private const uint LR_LOADFROMFILE = 0x10;
    private const uint LR_DEFAULTSIZE = 0x40;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NOTIFYICONDATA
    {
        public uint cbSize;
        public IntPtr hWnd;
        public uint uID;
        public uint uFlags;
        public uint uCallbackMessage;
        public IntPtr hIcon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string szTip;
        public uint dwState;
        public uint dwStateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
        public string szInfo;
        public uint uTimeoutOrVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)]
        public string szInfoTitle;
        public uint dwInfoFlags;
        public Guid guidItem;
        public IntPtr hBalloonIcon;
    }

    [DllImport(Shell32, CharSet = CharSet.Unicode)]
    private static extern int Shell_NotifyIconW(uint dwMessage, ref NOTIFYICONDATA lpData);

    [DllImport(User32, CharSet = CharSet.Unicode)]
    private static extern IntPtr LoadImageW(IntPtr hInst, string name, uint type, int cx, int cy, uint fuLoad);

    // A fixed uID for our dedicated notification icon; chosen so it does not
    // collide with Win32Tray's uID == 1.
    private const uint IconId = 0x5A4E; // 'ZN'

    private readonly IntPtr _ownerHwnd;
    private NOTIFYICONDATA _nid;
    private bool _installed;
    private uint _nextHandle = 1;
    private uint _lastHandle;

    public Win32Notifications(IntPtr ownerHwnd)
    {
        _ownerHwnd = ownerHwnd;
    }

    /// <summary>
    /// Shows a notification balloon and returns an incrementing handle id.
    /// </summary>
    public uint Show(NotificationOptions options)
    {
        EnsureInstalled(options.IconPath);

        var handle = _nextHandle++;
        _lastHandle = handle;

        _nid.uFlags = NIF_INFO | NIF_MESSAGE | NIF_ICON;
        _nid.szInfoTitle = Truncate(options.Title, 63);
        _nid.szInfo = Truncate(options.Body, 255);
        _nid.dwInfoFlags = UrgencyToIcon(options.Urgency) | (options.Silent ? NIIF_NOSOUND : 0u);

        Shell_NotifyIconW(NIM_MODIFY, ref _nid);
        return handle;
    }

    /// <summary>
    /// Best-effort dismissal: clears the balloon by rewriting it with empty
    /// text. The Shell offers no per-balloon close handle, so any currently
    /// visible balloon is cleared regardless of <paramref name="notificationId"/>.
    /// </summary>
    public void Close(uint notificationId)
    {
        if (!_installed) return;
        _nid.uFlags = NIF_INFO;
        _nid.szInfoTitle = string.Empty;
        _nid.szInfo = string.Empty;
        _nid.dwInfoFlags = NIIF_NONE;
        Shell_NotifyIconW(NIM_MODIFY, ref _nid);
    }

    /// <summary>
    /// Invoked from the host window proc on <see cref="WM_NOTIFICATION"/>.
    /// Returns the handle of the activated notification when the balloon body
    /// was clicked, or null otherwise.
    /// </summary>
    public uint? HandleMessage(uint lParam)
    {
        var notification = lParam & 0xFFFF;
        if (notification == NIN_BALLOONUSERCLICK)
            return _lastHandle;
        return null;
    }

    private void EnsureInstalled(string? iconPath)
    {
        if (_installed)
        {
            // Refresh the icon if a new path was supplied.
            if (!string.IsNullOrEmpty(iconPath))
            {
                _nid.hIcon = LoadIconOrDefault(iconPath);
                _nid.uFlags = NIF_ICON;
                Shell_NotifyIconW(NIM_MODIFY, ref _nid);
            }
            return;
        }

        _nid = new NOTIFYICONDATA
        {
            cbSize = (uint)Marshal.SizeOf<NOTIFYICONDATA>(),
            hWnd = _ownerHwnd,
            uID = IconId,
            uFlags = NIF_MESSAGE | NIF_ICON,
            uCallbackMessage = WM_NOTIFICATION,
            hIcon = LoadIconOrDefault(iconPath),
            szTip = string.Empty,
        };
        Shell_NotifyIconW(NIM_ADD, ref _nid);
        _installed = true;
    }

    private static uint UrgencyToIcon(NotificationUrgency urgency) => urgency switch
    {
        NotificationUrgency.Critical => NIIF_ERROR,
        NotificationUrgency.Low => NIIF_NONE,
        _ => NIIF_INFO,
    };

    private static string Truncate(string? value, int max)
    {
        if (string.IsNullOrEmpty(value)) return string.Empty;
        return value.Length <= max ? value : value[..max];
    }

    private static IntPtr LoadIconOrDefault(string? path)
    {
        if (!string.IsNullOrEmpty(path) && File.Exists(path))
        {
            var icon = LoadImageW(IntPtr.Zero, path, IMAGE_ICON, 0, 0, LR_LOADFROMFILE | LR_DEFAULTSIZE);
            if (icon != IntPtr.Zero) return icon;
        }
        // Fallback: system "application" icon (IDI_APPLICATION).
        return LoadImageW(IntPtr.Zero, "#32512", IMAGE_ICON, 0, 0, LR_DEFAULTSIZE);
    }

    public void Dispose()
    {
        if (_installed)
        {
            Shell_NotifyIconW(NIM_DELETE, ref _nid);
            _installed = false;
        }
    }
}
#endif
