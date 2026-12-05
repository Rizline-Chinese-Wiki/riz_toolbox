using System.Runtime.InteropServices;
using RizToolbox.Adapter.Gameplay;
using RizToolbox.Core;
using RizToolbox.Runtime;
using RizToolbox.Runtime.Hooks;
using RizToolbox.Sdk;

internal static partial class ClockCodeProfileChecks
{
    internal static int RunMappedReadBackend(string path, int build)
    {
        var temporary = Path.Combine(Path.GetTempPath(), "riz-clock-backend-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temporary);
        var image = Path.Combine(temporary, "GameAssembly.dll");
        try
        {
            File.Copy(path, image);
            return CheckMappedReadBackend(image, build);
        }
        finally
        {
            File.Delete(image);
            Directory.Delete(temporary);
        }
    }

    private static int CheckMappedReadBackend(string path, int build)
    {
        var module = LoadLibraryEx(path, IntPtr.Zero, 1); // SEC_IMAGE; no game DllMain or import initialization.
        if (module == IntPtr.Zero) throw new InvalidOperationException("The offline image could not be mapped.");
        try
        {
            var newBuild = build == 27110683;
            if (GameplayClockCodeProfile.VerifyPristineReadOnly(module) != build)
                throw new InvalidOperationException("Unexpected mapped build.");
            using var api = new FakeNative();
            api.ConfigureGameplay();
            api.ConfigureMappedReadClock(module, newBuild);
            using var main = new MainThreadDispatcher();
            var provider = new ReadBackendProvider();
            var fingerprint = newBuild ? GameplayClockCodeProfile.Steam27110683Fingerprint : GameplayClockNativeProfile.Fingerprint;
            using var backend = new GameplayNativeBackend(api.GameplayApi, main, provider, gameAssemblyFingerprint: fingerprint);
            using var capture = backend.Capture();
            GameplayClockNativeProfile? formal = null;

            if (newBuild)
            {
                api.SetMappedClockFieldOffset("info.nowRealTime", 0xB0);
                ExpectRaw(capture, "nowRealTime", "pinned instance layout");
                api.SetMappedClockFieldOffset("info.nowRealTime", 0xB4);
                formal = new GameplayClockNativeProfile(api.GameplayApi, api.GameplayApi.ObjectClass(api.GameplayInformation));
                Ensure(formal.ProgressUpdateReturnRva == 0x40134d, "The mapped control profile selected another build's caller.");
            }
            // A recovered read must use the selected file identity even when the
            // first live check failed. No later read can reopen this fixture.
            using var denyRepeatFileReads = newBuild
                ? File.Open(path, FileMode.Open, FileAccess.Read, FileShare.None) : null;

            const string method = "ChartTimeToRealTime";
            var conversion = new GameplayTimeConversionRequest(1, "fixture", 8, GameplayClockUnit.ChartCoordinates, GameplayClockUnit.Seconds);
            using (capture.BeginClockRead())
            {
                var game = capture.ReadClock("nowTime");
                Ensure(game.Unit == GameplayClockUnit.ChartCoordinates && game.Value == (double)7.6f,
                    "Chart coordinates did not retain their verified value.");
                Ensure(capture.ReadClock("nowRealTime").Unit == GameplayClockUnit.Seconds
                    && capture.ReadClock("nowSyncedTime").Unit == GameplayClockUnit.Seconds, "Progress units differ.");

                var mapping = capture.ReadMapping(game)!;
                Ensure(mapping.BuildFingerprint == fingerprint && !mapping.RuntimeVerified
                    && mapping.ProgressTimeInSeconds.Value == 3.8 && mapping.AppliedOffsetSeconds.Value == .2
                    && mapping.ChartDelaySeconds.Value == .25, "Rooted clock fields did not publish the mapped build's evidence.");
                if (newBuild)
                {
                    Ensure(!mapping.GameTimeInSeconds.Available && mapping.Paused is null
                        && capture.ClockSourceIdentity is { Pause: 0 } source && source.Chart == api.MappedClockChart.ToInt64(),
                        "The new read profile omitted chart identity or published unverified conversion or pause state.");
                    ExpectClockUnsupported(() => capture.ConvertTime(conversion));
                    Ensure(provider.Captures == 2 && api.ClockConverterCalls == 0,
                        "Each of the two clock scopes should capture the optional lease once, with no converter call.");
                }
                else
                {
                    Ensure(mapping.GameTimeInSeconds.Available && mapping.Paused == true && capture.ClockSourceIdentity is not null
                        && capture.ConvertTime(conversion).Converted.Value == 4 && provider.Captures == 1 && api.ClockConverterCalls == 2,
                        "The old mapped converter or clock provider regressed.");
                }
            }

            if (newBuild)
            {
                // A previously successful capture must not retain labels after a new scope observes changed metadata/code.
                api.SetMappedClockFieldOffset("info.nowRealTime", 0xB0);
                ExpectRaw(capture, "nowRealTime", "pinned instance layout");
                api.SetMappedClockFieldOffset("info.nowRealTime", 0xB4);

                api.SetMappedClockMethodRva(method, module, 0x400531);
                ExpectRaw(capture, "nowTime", "metadata/entry differs");
                api.SetMappedClockMethodRva(method, module, 0x400530);

                var patched = IntPtr.Add(module, 0x401111);
                var original = Marshal.ReadByte(patched);
                Write(patched, (byte)(original ^ 1));
                try { ExpectRaw(capture, "nowTime", "pinned SHA-256 digest"); }
                finally { Write(patched, original); }

                api.SetGameplayField("info.chart", api.GameplayProgress);
                using (capture.BeginClockRead())
                {
                    Ensure(capture.ReadClock("nowTime").Unit == GameplayClockUnit.ChartCoordinates,
                        "An unrelated chart object invalidated independently typed clock fields.");
                    try
                    {
                        capture.ReadMapping(capture.ReadClock("nowTime"));
                        throw new InvalidOperationException("The snapshot accepted a wrong chart class.");
                    }
                    catch (GameplayStateException error) when (error.Code == ErrorCode.NotReady) { }
                    finally { api.SetGameplayField("info.chart", api.MappedClockChart); }
                    Ensure(capture.ReadMapping(capture.ReadClock("nowTime"))?.ChartDelaySeconds.Value == .25,
                        "A restored chart did not restore the mapped snapshot.");
                }

                Ensure(api.ClockConverterCalls == 0 && api.GameplayCommandCalls == 0
                    && api.GameplayPitchWrites == 0, "Read-only profiling acquired playback ownership or ran a writer.");
                formal!.VerifyCurrent();
            }
            Console.WriteLine($"Mapped build {build}: normal clock reads and read-only fences passed. Game code calls=0; DllMain calls=0.");
            return 0;
        }
        finally { if (!FreeLibrary(module)) throw new InvalidOperationException("The offline image did not unload."); }
    }

    private static void ExpectRaw(GameplayCapture capture, string field, string reason)
    {
        using var scope = capture.BeginClockRead();
        var sample = capture.ReadClock(field);
        Ensure(sample.Available && sample.Unit == GameplayClockUnit.RawGameUnits
            && sample.UnitEvidence?.Contains(reason, StringComparison.Ordinal) == true,
            $"Expected raw {field} with '{reason}', found {sample.Unit}: {sample.UnitEvidence}");
    }

    private static void ExpectClockUnsupported(Action action)
    {
        try { action(); }
        catch (GameplayStateException error) when (error.Code == ErrorCode.OperationUnsupported) { return; }
        throw new InvalidOperationException("Expected the read profile to refuse this clock conversion.");
    }

    private static void Ensure(bool condition, string message)
    { if (!condition) throw new InvalidOperationException(message); }

    private sealed class ReadBackendProvider : INativePlaybackRateProvider, INativePlaybackGetTimeHookProvider
    {
        internal int Captures;
        internal NativePlaybackGetTimeHookLease? Hook;
        public NativePlaybackRateProviderProbe Probe() => new(false, "Read-only fixture.");
        public INativePlaybackRateSource Capture(NativePlaybackRateOrigin origin) => throw new InvalidOperationException("Unexpected rate capture.");
        public NativePlaybackGetTimeHookLease? CaptureGetTimeHook() { Captures++; return Hook; }
    }
}

sealed partial class FakeNative
{
    private readonly Dictionary<IntPtr, IntPtr> _mappedClockNames = new();
    private IntPtr _mappedClockController, _mappedClockControllerBase;
    private bool _mappedClockAllowsLegacyConversion;
    internal IntPtr MappedClockChart { get; private set; }
    internal int ClockConverterCalls { get; private set; }

