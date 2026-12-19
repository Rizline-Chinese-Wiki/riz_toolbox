using Microsoft.Win32;

namespace RizToolbox.Installation;

/// <summary>Steam library discovery is a convenience. Only the game profile can authorize installation.</summary>
public static class SteamLibrary
{
    public static string? FindRizline()
    {
        if (!OperatingSystem.IsWindows()) return null;
        var roots = new List<string>();
        foreach (var key in new[] {
            (@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath"),
            (@"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Valve\Steam", "InstallPath"),
            (@"HKEY_LOCAL_MACHINE\SOFTWARE\Valve\Steam", "InstallPath") })
        {
            try { if (Registry.GetValue(key.Item1, key.Item2, null) is string path) roots.Add(path); }
            catch (Exception error) when (error is UnauthorizedAccessException or IOException or System.Security.SecurityException) { }
        }
        roots.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Steam"));
        return Locate(roots);
    }

    internal static string? Locate(IEnumerable<string> roots)
    {
        var seen = new HashSet<string>(Files.Comparison);
        var game = new List<string>();
        foreach (var steam in roots.Distinct(Files.Comparison))
        {
            Add(steam);
            if (!Local(steam)) continue;
            try
            {
                var vdf = Path.Combine(steam, "steamapps", "libraryfolders.vdf");
                if (!File.Exists(vdf) || new FileInfo(vdf).Length > 2 * 1024 * 1024) continue;
                foreach (var line in File.ReadLines(vdf))
                {
                    var pair = line.Split('"');
                    if (pair.Length >= 5 && (pair[1].Equals("path", StringComparison.OrdinalIgnoreCase) ||
                        int.TryParse(pair[1], out _))) Add(pair[3].Replace(@"\\", @"\"));
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { }
        }
        return game.FirstOrDefault(path => File.Exists(Path.Combine(path, "Rizline.exe")) &&
            File.Exists(Path.Combine(path, "GameAssembly.dll")));

        void Add(string root)
        {
            if (Local(root) && seen.Add(root))
                game.Add(Path.Combine(root, "steamapps", "common", "Rizline"));
        }
        static bool Local(string path) => Path.IsPathFullyQualified(path) && !path.StartsWith(@"\\") &&
            !path.StartsWith("//", StringComparison.Ordinal) && !path.Contains('\0');
    }
}
