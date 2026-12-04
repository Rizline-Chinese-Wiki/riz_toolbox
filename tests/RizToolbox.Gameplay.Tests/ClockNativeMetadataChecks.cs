using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using RizToolbox.Adapter.Gameplay;
using RizToolbox.Runtime;

internal static partial class ClockCodeProfileChecks
{
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void SetClockDataDirectory([MarshalAs(UnmanagedType.LPUTF8Str)] string path);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate IntPtr InitializeClockMetadata([MarshalAs(UnmanagedType.LPUTF8Str)] string domain);

    // Run this mode in a dedicated process with an isolated set of stock files.
    // Keep the initialized IL2CPP library for that process's lifetime.
    internal static int RunNativeClockMetadata(string gameDirectory, int expectedBuild)
    {
        var expected = expectedBuild switch
        {
            25977441 => GameplayClockNativeProfile.Fingerprint,
            27110683 => GameplayClockCodeProfile.Steam27110683Fingerprint,
            _ => throw new ArgumentOutOfRangeException(nameof(expectedBuild))
        };
        gameDirectory = Path.GetFullPath(gameDirectory);
        var imagePath = Path.Combine(gameDirectory, "GameAssembly.dll");
        using var image = File.OpenRead(imagePath);
        using var baselib = File.OpenRead(Path.Combine(gameDirectory, "baselib.dll"));
        if (!Convert.ToHexString(SHA256.HashData(image)).Equals(expected, StringComparison.OrdinalIgnoreCase)
            || Convert.ToHexString(SHA256.HashData(baselib)) != "E4D1FC45C23B320496F851B8BE98914A7507418C174E9A6567AFCC4F92472894")
            throw new InvalidOperationException("The native metadata fixture requires the exact unmodified game binaries.");

        var module = NativeLibrary.Load(imagePath, typeof(ClockCodeProfileChecks).Assembly,
            DllImportSearchPath.UseDllDirectoryForDependencies | DllImportSearchPath.SafeDirectories);
        var setDirectory = Marshal.GetDelegateForFunctionPointer<SetClockDataDirectory>(
            NativeLibrary.GetExport(module, "il2cpp_set_data_dir"));
        var initialize = Marshal.GetDelegateForFunctionPointer<InitializeClockMetadata>(
            NativeLibrary.GetExport(module, "il2cpp_init"));
        setDirectory(Path.Combine(gameDirectory, "Rizline_Data", "il2cpp_data"));
        if (initialize("Rizline") == IntPtr.Zero)
            throw new InvalidOperationException("Could not initialize the isolated IL2CPP metadata.");

        var api = new NativeRuntime(module);
        api.BindCurrentThread();
        var information = api.Class("Assembly-CSharp.dll", "InLevel", "LevelInformation");
        Action verify;
        if (expectedBuild == 27110683)
        {
            var controller = api.Class("Assembly-CSharp.dll", "", "NormalModeInLevelController");
            var profile = new GameplayPristineClockProfile(api, information, controller);
            verify = profile.VerifyCurrent;
        }
        else
        {
            var profile = new GameplayClockNativeProfile(api, information);
            verify = profile.VerifyCurrent;
        }

        verify();
        const int warmChecks = 32;
        var elapsed = Stopwatch.StartNew();
        for (var index = 0; index < warmChecks; index++) verify();
        elapsed.Stop();
        Console.WriteLine(JsonSerializer.Serialize(new
        {
            build = expectedBuild,
            realIl2CppMetadata = true,
            fieldsAndMethodsVerified = true,
            warmChecks,
            meanVerifyMilliseconds = elapsed.Elapsed.TotalMilliseconds / warmChecks,
            gameMethodsExecuted = false,
            hostStarted = false
        }));
        return 0;
    }
}
