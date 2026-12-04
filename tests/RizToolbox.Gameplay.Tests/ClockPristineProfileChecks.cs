using System.Runtime.InteropServices;
using RizToolbox.Adapter.Gameplay;

internal static partial class ClockCodeProfileChecks
{
    internal static int RunPristineReadOnly(string path, int expectedBuild)
    {
        var temporary = Path.Combine(Path.GetTempPath(), "riz-clock-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temporary);
        var image = Path.Combine(temporary, Path.GetFileName(path));
        try
        {
            File.Copy(path, image);
            return CheckPrivateMapping(image, expectedBuild);
        }
        finally
        {
            File.Delete(image);
            Directory.Delete(temporary);
        }
    }

    private static int CheckPrivateMapping(string path, int expectedBuild)
    {
        var module = LoadLibraryEx(path, IntPtr.Zero, 1); // DONT_RESOLVE_DLL_REFERENCES
        if (module == IntPtr.Zero)
            throw new InvalidOperationException("The offline image could not be mapped: " + Marshal.GetLastWin32Error());

        var checks = 0;
        try
        {
            if (expectedBuild == 0)
            {
                Reject(() => GameplayClockCodeProfile.VerifyPristineReadOnly(module));
                Console.WriteLine("Unknown image refused by the pristine clock verifier. Game code calls=0; DllMain calls=0.");
                return 0;
            }

            if (GameplayClockCodeProfile.VerifyPristineReadOnly(module) != expectedBuild)
                throw new InvalidOperationException("The mapped file resolved to a different clock build.");
            checks++;

            // Include every body and the GetTime call displacement within Update.
            var mutationRvas = expectedBuild switch
            {
                25977441 => new[] { 0x400FE1, 0x400C81, 0x400401, 0x3E5671, 0x3FBB11, 0x401219 },
                27110683 => new[] { 0x401111, 0x400DB1, 0x400531, 0x3E57A1, 0x3FBC41, 0x401349 },
                _ => throw new ArgumentOutOfRangeException(nameof(expectedBuild))
            };
            foreach (var rva in mutationRvas)
            {
                var address = IntPtr.Add(module, rva);
                var original = Marshal.ReadByte(address);
                Write(address, (byte)(original ^ 1));
                try
                {
                    Reject(() => GameplayClockCodeProfile.VerifyPristineReadOnly(module));
                    checks++;
                }
                finally { Write(address, original); }
            }

            if (GameplayClockCodeProfile.VerifyPristineReadOnly(module) != expectedBuild)
                throw new InvalidOperationException("Restoring the isolated bytes did not restore pristine evidence.");
            checks++;

            if (expectedBuild == 27110683)
            {
                Reject(() => new GameplayClockCodeProfile(module));
                checks++;
            }
        }
        finally
        {
            if (!FreeLibrary(module))
                throw new InvalidOperationException("The offline image did not unload.");
        }

        Reject(() => GameplayClockCodeProfile.VerifyPristineReadOnly(module));
        checks++;
        Console.WriteLine($"Build {expectedBuild}: {checks} pristine mapped clock checks passed. Game code calls=0; DllMain calls=0.");
        return 0;
    }
}