    internal void ConfigureMappedReadClock(IntPtr module, bool newBuild)
    {
        _mappedClockAllowsLegacyConversion = !newBuild;
        var controllerType = PristineType("NormalModeInLevelController");
        var controllerBaseType = AddType("InLevelController", 18, false, 8);
        _mappedClockController = ClassOf(controllerType);
        _mappedClockControllerBase = ClassOf(controllerBaseType);
        var controllerField = _gameplayFields["controller.info"].Field;
        _structFields[_mappedClockController].Remove(controllerField);
        _structFields[_mappedClockControllerBase] = new() { controllerField };
        _gameplayFieldParents[controllerField] = _mappedClockControllerBase;

        var information = PristineType("InLevel.LevelInformation");
        var progress = PristineType("InLevel.ProgressControl");
        var player = PristineType("Pigeon.MUGToolkit.Core.MUGMusicPlayer");
        var chart = AddType("InLevel.Chart", 18, false, 8);
        var shifts = AddType("System.Collections.Generic.List<InLevel.KeyPoint>", 21, false, 8);
        MappedClockChart = Box(chart, new byte[16]);
        GameplayField("info.chart", information, "chart", chart, GameplayInformation, MappedClockChart);
        GameplayField("progress.player", progress, "<MusicPlayer>k__BackingField", player, GameplayProgress, GameplayPlayer);
        GameplayField("chart.delay", chart, "chartDelayMs", Int32, MappedClockChart, 250);
        GameplayField("chart.bpm", chart, "bPM", Single, MappedClockChart, 120f);
        GameplayField("chart.shifts", chart, "bpmShifts", shifts, MappedClockChart, IntPtr.Zero);

        foreach (var (field, offset) in new[]
        {
            ("controller.info", 0x28), ("info.nowTime", 0xB0), ("info.nowRealTime", 0xB4), ("info.nowSyncedTime", 0xB8),
            ("info.progress", 0x28), ("info.chart", 0x88), ("progress.info", 0x20), ("progress.preparing", 0x40),
            ("progress.playing", 0x42), ("progress.offset", 0x48), ("progress.now", 0x50), ("progress.ready", 0x65),
            ("progress.player", 0x38), ("chart.delay", 0x14), ("chart.bpm", 0x30), ("chart.shifts", 0x38)
        })
            SetMappedClockFieldOffset(field, offset);

        var delta = newBuild ? 0x130 : 0;
        _gameplayMethods.Remove(GameplayGetTimeMethod);
        GameplayGetTimeMethod = AddMappedClockMethod(player, "GetTime", Single, module, 0x3FBB10 + delta);
        AddMappedClockMethod(progress, "Update", Void, module, 0x400FE0 + delta);
        AddMappedClockMethod(progress, "RealTimeToChartTime", Single, module, 0x400C80 + delta, _gameplayDouble);
        AddMappedClockMethod(progress, "ChartTimeToRealTime", Single, module, 0x400400 + delta, _gameplayDouble);
        AddMappedClockMethod(chart, "get_ChartDelay", Single, module, 0x3E5670 + delta);
        Add("il2cpp_method_get_name", "Ptr1", nameof(MappedClockMethodName));
        Add("il2cpp_class_get_parent", "Ptr1", nameof(MappedClockClassParent));
        Add("il2cpp_runtime_invoke", "RuntimeInvoke", nameof(MappedClockInvoke));
        GameplayApi = new NativeRuntime(ExportPointer);
        GameplayApi.BindCurrentThread();
    }

