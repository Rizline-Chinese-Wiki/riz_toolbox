using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace RizToolbox.Installation;

internal static class Files
{
    internal const string Data = "BepInEx/RizToolbox/";
    internal const string Owner = Data + "installation.json";
    internal const string Activation = Data + "activation.json";
    internal const string WorkRoot = ".riz-toolbox/";
    internal const string DeveloperReceipt = WorkRoot + "developer.json";
    internal const string Backup = WorkRoot + "previous/";
    internal const string Legacy = Backup + "receipt.json";
    internal static readonly StringComparer Comparison = StringComparer.OrdinalIgnoreCase;
    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true, MaxDepth = 16, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    internal static void Require(bool ok, string reason)
    {
        if (!ok) throw new InvalidDataException(reason);
    }

    internal static bool IsHash(string hash) => hash != null && Regex.IsMatch(hash, @"\A[0-9a-f]{64}\z");

    internal static string Name(string path)
    {
        Require(!string.IsNullOrWhiteSpace(path) && path.Length < 768 && !Path.IsPathRooted(path),
            "无效的相对路径 " + path);
        var normalized = path.Replace('\\', '/');
        foreach (string part in normalized.Split('/'))
            Require(part.Length is > 0 and < 256 && !part.EndsWith('.') && !part.EndsWith(' ') &&
                !part.Any(c => char.IsControl(c) || "<>:\"|?*".Contains(c)) &&
                !Regex.IsMatch(part, @"^(con|prn|aux|nul|com[1-9]|lpt[1-9])(\.|$)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant),
                "不安全的文件名 " + path);
        return normalized;
    }

    internal static bool OwnedPath(string path) => path is "winhttp.dll" or "doorstop_config.ini" or ".doorstop_version"
        or "RizToolbox.EngineBootstrap.dll" or "RizToolbox.EngineNodeKernel.dll" or "BepInEx/core/dobby.dll"
        or "BepInEx/RizToolbox/settings.json" or "BepInEx/RizToolbox/runtime.json" or "BepInEx/RizToolbox/local-play.json"
        || path.StartsWith("dotnet/", StringComparison.Ordinal)
        || path.StartsWith("BepInEx/plugins/RizToolbox/", StringComparison.Ordinal)
        || path.StartsWith(Data + "mods/", StringComparison.Ordinal);

    internal static bool IsConfig(string name) => name is "BepInEx/RizToolbox/settings.json" or "BepInEx/RizToolbox/runtime.json";

    internal static string Root(string path)
    {
        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        Require(Directory.Exists(root) && Path.GetDirectoryName(root) != null, "请选择 Rizline 游戏目录。");
        for (var dir = new DirectoryInfo(root); dir != null; dir = dir.Parent)
            Require((dir.Attributes & FileAttributes.ReparsePoint) == 0, "目录含链接 " + dir.FullName);
        return root;
    }

    internal static string Under(string root, string relative)
    {
        var current = root;
        foreach (var part in Name(relative).Split('/'))
        {
            current = Path.Combine(current, part);
            // FileSystemInfo reports -1 for a missing item. Other I/O errors must still surface.
            var attributes = new FileInfo(current).Attributes;
            Require(attributes == (FileAttributes)(-1) || (attributes & FileAttributes.ReparsePoint) == 0,
                "路径含链接 " + relative);
        }
        return current;
    }

    internal static string? Hash(string file)
    {
        if (Directory.Exists(file)) throw new IOException("目标是目录 " + file);
        if (!File.Exists(file)) return null;
        using var stream = File.OpenRead(file);
        return Hash(stream);
    }
    internal static string Hash(Stream stream) => Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();

    internal static T Read<T>(string path)
    {
        using var input = File.OpenRead(path);
        Require(input.Length is > 0 and <= 16 * 1024 * 1024, "清单大小异常 " + path);
        return JsonSerializer.Deserialize<T>(input, Json) ?? throw new InvalidDataException("无效清单 " + path);
    }

    internal static void Save(string path, object document)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var file = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(file, document, Json);
                file.Flush(true);
            }
            File.Move(temp, path, true);
        }
        finally { File.Delete(temp); }
    }

    internal static IEnumerable<string> Walk(string directory)
    {
        foreach (var item in new DirectoryInfo(directory).EnumerateFileSystemInfos())
        {
            Require((item.Attributes & FileAttributes.ReparsePoint) == 0, "拒绝操作链接 " + item.FullName);
            if (item is DirectoryInfo dir)
            {
                foreach (var child in Walk(dir.FullName)) yield return child;
            }
            else yield return item.FullName;
        }
    }

    internal static void ClearWork(string root, string id)
    {
        Require(Guid.TryParseExact(id, "N", out _), "无效的事务编号。");
        var folder = Under(root, WorkRoot + "work/" + id);
        if (!Directory.Exists(folder)) return;
        _ = Walk(folder).Count();
        Directory.Delete(folder, true);
    }
}
