using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using ZeroNative.Platform;

namespace ZeroNative.Linux;

/// <summary>
/// Builds native GTK3 menus (application menu bar and context menus) from a
/// <see cref="MenuTemplate"/>. Each leaf item's <c>activate</c> signal is wired
/// to post a <see cref="PlatformEvent.MenuAction"/> through the supplied callback.
///
/// <para>
/// GTK4 is intentionally unsupported here: it dropped the widget-based menu API
/// (GtkMenuBar / GtkMenuItem) in favour of GMenu models bound to GtkPopoverMenu,
/// which is a substantially different shape. The host builds against GTK3 by
/// default (probe order 4.1 → 4.0 → 6.0, see CLAUDE.md/TODO.md), so we fully
/// implement GTK3 and throw a clear UnsupportedServiceException on GTK4.
/// </para>
/// </summary>
[SupportedOSPlatform("linux")]
internal sealed class LinuxMenus
{
    private delegate void ActivateCallback(IntPtr menuItem, IntPtr userData);

    private readonly Action<string> _onAction;

    // The signal callbacks must outlive the GTK menu widgets that reference their
    // function pointers, so we pin them in a list for the lifetime of the menu.
    // Application-menu callbacks live for the process; context-menu callbacks are
    // kept alive until the menu is dismissed (held by the popup helper).
    private readonly List<ActivateCallback> _appMenuCallbacks = new();

    public LinuxMenus(Action<string> onAction) => _onAction = onAction;

    /// <summary>
    /// Builds a <c>GtkMenuBar</c> from the template. The returned widget is shown
    /// (gtk_widget_show_all) and ready to pack at the top of a window. The
    /// activate callbacks are retained by this instance.
    /// </summary>
    public IntPtr BuildMenuBar(MenuTemplate menu)
    {
        EnsureGtk3("Application menu");
        _appMenuCallbacks.Clear();
        var bar = Gtk.Gtk3MenuBarNew();
        foreach (var item in menu.Items)
        {
            if (!item.Visible) continue;
            var widget = BuildItem(item, _appMenuCallbacks);
            Gtk.Gtk3MenuShellAppend(bar, widget);
        }
        Gtk.Gtk3WidgetShowAllPublic(bar);
        return bar;
    }

    /// <summary>
    /// Builds a standalone <c>GtkMenu</c> and pops it up at the pointer. The
    /// activate callbacks are returned so the caller can keep them alive until
    /// the menu is dismissed.
    /// </summary>
    public IntPtr BuildPopupMenu(MenuTemplate menu, out List<object> keepAlive)
    {
        EnsureGtk3("Context menu");
        var callbacks = new List<ActivateCallback>();
        var gmenu = Gtk.Gtk3MenuNew();
        foreach (var item in menu.Items)
        {
            if (!item.Visible) continue;
            var widget = BuildItem(item, callbacks);
            Gtk.Gtk3MenuShellAppend(gmenu, widget);
        }
        Gtk.Gtk3WidgetShowAllPublic(gmenu);
        keepAlive = new List<object>(callbacks.Count);
        foreach (var cb in callbacks) keepAlive.Add(cb);
        return gmenu;
    }

    private IntPtr BuildItem(MenuItemTemplate item, List<ActivateCallback> callbackSink)
    {
        if (item.Type == MenuItemType.Separator)
            return Gtk.Gtk3SeparatorMenuItemNew();

        IntPtr widget;
        switch (item.Type)
        {
            case MenuItemType.Checkbox:
                widget = Gtk.Gtk3CheckMenuItemNewWithLabel(item.Label);
                Gtk.Gtk3CheckMenuItemSetActive(widget, item.Checked);
                break;
            case MenuItemType.Radio:
                widget = Gtk.Gtk3CheckMenuItemNewWithLabel(item.Label);
                Gtk.Gtk3CheckMenuItemSetDrawAsRadio(widget, true);
                Gtk.Gtk3CheckMenuItemSetActive(widget, item.Checked);
                break;
            default:
                widget = Gtk.Gtk3MenuItemNewWithLabel(item.Label);
                break;
        }

        if (!item.Enabled) Gtk.Gtk3WidgetSetSensitive(widget, false);

        // Submenu items get a child GtkMenu; their own activate is not wired
        // (the leaves inside fire instead). Both an explicit Submenu type and a
        // non-empty Submenu list are honoured.
        if (item.Type == MenuItemType.Submenu || item.Submenu.Count > 0)
        {
            var sub = Gtk.Gtk3MenuNew();
            foreach (var child in item.Submenu)
            {
                if (!child.Visible) continue;
                Gtk.Gtk3MenuShellAppend(sub, BuildItem(child, callbackSink));
            }
            Gtk.Gtk3MenuItemSetSubmenu(widget, sub);
        }
        else if (!string.IsNullOrEmpty(item.Id))
        {
            var id = item.Id;
            ActivateCallback cb = (_, _) => _onAction(id);
            callbackSink.Add(cb);
            var fp = Marshal.GetFunctionPointerForDelegate(cb);
            Gtk.SignalConnectData(widget, "activate", fp, IntPtr.Zero, IntPtr.Zero, 0);
        }

        return widget;
    }

    private static void EnsureGtk3(string feature)
    {
        if (Gtk.IsGtk4)
            throw new UnsupportedServiceException(
                $"{feature} is only implemented for the GTK3 backend. GTK4 replaced the " +
                "widget-based menu API (GtkMenuBar/GtkMenuItem) with GMenu models + " +
                "GtkPopoverMenu, which is not yet ported.");
    }
}
