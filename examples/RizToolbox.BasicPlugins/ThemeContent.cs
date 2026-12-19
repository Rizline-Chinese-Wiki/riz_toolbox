using System.Text.Json;
using System.Text.RegularExpressions;

namespace RizToolbox.BasicPlugins;

// This reader is compiled into the Creator checker, Player importer and theme
// mod. It only describes data. No file names or paths are taken from a plugin.
internal sealed record ThemeImage(string Scene, string Name, string Png);
internal sealed record ThemeFont(string Scene, string Name, string Builtin);

internal sealed record ThemeContent(string Id, string Name, string? Color, bool MenuButtons,
    string[] Targets, int Priority, ThemeImage[] Images, ThemeFont[] Fonts, JsonElement Source)
{
    internal const int Build = 27110683;
    internal const int MaximumBytes = 32 * 1024;
    internal const string IndexFile = "Themes/index.json";
    internal string ImagePath(string png) => $"Themes/{Id}/{png}";

    internal static ThemeContent Parse(byte[] bytes)
    {
        Require(bytes.Length <= MaximumBytes, "theme.json exceeds 32 KiB.");
        using var document = JsonDocument.Parse(TrimBom(bytes), new JsonDocumentOptions { MaxDepth = 8 });
        return Parse(document.RootElement);
    }

    internal static ReadOnlyMemory<byte> TrimBom(byte[] data) =>
        data.Length >= 3 && data[0] == 0xef && data[1] == 0xbb && data[2] == 0xbf ? data.AsMemory(3) : data;

    internal static ThemeContent Parse(JsonElement item)
    {
        Fields(item, "schemaVersion","targetSteamBuildId","id","name","color","menuButtons","targets",
            "priority","background","sprites","fonts");
        Require(item.GetProperty("schemaVersion").GetInt32() == 1 &&
            item.GetProperty("targetSteamBuildId").GetInt32() == Build, "Theme requires schema 1 and Steam 27110683.");
        var id = Text(item, "id", 48);
        Require(ValidName(id), "Invalid theme ID. Use 1 to 48 lowercase letters, digits or hyphens.");
        var name = Text(item, "name", 40);
        int priority = item.TryGetProperty("priority",out var layer) ? layer.GetInt32() : 10;
        Require(priority is >= -1000 and <= 1000, "Theme priority must be -1000..1000.");
        string? color = null;
        if (item.TryGetProperty("color",out _))
        {
            color = Text(item,"color",9);
            Require(Regex.IsMatch(color, @"^#[0-9a-fA-F]{6}([0-9a-fA-F]{2})?\z"), "Expected #RRGGBB or #RRGGBBAA.");
        }
        bool menu = item.TryGetProperty("menuButtons", out var buttons) && buttons.GetBoolean();
        var targets = Items(item,"targets",16).Select(key =>
        {
            var k = key.GetString();
            Require(!string.IsNullOrWhiteSpace(k) && k.Length <= 512 && !k.Any(char.IsControl) &&
                (k.StartsWith("game.ui/",StringComparison.Ordinal) || k.StartsWith("game.menu/",StringComparison.Ordinal)),
                "Expected an exact game.ui/ or game.menu/ color key.");
            return k!;
        }).ToArray();
        Require(targets.Distinct(StringComparer.Ordinal).Count() == targets.Length, "Duplicate color target.");
        Require((color is not null) == (menu || targets.Length != 0), "Specify both a color and its targets.");

        ThemeImage Image(JsonElement row)
        {
            Fields(row,"scene","name","png");
            var png = Text(row,"png",52);
            Require(png.EndsWith(".png", StringComparison.Ordinal) && ValidName(png[..^4]), "Use a flat image name such as sky.png.");
            return new(Text(row,"scene",80), Text(row,"name",128), png);
        }
        var images = Items(item,"sprites",8).Select(Image).ToList();
        if (item.TryGetProperty("background", out var background)) images.Insert(0,Image(background));
        var fonts = Items(item,"fonts",8).Select(row =>
        {
            Fields(row,"scene","name","builtin");
            var builtin = Text(row,"builtin",32);
            Require(builtin is "Arial.ttf" or "LegacyRuntime.ttf","Unsupported built-in font.");
            return new ThemeFont(Text(row,"scene",80),Text(row,"name",128),builtin);
        }).ToArray();
        Require(images.Count <= 8 && images.Select(x => (x.Scene,x.Name)).Distinct().Count() == images.Count &&
            fonts.Select(x => (x.Scene,x.Name)).Distinct().Count() == fonts.Length,
            "Duplicate image or font destination, or more than eight images.");
        Require(color is not null || images.Count > 0 || fonts.Length > 0, "Empty theme.");
        return new(id,name,color,menu,targets,priority,images.ToArray(),fonts,item.Clone());
    }

    private static bool ValidName(string value) =>
        Regex.IsMatch(value, @"^[a-z0-9][a-z0-9-]{0,47}\z") &&
        !Regex.IsMatch(value, @"^(con|aux|prn|nul|com[0-9]|lpt[0-9])\z");

    internal static void Fields(JsonElement item, params string[] allowed)
    {
        Require(item.ValueKind == JsonValueKind.Object, "Expected an object.");
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var property in item.EnumerateObject())
            Require(allowed.Contains(property.Name,StringComparer.Ordinal) && names.Add(property.Name),
                "Unknown or duplicate theme property: " + property.Name);
    }

    private static string Text(JsonElement item,string key,int limit)
    {
        var value = item.GetProperty(key).GetString();
        Require(!string.IsNullOrWhiteSpace(value) && value.Length <= limit && value == value.Trim() &&
            !value.Any(c => char.IsControl(c) || c is '<' or '>'), "Invalid theme " + key + ".");
        return value!;
    }

    private static IEnumerable<JsonElement> Items(JsonElement item,string key,int limit)
    {
        if (!item.TryGetProperty(key,out var rows)) yield break;
        Require(rows.ValueKind == JsonValueKind.Array && rows.GetArrayLength() <= limit, "Invalid " + key + " list.");
        foreach (var row in rows.EnumerateArray()) yield return row;
    }

    internal static void Require(bool check,string message)
    {
        if (!check) throw new InvalidDataException(message);
    }
}

