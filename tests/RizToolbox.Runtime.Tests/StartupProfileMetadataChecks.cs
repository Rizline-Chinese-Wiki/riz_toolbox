using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using RizToolbox.Adapter;
using RizToolbox.Runtime;
using RizToolbox.Sdk;

internal static class StartupProfileMetadataChecks
{
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void SetDataDirectory([MarshalAs(UnmanagedType.LPUTF8Str)] string directory);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate IntPtr InitializeIl2Cpp([MarshalAs(UnmanagedType.LPUTF8Str)] string domain);

    internal static int Run(string gameDirectory)
    {
        var assemblyPath = Path.GetFullPath(Path.Combine(gameDirectory, "GameAssembly.dll"));
        using var input = File.OpenRead(assemblyPath);
        var fingerprint = Convert.ToHexString(SHA256.HashData(input)).ToLowerInvariant();
        var profile = BuildProfiles.Select(Path.Combine(AppContext.BaseDirectory, "profiles"), fingerprint);
        var binding = profile.Types[profile.TickType];
        if (profile.Id != "steam-27110683" || binding != new TypeBinding("Assembly-CSharp.dll", "", "GameManager")
            || profile.TickMethod != "Update")
            throw new InvalidOperationException("This test requires the Steam 27110683 startup profile and its exact tick binding.");

        var assembly = NativeLibrary.Load(assemblyPath, typeof(StartupProfileMetadataChecks).Assembly,
            DllImportSearchPath.UseDllDirectoryForDependencies | DllImportSearchPath.SafeDirectories);
        var ticks = 0;
        var bridge = new RuntimeBridge(binding.Assembly, binding.Namespace, binding.Name, profile.TickMethod,
            (_, _) => ticks++, new Logger());
        bridge.Start();
        if (bridge.IsReady || ticks != 0 || bridge.StartupFailureDetail?.Contains("pre-init producer is not already loaded") != true)
            throw new InvalidOperationException("The matched profile did not stop at the unloaded native producer.");

        // This executable is a dedicated subprocess. Initialize metadata without
        // Unity scene startup, game method dispatch or Toolbox publication.
        var setDataDirectory = Marshal.GetDelegateForFunctionPointer<SetDataDirectory>(
            NativeLibrary.GetExport(assembly, "il2cpp_set_data_dir"));
        var initialize = Marshal.GetDelegateForFunctionPointer<InitializeIl2Cpp>(
            NativeLibrary.GetExport(assembly, "il2cpp_init"));
        setDataDirectory(Path.GetFullPath(Path.Combine(gameDirectory, "Rizline_Data", "il2cpp_data")));
        if (initialize("Rizline") == IntPtr.Zero)
            throw new InvalidOperationException("IL2CPP metadata initialization failed.");

        var api = new NativeRuntime(assembly);
        api.BindCurrentThread();
        foreach (var type in profile.Types.Values)
            api.Class(type.Assembly, type.Namespace, type.Name);
        var manager = api.Class(binding.Assembly, binding.Namespace, binding.Name);
        var method = api.Method(manager, profile.TickMethod, 0);
        if (!api.MatchesStartupTick(method, binding.Assembly, binding.Namespace, binding.Name, profile.TickMethod)
            || api.DescribeFieldType(manager, "Instance") != binding.Name)
            throw new InvalidOperationException("The real IL2CPP metadata does not satisfy the host tick binding.");
        var awake = api.Method(manager, "Awake", 0);
        if (api.MatchesStartupTick(awake, binding.Assembly, binding.Namespace, binding.Name, profile.TickMethod)
            || api.MatchesStartupTick(method, "UnityEngine.CoreModule.dll", binding.Namespace, binding.Name, profile.TickMethod))
            throw new InvalidOperationException("The startup predicate accepted an unrelated method or declaring assembly.");

        Console.WriteLine(JsonSerializer.Serialize(new
        {
            adapterProfile = profile.Id, gameAssemblySha256 = fingerprint, typesResolved = profile.Types.Count,
            tick = $"{binding.Assembly}:{binding.Name}.{profile.TickMethod}", signature = api.DescribeReturnType(method) + " ()",
            transportAttached = bridge.IsReady, transportFailure = bridge.StartupFailureDetail, hostTicks = ticks
        }));
        return 0;
    }

    private sealed class Logger : ILogger
    {
        public void Log(LogLevel level, string message, Exception? error = null) { }
    }
}
