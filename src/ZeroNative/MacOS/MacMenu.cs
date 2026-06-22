using System.Runtime.Versioning;
using ZeroNative.Platform;

namespace ZeroNative.MacOS;

/// <summary>
/// Builds AppKit <c>NSMenu</c>/<c>NSMenuItem</c> trees from a
/// <see cref="MenuTemplate"/> for both the application menu bar and pop-up
/// context menus.
///
/// Standard <see cref="MenuItemTemplate.Role"/> values map to first-responder
/// selectors (e.g. <c>copy</c> -> <c>copy:</c>). Custom items are wired to a
/// runtime-generated NSObject subclass whose <c>invoke:</c> selector forwards
/// the click back to the supplied callback (the same pattern as
/// <see cref="MacTray"/>), which posts a <see cref="PlatformEvent.MenuAction"/>.
/// </summary>
[SupportedOSPlatform("macos")]
internal sealed class MacMenu
{
    private const string TargetClassName = "ZeroNativeMenuTarget";

    private static IntPtr s_targetClass;
    private static InvokeMethod? s_invokeImpl;
    private static readonly Dictionary<IntPtr, MacMenu> s_activeTargets = new();

    private readonly Action<string> _onAction;

    // The target instance is created lazily and kept alive for the menu's lifetime.
    private IntPtr _target;
    // Maps NSMenuItem -> command id for the most recently built tree(s).
    private readonly Dictionary<IntPtr, string> _itemCommands = new();

    private delegate void InvokeMethod(IntPtr self, IntPtr sel, IntPtr sender);

    public MacMenu(Action<string> onAction)
    {
        _onAction = onAction;
        EnsureTargetClass();
        _target = NewTarget();
    }

    /// <summary>
    /// Builds an application menu bar. macOS expects the first submenu to be the
    /// app menu (titled with the app name). If the supplied template does not
    /// begin with a submenu we synthesize a minimal app submenu so the menu bar
    /// renders correctly.
    /// </summary>
    public IntPtr BuildMainMenu(MenuTemplate menu, string appName)
    {
        _itemCommands.Clear();
        var menuClass = ObjC.GetClass("NSMenu");
        var root = ObjC.MsgSend(ObjC.MsgSend(menuClass, ObjC.Sel("alloc")), ObjC.Sel("init"));

        var items = menu.Items;
        var index = 0;

        // Ensure the leading app menu exists. If the first item is already a
        // submenu we treat it as the app menu and let it carry through.
        if (items.Count == 0 || items[0].Type != MenuItemType.Submenu)
        {
            AppendSubmenu(root, BuildAppSubmenu(appName), appName);
        }

        for (; index < items.Count; index++)
        {
            var item = items[index];
            if (!item.Visible) continue;
            if (item.Type == MenuItemType.Submenu)
            {
                var sub = BuildMenu(item.Submenu);
                AppendSubmenu(root, sub, string.IsNullOrEmpty(item.Label) ? appName : item.Label);
            }
            else
            {
                // Top-level non-submenu items are unusual in a menu bar; wrap them
                // so they still appear under a generic submenu.
                var wrapperClass = ObjC.GetClass("NSMenu");
                var wrapper = ObjC.MsgSend(ObjC.MsgSend(wrapperClass, ObjC.Sel("alloc")), ObjC.Sel("init"));
                AppendItem(wrapper, item);
                AppendSubmenu(root, wrapper, item.Label);
            }
        }

        return root;
    }

    /// <summary>Builds an NSMenu from a flat/nested list of item templates.</summary>
    public IntPtr BuildMenu(IReadOnlyList<MenuItemTemplate> items)
    {
        var menuClass = ObjC.GetClass("NSMenu");
        var menu = ObjC.MsgSend(ObjC.MsgSend(menuClass, ObjC.Sel("alloc")), ObjC.Sel("init"));
        // NSMenu autoenables items by default; turn it off so our Enabled flag wins.
        ObjC.MsgSend(menu, ObjC.Sel("setAutoenablesItems:"), IntPtr.Zero);
        foreach (var item in items)
        {
            if (!item.Visible) continue;
            AppendItem(menu, item);
        }
        return menu;
    }