/// <summary>One atomic, bounded index. Only validated manifests and the current choice are stored here.</summary>
internal sealed record ThemeLibrary(string Selected, ThemeContent[] Items)
{
    internal const int MaximumBytes = 256 * 1024;
    internal ThemeContent Current => Items.Single(item => item.Id == Selected);

    internal static ThemeLibrary Read(byte[] bytes)
    {
        ThemeContent.Require(bytes.Length <= MaximumBytes,"Theme index exceeds 256 KiB.");
        using var doc = JsonDocument.Parse(ThemeContent.TrimBom(bytes), new JsonDocumentOptions { MaxDepth=10 });
        var root = doc.RootElement;
        ThemeContent.Fields(root,"schemaVersion","selected","items");
        ThemeContent.Require(root.GetProperty("schemaVersion").GetInt32()==1, "Unsupported theme library.");
        var rows = root.GetProperty("items");
        ThemeContent.Require(rows.GetArrayLength() is >=1 and <=64, "Use 1 to 64 installed themes.");
        var items = rows.EnumerateArray().Select(ThemeContent.Parse).ToArray();
        string? selected = root.GetProperty("selected").GetString();
        ThemeContent.Require(items.Any(x=>x.Id==selected) &&
            items.Select(x=>x.Id).Distinct(StringComparer.Ordinal).Count()==items.Length,"Missing or duplicate theme ID.");
        return new(selected!,items);
    }

    internal byte[] Encode()
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(new { schemaVersion=1, selected=Selected, items=Items.Select(x=>x.Source) });
        _ = Read(bytes);
        return bytes;
    }
}