    internal void SetMappedClockFieldOffset(string fieldName, int offset)
    {
        var field = _gameplayFields[fieldName].Field;
        var old = _fieldMetadata[field];
        _fieldMetadata[field] = (old.Name, old.Type, offset);
    }

    internal void SetMappedClockMethodRva(string name, IntPtr module, int rva)
    {
        var method = _mappedClockNames.Keys.Single(key => _gameplayMethods[key].Name == name);
        var layout = Marshal.PtrToStructure<HookTargetValidation.MethodInfo2022>(method);
        layout.MethodPointer = IntPtr.Add(module, rva);
        Marshal.StructureToPtr(layout, method, false);
    }

    internal VerifiedHookTarget CreateMappedClockHookTarget()
    {
        var metadata = Marshal.PtrToStructure<HookTargetValidation.MethodInfo2022>(GameplayGetTimeMethod);
        var returnType = GameplayAllocate(16);
        Marshal.Copy(new byte[16], 0, returnType, 16);
        Marshal.WriteInt32(returnType, 8, 0x0c0000); // Il2CppType::R4
        _types.Add(returnType, _types[Single]);
        _gameplayMethods[GameplayGetTimeMethod] = _gameplayMethods[GameplayGetTimeMethod] with { Return = returnType };
        metadata.ReturnType = returnType;
        Marshal.StructureToPtr(metadata, GameplayGetTimeMethod, false);
        return new("mapped-stock-clock", metadata.MethodPointer, GameplayGetTimeMethod, metadata.Class, ExactHookAbi.InstanceSingleReturn0);
    }