    /// <summary>Builds a context menu and resets the item-&gt;command map first.</summary>
    public IntPtr BuildContextMenu(MenuTemplate menu)
    {
        _itemCommands.Clear();
        return BuildMenu(menu.Items);
    }

    private void AppendSubmenu(IntPtr parentMenu, IntPtr submenu, string title)
    {
        var menuItemClass = ObjC.GetClass("NSMenuItem");
        var alloc = ObjC.MsgSend(menuItemClass, ObjC.Sel("alloc"));
        var holder = ObjC.MsgSend(
            alloc,
            ObjC.Sel("initWithTitle:action:keyEquivalent:"),
            ObjC.NSString(title ?? string.Empty),
            IntPtr.Zero,
            ObjC.NSString(string.Empty));
        ObjC.MsgSend(submenu, ObjC.Sel("setTitle:"), ObjC.NSString(title ?? string.Empty));
        ObjC.MsgSend(holder, ObjC.Sel("setSubmenu:"), submenu);
        ObjC.MsgSend(parentMenu, ObjC.Sel("addItem:"), holder);
    }

    private IntPtr BuildAppSubmenu(string appName)
    {
        var menuClass = ObjC.GetClass("NSMenu");
        var menu = ObjC.MsgSend(ObjC.MsgSend(menuClass, ObjC.Sel("alloc")), ObjC.Sel("init"));
        var menuItemClass = ObjC.GetClass("NSMenuItem");

        var quitAlloc = ObjC.MsgSend(menuItemClass, ObjC.Sel("alloc"));
        var quit = ObjC.MsgSend(
            quitAlloc,
            ObjC.Sel("initWithTitle:action:keyEquivalent:"),
            ObjC.NSString($"Quit {appName}"),
            ObjC.Sel("terminate:"),
            ObjC.NSString("q"));
        ObjC.MsgSend(quit, ObjC.Sel("setKeyEquivalentModifierMask:"), (IntPtr)AppKit.NSEventModifierFlagCommand);
        ObjC.MsgSend(menu, ObjC.Sel("addItem:"), quit);
        return menu;
    }

    private void AppendItem(IntPtr menu, MenuItemTemplate item)
    {
        var menuItemClass = ObjC.GetClass("NSMenuItem");

        if (item.Type == MenuItemType.Separator)
        {
            var sep = ObjC.MsgSend(menuItemClass, ObjC.Sel("separatorItem"));
            ObjC.MsgSend(menu, ObjC.Sel("addItem:"), sep);
            return;
        }

        if (item.Type == MenuItemType.Submenu)
        {
            var sub = BuildMenu(item.Submenu);
            AppendSubmenu(menu, sub, item.Label);
            return;
        }

        var (keyEquiv, modMask) = ParseAccelerator(item.Accelerator);
        var roleSel = RoleSelector(item.Role);

        var alloc = ObjC.MsgSend(menuItemClass, ObjC.Sel("alloc"));
        var menuItem = ObjC.MsgSend(
            alloc,
            ObjC.Sel("initWithTitle:action:keyEquivalent:"),
            ObjC.NSString(item.Label ?? string.Empty),
            roleSel != IntPtr.Zero ? roleSel : ObjC.Sel("invoke:"),
            ObjC.NSString(keyEquiv));

        if (modMask != 0)
            ObjC.MsgSend(menuItem, ObjC.Sel("setKeyEquivalentModifierMask:"), (IntPtr)modMask);

        // Role items target the first responder (target stays nil); custom items
        // route to our generated target instance.
        if (roleSel == IntPtr.Zero && _target != IntPtr.Zero)
        {
            ObjC.MsgSend(menuItem, ObjC.Sel("setTarget:"), _target);
            _itemCommands[menuItem] = item.Id;
        }

        if (!item.Enabled)
            ObjC.MsgSend(menuItem, ObjC.Sel("setEnabled:"), IntPtr.Zero);

        if ((item.Type == MenuItemType.Checkbox || item.Type == MenuItemType.Radio) && item.Checked)
        {
            // NSControlStateValueOn = 1.
            ObjC.MsgSend(menuItem, ObjC.Sel("setState:"), (IntPtr)1);
        }

        ObjC.MsgSend(menu, ObjC.Sel("addItem:"), menuItem);
    }

