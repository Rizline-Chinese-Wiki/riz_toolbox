using System.Text;

namespace RizToolbox.Adapter.AudioContent;

// The installer and the adapter share this opt-in format. It has no executable
// fields and cannot nominate a package, method, path or game profile.
internal static class LocalPlayerOptIn
{
    internal const string PathInPlayer = "BepInEx/RizToolbox/local-play.json";
    internal const string Stamp = "{\"schemaVersion\":1,\"targetSteamBuildId\":27110683,\"localPlay\":true}";

    internal static bool FromPlayer(string? root, bool nativeProfileAdmitted)
    {
        if (!nativeProfileAdmitted || string.IsNullOrWhiteSpace(root) || !Path.IsPathFullyQualified(root))
            return false;
        try
        {
            var path = root;
            foreach (var part in PathInPlayer.Split('/'))
            {
                path = Path.Combine(path, part);
                if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0) return false;
            }
            using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            return Matches(input);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException
            or NotSupportedException or System.Security.SecurityException)
        {
            return false;
        }
    }

    internal static bool Matches(Stream input)
    {
        foreach (var expected in Encoding.ASCII.GetBytes(Stamp))
            if (input.ReadByte() != expected) return false;
        return input.ReadByte() == -1;
    }
}
