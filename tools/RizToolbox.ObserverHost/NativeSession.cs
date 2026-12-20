using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using RizToolbox.Loader;

namespace RizToolbox.Creator.ObserverHost;

internal static class NativeSession
{
    internal const string ResolverKey = "RizToolbox.Creator.NativeResolver";

    // One trusted author, one fresh offline process. No process-wide DLL search
    // directory, no resolver attached to the SDK mod or to the vendor plugins.
    internal static void Register(string root, string author, string assemblyFile, string pluginHash,
        string manifestHash, List<FileStream> leases)
    {
        if (!OperatingSystem.IsWindows() || RuntimeInformation.ProcessArchitecture != Architecture.X64 ||
            !Regex.IsMatch(assemblyFile, @"^Be789\.[A-Za-z_][A-Za-z_0-9]{0,62}\.dll\z"))
            throw new InvalidDataException("Expected a Windows x64 Creator observer assembly.");

        FileStream Verified(string path, string expected)
        {
            Be789Files.Ordinary(new FileInfo(path));
            var input = File.OpenRead(path);
            leases.Add(input);
            if (!Convert.ToHexString(SHA256.HashData(input)).Equals(expected, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException($"Staged author file changed: {Path.GetFileName(path)}");
            input.Position = 0;
            return input;
        }

        var manifest = Verified(Path.Combine(root, "plugin.json"), manifestHash);
        using var document = JsonDocument.Parse(manifest);
        var meta = document.RootElement;
        var native = ObserverNative.Parse(meta.GetProperty("nativeDependencies"));
        if (native.Length == 0 || meta.GetProperty("id").GetString() != author ||
            meta.GetProperty("scorePolicy").GetString() != "isolated" || meta.GetProperty("reloadable").GetBoolean())
            throw new InvalidDataException("Native plugins require a fresh isolated session.");
        var file = Verified(Path.Combine(root, "BepInEx", "plugins", "Community", assemblyFile), pluginHash);
        var id = ObserverNative.CheckImports(file, native);
        var libraries = new Dictionary<string, Lazy<nint>>(StringComparer.OrdinalIgnoreCase);
        foreach (var dependency in native)
        {
            var input = dependency.Open(root);
            leases.Add(input);
            libraries.Add(dependency.FileName, new(() =>
            {
                Console.WriteLine("Loading private DLL for " + author + ": " + dependency.FileName);
                // Retain the loaded module for the entire child process lifetime.
                return NativeLibrary.Load(input.Name, typeof(NativeSession).Assembly, DllImportSearchPath.System32);
            }));
        }
        nint Resolve(string name, Assembly requester, DllImportSearchPath? flags)
        {
            if (requester.ManifestModule.ModuleVersionId != id || !libraries.TryGetValue(name, out var library))
                throw new DllNotFoundException("Unknown private import for " + author + ": " + name);
            return library.Value;
        }
        AppContext.SetData(ResolverKey, (DllImportResolver)Resolve);
    }
}