    /// <summary>Maps a standard role string to a first-responder selector, or zero.</summary>
    private static IntPtr RoleSelector(string role)
    {
        if (string.IsNullOrEmpty(role)) return IntPtr.Zero;
        return role switch
        {
            "quit" => ObjC.Sel("terminate:"),
            "copy" => ObjC.Sel("copy:"),
            "paste" => ObjC.Sel("paste:"),
            "cut" => ObjC.Sel("cut:"),
            "undo" => ObjC.Sel("undo:"),
            "redo" => ObjC.Sel("redo:"),
            "selectAll" or "selectall" => ObjC.Sel("selectAll:"),
            "minimize" => ObjC.Sel("performMiniaturize:"),
            "close" => ObjC.Sel("performClose:"),
            _ => IntPtr.Zero,
        };
    }

    /// <summary>
    /// Translates an accelerator string such as <c>"CmdOrCtrl+S"</c> or
    /// <c>"Shift+Alt+F"</c> into an NSMenuItem key-equivalent string plus a
    /// modifier-flag mask. Returns an empty key when the accelerator can't be
    /// parsed.
    /// </summary>
    internal static (string KeyEquivalent, nuint ModifierMask) ParseAccelerator(string? accelerator)
    {
        if (string.IsNullOrWhiteSpace(accelerator)) return (string.Empty, 0);

        nuint mask = 0;
        string key = string.Empty;
        var parts = accelerator.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        foreach (var raw in parts)
        {
            var token = raw.ToLowerInvariant();
            switch (token)
            {
                case "cmdorctrl":
                case "commandorcontrol":
                case "cmd":
                case "command":
                case "super":
                case "meta":
                    mask |= AppKit.NSEventModifierFlagCommand;
                    break;
                case "ctrl":
                case "control":
                    mask |= AppKit.NSEventModifierFlagControl;
                    break;
                case "alt":
                case "option":
                case "opt":
                    mask |= AppKit.NSEventModifierFlagOption;
                    break;
                case "shift":
                    mask |= AppKit.NSEventModifierFlagShift;
                    break;
                default:
                    key = MapKeyToken(raw);
                    break;
            }
        }
        return (key, mask);
    }

    private static string MapKeyToken(string token)
    {
        // Named keys -> their key-equivalent character. Single characters pass
        // through lower-cased (Shift in the mask handles the upper-case form).
        switch (token.ToLowerInvariant())
        {
            case "enter":
            case "return":
                return "\r";
            case "tab":
                return "\t";
            case "space":
                return " ";
            case "backspace":
                return "\b";
            case "delete":
            case "del":
                return "";
            case "escape":
            case "esc":
                return "";
            case "plus":
                return "+";
            default:
                return token.Length == 1 ? token.ToLowerInvariant() : token;
        }
    }

    private IntPtr NewTarget()
    {
        if (s_targetClass == IntPtr.Zero) return IntPtr.Zero;
        var alloc = ObjC.MsgSend(s_targetClass, ObjC.Sel("alloc"));
        var target = ObjC.MsgSend(alloc, ObjC.Sel("init"));
        if (target != IntPtr.Zero) s_activeTargets[target] = this;
        return target;
    }

    private void OnInvoke(IntPtr sender)
    {
        if (!_itemCommands.TryGetValue(sender, out var commandId)) return;
        try { _onAction(commandId); }
        catch { /* never let an exception escape into the AppKit run loop */ }
    }

    private static void EnsureTargetClass()
    {
        if (s_targetClass != IntPtr.Zero) return;

        var existing = ObjC.GetClass(TargetClassName);
        if (existing != IntPtr.Zero) { s_targetClass = existing; return; }

        s_invokeImpl = TargetInvoke;
        var builder = new ObjcClassBuilder(TargetClassName, "NSObject");
        builder.AddMethod("invoke:", s_invokeImpl, "v@:@");
        s_targetClass = builder.Register();
    }

    private static void TargetInvoke(IntPtr self, IntPtr sel, IntPtr sender)
    {
        if (s_activeTargets.TryGetValue(self, out var menu))
            menu.OnInvoke(sender);
    }
}
