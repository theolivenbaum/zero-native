using System.Text.Json;

namespace ZeroNative.Platform;

/// <summary>
/// Parses a JSON menu template authored from the WebView into a
/// <see cref="MenuTemplate"/>. The payload shape mirrors the Electron/Deno
/// menu template:
/// <code>
/// { "items": [ { "id": "save", "label": "Save", "accelerator": "CmdOrCtrl+S",
///                "type": "normal", "role": "", "enabled": true, "checked": false,
///                "submenu": [ ... ] } ] }
/// </code>
/// Uses <see cref="JsonDocument"/> (reflection-free, AOT-safe).
/// </summary>
public static class MenuTemplateJson
{
    public static MenuTemplate Parse(string payload)
    {
        if (string.IsNullOrWhiteSpace(payload)) return new MenuTemplate();
        try
        {
            using var doc = JsonDocument.Parse(payload);
            var root = doc.RootElement;
            JsonElement itemsElement;
            if (root.ValueKind == JsonValueKind.Array)
                itemsElement = root;
            else if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("items", out var items))
                itemsElement = items;
            else
                return new MenuTemplate();

            return new MenuTemplate(ParseItems(itemsElement));
        }
        catch (JsonException)
        {
            return new MenuTemplate();
        }
    }

    private static IReadOnlyList<MenuItemTemplate> ParseItems(JsonElement array)
    {
        if (array.ValueKind != JsonValueKind.Array) return Array.Empty<MenuItemTemplate>();
        var list = new List<MenuItemTemplate>(array.GetArrayLength());
        foreach (var element in array.EnumerateArray())
        {
            if (element.ValueKind == JsonValueKind.Object)
                list.Add(ParseItem(element));
        }
        return list;
    }

    private static MenuItemTemplate ParseItem(JsonElement element)
    {
        var submenu = element.TryGetProperty("submenu", out var sub)
            ? ParseItems(sub)
            : Array.Empty<MenuItemTemplate>();

        return new MenuItemTemplate
        {
            Id = Str(element, "id"),
            Label = Str(element, "label"),
            Type = ParseType(Str(element, "type"), submenu.Count > 0),
            Role = Str(element, "role"),
            Accelerator = Str(element, "accelerator"),
            Enabled = Bool(element, "enabled", true),
            Visible = Bool(element, "visible", true),
            Checked = Bool(element, "checked", false),
            Submenu = submenu,
        };
    }

    private static MenuItemType ParseType(string type, bool hasSubmenu) => type.ToLowerInvariant() switch
    {
        "separator" => MenuItemType.Separator,
        "checkbox" => MenuItemType.Checkbox,
        "radio" => MenuItemType.Radio,
        "submenu" => MenuItemType.Submenu,
        "normal" => MenuItemType.Normal,
        _ => hasSubmenu ? MenuItemType.Submenu : MenuItemType.Normal,
    };

    private static string Str(JsonElement element, string name)
        => element.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String
            ? v.GetString() ?? ""
            : "";

    private static bool Bool(JsonElement element, string name, bool fallback)
    {
        if (!element.TryGetProperty(name, out var v)) return fallback;
        return v.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            _ => fallback,
        };
    }
}
