using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using ZeroNative.Platform;

namespace ZeroNative.MacOS;

/// <summary>
/// Native notifications via the UserNotifications framework
/// (<c>UNUserNotificationCenter</c>). Each call to <see cref="Show"/> returns an
/// incrementing uint handle; an id-&gt;identifier map lets <see cref="Close"/>
/// withdraw a previously delivered notification.
///
/// Authorization (alert + sound) is requested lazily on first use. If the
/// framework cannot be resolved at runtime (older macOS releases that predate
/// UserNotifications, or unbundled apps where the framework refuses to load),
/// the caller surfaces an <see cref="UnsupportedServiceException"/>.
///
/// NOTE: Action-button activation delivering
/// <see cref="PlatformEvent.NotificationActivated"/> is best-effort. Wiring a
/// UNUserNotificationCenterDelegate from a non-bundled process is unreliable, so
/// it is left as a TODO below; body/action clicks are not currently surfaced.
/// </summary>
[SupportedOSPlatform("macos")]
internal sealed class MacNotifications
{
    // UNAuthorizationOptions: badge(1) | sound(2) | alert(4).
    private const nuint UNAuthorizationOptionAlertSound = 2 | 4;

    private readonly Dictionary<uint, string> _identifiers = new();
    private uint _nextId = 1;
    private bool _authorizationRequested;

    // Must stay alive for the process lifetime; the block references it.
    private static AuthHandler? s_authHandler;
    private static IntPtr s_authBlock;

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void AuthHandler(IntPtr block, byte granted, IntPtr error);

    private static IntPtr CenterClass()
    {
        // The framework auto-loads with AppKit on supported systems, but force a
        // load so the class lookup succeeds even when only Foundation is mapped.
        try { NativeLibrary.Load("/System/Library/Frameworks/UserNotifications.framework/UserNotifications"); }
        catch { /* best-effort; class lookup below reports the real failure */ }
        return ObjC.GetClass("UNUserNotificationCenter");
    }

    private static IntPtr CurrentCenter()
    {
        var cls = CenterClass();
        if (cls == IntPtr.Zero)
            throw new UnsupportedServiceException(
                "Native notifications require the UserNotifications framework (UNUserNotificationCenter), " +
                "which is unavailable on this macOS version.");
        return ObjC.MsgSend(cls, ObjC.Sel("currentNotificationCenter"));
    }

    private void EnsureAuthorization(IntPtr center)
    {
        if (_authorizationRequested) return;
        _authorizationRequested = true;

        if (s_authBlock == IntPtr.Zero)
        {
            s_authHandler = static (_, _, _) => { /* result ignored; delivery is best-effort */ };
            s_authBlock = ObjC.CreateGlobalBlock(s_authHandler);
        }

        ObjC.MsgSend_BlockArgs(
            center,
            ObjC.Sel("requestAuthorizationWithOptions:completionHandler:"),
            UNAuthorizationOptionAlertSound,
            s_authBlock);
    }

    public uint Show(NotificationOptions options)
    {
        var center = CurrentCenter();
        if (center == IntPtr.Zero)
            throw new UnsupportedServiceException("UNUserNotificationCenter currentNotificationCenter returned nil.");

        EnsureAuthorization(center);

        var contentClass = ObjC.GetClass("UNMutableNotificationContent");
        if (contentClass == IntPtr.Zero)
            throw new UnsupportedServiceException("UNMutableNotificationContent is unavailable on this macOS version.");

        var content = ObjC.MsgSend(ObjC.MsgSend(contentClass, ObjC.Sel("alloc")), ObjC.Sel("init"));
        ObjC.MsgSend(content, ObjC.Sel("setTitle:"), ObjC.NSString(options.Title ?? string.Empty));
        if (!string.IsNullOrEmpty(options.Body))
            ObjC.MsgSend(content, ObjC.Sel("setBody:"), ObjC.NSString(options.Body));

        if (!options.Silent)
        {
            var soundClass = ObjC.GetClass("UNNotificationSound");
            if (soundClass != IntPtr.Zero)
            {
                var sound = ObjC.MsgSend(soundClass, ObjC.Sel("defaultSound"));
                if (sound != IntPtr.Zero)
                    ObjC.MsgSend(content, ObjC.Sel("setSound:"), sound);
            }
        }
        // Silent: leave sound nil (the default after init) for no audible alert.

        // TODO: register UNNotificationCategory + UNNotificationAction for
        // options.Actions and a UNUserNotificationCenterDelegate to surface
        // PlatformEvent.NotificationActivated. Delegate callbacks are unreliable
        // for non-bundled processes, so this is deferred.

        var id = _nextId++;
        var identifier = string.IsNullOrEmpty(options.Tag)
            ? $"zero-native-{id}"
            : options.Tag;
        _identifiers[id] = identifier;

        var requestClass = ObjC.GetClass("UNNotificationRequest");
        var request = ObjC.MsgSend(
            requestClass,
            ObjC.Sel("requestWithIdentifier:content:trigger:"),
            ObjC.NSString(identifier),
            content,
            IntPtr.Zero /* immediate delivery */);

        ObjC.MsgSend(center, ObjC.Sel("addNotificationRequest:withCompletionHandler:"), request, IntPtr.Zero);
        return id;
    }

    public void Close(uint notificationId)
    {
        if (!_identifiers.TryGetValue(notificationId, out var identifier)) return;
        var center = CurrentCenter();
        if (center == IntPtr.Zero) return;

        var mutArrClass = ObjC.GetClass("NSMutableArray");
        var arr = ObjC.MsgSend(ObjC.MsgSend(mutArrClass, ObjC.Sel("alloc")), ObjC.Sel("init"));
        ObjC.MsgSend(arr, ObjC.Sel("addObject:"), ObjC.NSString(identifier));

        ObjC.MsgSend(center, ObjC.Sel("removeDeliveredNotificationsWithIdentifiers:"), arr);
        ObjC.MsgSend(center, ObjC.Sel("removePendingNotificationRequestsWithIdentifiers:"), arr);
        _identifiers.Remove(notificationId);
    }
}
