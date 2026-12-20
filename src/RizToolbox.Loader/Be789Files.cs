namespace RizToolbox.Loader;

// The offline catalog, installer and optional observer host use the same vendor pins.
internal static class Be789Files
{
    internal const string DirectoryName = "BepInEx/RizToolbox/observers-be789/";
    internal const string Receipt = ".riz-toolbox/observers-be789.json";
    internal const string Bridge = "RizToolbox.Compatibility.BepInEx.dll";
    internal const string Resource = "Observers.";
    internal const string Plugins = "plugins/Community/";
    internal static readonly string[] Samples = { "RizToolbox.Be789.Settings.dll", "RizToolbox.Be789.Sessions.dll", "RizToolbox.Be789.Summary.dll" };

    internal static readonly IReadOnlyDictionary<string,string> ReaderFiles = new Dictionary<string,string>(StringComparer.Ordinal)
    {
        ["BepInEx.Core"]="26D79570FC2A491ED18F9D4557AE6CAA34882591219D55E3D236A5F04E7107F2",
        ["BepInEx.Unity.IL2CPP"]="82B34446C073B50F0C7AE9A3007FE61DAF1114C12DAA94084764A4B10EE16AE7",
        ["Il2CppInterop.Runtime"]="65AB051A681C2C1E52DF7596FF738BE401AAE72CFF882FF18241CF54A3EA38A4",
        ["Il2CppInterop.Common"]="070E04F2276A8963A6D2A7EB52D43B644F3AE9AA3816C34541124D3862F1B37F",
        ["Mono.Cecil"]="769A59793D4B8885BBBFBC5AEE8F57A0D4E34D275C56C60C03994309B87F67E9",
        ["SemanticVersioning"]="A5B57607225A0EBDE049E93469F49E5B2D07A7D602A03864CE3A72CCF57103A2",
    };

    // BepInEx.Paths uses MonoMod.Utils on startup. Metadata-only inspection does not.
    internal static readonly IReadOnlyDictionary<string,string> RuntimeFiles = new Dictionary<string,string>(ReaderFiles, StringComparer.Ordinal)
    {
        ["MonoMod.Utils"]="72A5B4249985873D7ECB160CBBED7A1E6540A38EE7618C72C64B9CB068C1438A"
    };

    internal static IEnumerable<string> Paths =>
        RuntimeFiles.Keys.Select(name => DirectoryName + "core/" + name + ".dll")
            .Concat(Samples.Select(name => DirectoryName + Plugins + name));

    internal sealed record Marker(int Schema, Guid Runtime, Dictionary<string,string> Files);

    internal static bool Known(string path) => path == Receipt || Paths.Contains(path, StringComparer.Ordinal);

    // Only private config and the vendor cache can persist across observer sessions.
    // A plugin discovery directory must not gain subdirectories or extra assemblies.
    internal static void CheckLayout(string game)
    {
        var root = Path.Combine(game, DirectoryName);
        for (var item = new DirectoryInfo(root); item != null; item = item.Parent)
            if (item.Exists || item.LinkTarget != null) Ordinary(item);
        if (!Directory.Exists(root)) return;
        int count = 0;
        var dirs = new Stack<DirectoryInfo>();
        dirs.Push(new DirectoryInfo(root));
        while (dirs.TryPop(out var dir))
        foreach (var item in dir.EnumerateFileSystemInfos())
        {
            if (++count > 64) throw new InvalidDataException("Too many files in the be.789 observer directory.");
            Ordinary(item);
            var name = Path.GetRelativePath(root, item.FullName).Replace('\\', '/');
            if (item is DirectoryInfo child && name is "plugins" or "plugins/Community" or "core" or "config" or "cache" or "interop")
            {
                dirs.Push(child);
                continue;
            }
            if (item is FileInfo file && (Known(DirectoryName + name) ||
                (name.StartsWith("config/", StringComparison.Ordinal) && name.EndsWith(".cfg", StringComparison.Ordinal) ||
                 name.StartsWith("cache/", StringComparison.Ordinal) && name.EndsWith(".dat", StringComparison.Ordinal)) &&
                file.Length <= 1024 * 1024)) continue;
            throw new InvalidDataException("Unexpected file in the be.789 observer directory " + name);
        }
    }

    internal static void Ordinary(FileSystemInfo item)
    {
        if (!item.Exists || item.LinkTarget != null || (item.Attributes & FileAttributes.ReparsePoint) != 0)
            throw new InvalidDataException("Missing or linked be.789 path " + item.Name);
    }
}