    private IntPtr AddMappedClockMethod(IntPtr type, string name, IntPtr returns, IntPtr module, int rva, params IntPtr[] parameters)
    {
        var method = GameplayAllocate(Marshal.SizeOf<HookTargetValidation.MethodInfo2022>());
        var clazz = ClassOf(type);
        var text = GameplayText(name);
        _gameplayMethods.Add(method, new(clazz, name, false, returns, parameters));
        _mappedClockNames.Add(method, text);
        Marshal.StructureToPtr(new HookTargetValidation.MethodInfo2022
        {
            MethodPointer = IntPtr.Add(module, rva),
            Name = text, Class = clazz, ReturnType = returns, ParameterCount = (byte)parameters.Length
        }, method, false);
        return method;
    }

    private IntPtr PristineType(string name) => _types.Single(entry => entry.Value.Name == name).Key;
    private IntPtr MappedClockMethodName(IntPtr method) => _mappedClockNames.TryGetValue(method, out var name) ? name : GameplayMethodName(method);
    private IntPtr MappedClockClassParent(IntPtr clazz) => clazz == _mappedClockController ? _mappedClockControllerBase : ClassParent(clazz);

    private IntPtr MappedClockInvoke(IntPtr method, IntPtr instance, IntPtr arguments, IntPtr exception)
    {
        if (!_mappedClockNames.ContainsKey(method)) return GameplayInvoke(method, instance, arguments, exception);
        if (!_mappedClockAllowsLegacyConversion || _gameplayMethods[method].Name != "ChartTimeToRealTime")
            throw new InvalidOperationException("No mapped clock code may be executed in this fixture.");
        ClockConverterCalls++;
        Marshal.WriteIntPtr(exception, IntPtr.Zero);
        AllGameplayReceiversRooted &= HasRootFor(instance);
        return Box(Single, BitConverter.GetBytes((float)(Marshal.PtrToStructure<double>(Marshal.ReadIntPtr(arguments)) / 2)));
    }
}
