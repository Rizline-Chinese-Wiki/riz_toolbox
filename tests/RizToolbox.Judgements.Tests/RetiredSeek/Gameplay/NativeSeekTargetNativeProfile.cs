using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using RizToolbox.Runtime;
using RizToolbox.Runtime.Hooks;

namespace RizToolbox.Adapter.Gameplay;

/// <summary>Exact source identity for target-state reads; a chart conversion profile alone is insufficient.</summary>
internal interface ISeekTargetNativeProfile : ISeekChartNativeProfile
{
    IntPtr InformationClass { get; }
    IntPtr NoteClass { get; }
    IntPtr JudgeClass { get; }
    IntPtr HoldClass { get; }
    IntPtr ChallengeTimeClass { get; }
    void VerifyChartToRealTime() => VerifyCurrent();
}

/// <summary>Read-only source contract for a new practice epoch. Complete native consumers are
/// pinned, but this does not replay input/history, initialize Judge, or restore Hold geometry.</summary>
internal sealed class NativeSeekTargetNativeProfile : ISeekTargetNativeProfile
{
    internal const string Fingerprint = GameplayClockNativeProfile.Fingerprint;
    internal const bool RuntimeTargetStateVerified = false;
    internal const bool HoldContinuationClosureKnown = false;
    internal const bool ProductionAdmissionKnown = false;
    internal const string Evidence = "Pinned GameAssembly " + Fingerprint
        + "; complete LevelControl.Start, NoteJudgeControl.Update, HoldControl.Update and both time-converter bodies and exact metadata."
        + " Judge seed ordering uses chart note.time and the original nested swap algorithm; windows use float32 progress seconds."
        + " Progress seconds mean ProgressControl._nowTime (GetTime minus initialized _offset), not media/GetTime seconds."
        + " The wrapped chart profile pins conversions and the nowSyncedTime producer; chart delay is not added again."
        + " Projection stops before input/AutoPlay consumption; no history, Judge initialization, Hold geometry or engine closure is implied.";
    private readonly NativeRuntime _api;
    private readonly ISeekChartNativeProfile _chart;
    private readonly int _thread = Environment.CurrentManagedThreadId;
    private readonly IntPtr _module;
    private readonly string _path;
    private readonly List<NativeMetadataClass> _classes = new();
    private readonly List<NativeMetadataMethod> _methods = new();
    private readonly List<NativeExactReadField> _fields = new();
    private readonly NativeMetadataMethod _levelStart, _chartToReal;
    private readonly CodeProfile _code;
    private int _checking, _faulted;
    public IntPtr ChartClass => _chart.ChartClass;
    public IntPtr ProgressClass => _chart.ProgressClass;
    public IntPtr InformationClass { get; }
    public IntPtr NoteClass { get; }
    public IntPtr JudgeClass { get; }
    public IntPtr HoldClass { get; }
    public IntPtr ChallengeTimeClass { get; }

    internal NativeSeekTargetNativeProfile(NativeRuntime api, ISeekChartNativeProfile chartProfile)
    {
        ArgumentNullException.ThrowIfNull(api); ArgumentNullException.ThrowIfNull(chartProfile);
        _api = api; _chart = chartProfile;
        if (!OperatingSystem.IsWindows() || IntPtr.Size != 8)
            throw new UnsupportedSignatureException("Target-state source evidence requires the pinned Windows x64 image.");
        _module = GetModuleHandle("GameAssembly.dll");
        if (_module == IntPtr.Zero) throw new UnsupportedSignatureException("The actual target-state image is absent.");
        var path = new StringBuilder(32768);
        var count = GetModuleFileName(_module, path, path.Capacity);
        if (count == 0 || count >= path.Capacity)
            throw new UnsupportedSignatureException("The mapped target-state image path is unavailable.");
        _path = path.ToString();
        using (var file = File.OpenRead(_path))
        using (var hash = SHA256.Create())
        {
            var fingerprint = Convert.ToHexString(hash.ComputeHash(file)).ToLowerInvariant();
            _code = fingerprint switch
            {
                Fingerprint => OriginalCode,
                NativeFirstInstallImageProfile.Steam27110683 => UpdatedCode,
                _ => throw new UnsupportedSignatureException("The target-state image differs from the pinned source evidence.")
            };
            if (_chart is IGameplayClockReadProfile clock && clock.BuildFingerprint != fingerprint)
                throw new UnsupportedSignatureException("The chart clock and target-state code belong to different game images.");
        }
        _chart.VerifyCurrent();
        InformationClass = Class("LevelInformation");
        NoteClass = Class("NoteInformation");
        JudgeClass = Class("NoteJudgeControl");
        HoldClass = Class("HoldControl");
        ChallengeTimeClass = Class("ChallengeTime");
        var level = Class("LevelControl");
        var noteData = Class("Note");
        var noteControl = Class("NoteControl");
        RequireClass(ChartClass, "InLevel.Chart"); RequireClass(ProgressClass, "InLevel.ProgressControl");
        CaptureFields(level, noteData, noteControl);
        _levelStart = Bind(level, "Start", _code.LevelStart);
        Bind(JudgeClass, "Update", _code.JudgeUpdate);
        Bind(HoldClass, "Update", _code.HoldUpdate);
        _chartToReal = Bind(ProgressClass, "ChartTimeToRealTime", "System.Single", _code.ChartToReal, "System.Double");
        Bind(ProgressClass, "RealTimeToChartTime", "System.Single", _code.RealToChart, "System.Double");
        VerifyCurrent();
    }

    private void CaptureFields(IntPtr level, IntPtr noteData, IntPtr noteControl)
    {
        Field(level, "levelInformation", "InLevel.LevelInformation", 0x20);
        Field(InformationClass, "levelControl", "InLevel.LevelControl", 0x20);
        Field(InformationClass, "progressControl", "InLevel.ProgressControl", 0x28);
        Field(InformationClass, "noteControl", "InLevel.NoteControl", 0x40);
        Field(InformationClass, "holdControl", "InLevel.HoldControl", 0x48);
        Field(InformationClass, "noteJudgeControl", "InLevel.NoteJudgeControl", 0x58);
        Field(InformationClass, "chart", "InLevel.Chart", 0x88);
        Field(InformationClass, "allComboNum", "System.Int32", 0x90);
        Field(InformationClass, "challengeTimeComboNum", "System.Int32", 0x94);
        Field(InformationClass, "speed", "System.Single", 0x98);
        Field(InformationClass, "offset", "System.Single", 0x9c);
        Field(InformationClass, "judgeTime", "System.Single", 0xa0);
        Field(InformationClass, "maxPerfectJudgeTimeInChallengeTime", "System.Single", 0xa4);
        Field(InformationClass, "normalPerfectJudgeTimeInChallengeTime", "System.Single", 0xa8);
        Field(InformationClass, "badTime", "System.Single", 0xac);
        Field(InformationClass, "nowTime", "System.Single", 0xb0);
        Field(InformationClass, "nowRealTime", "System.Single", 0xb4);
        Field(InformationClass, "nowSyncedTime", "System.Single", 0xb8);
        Field(InformationClass, "challengeCompletely", "System.Boolean", 0xbc);
        Field(InformationClass, "inChallengeTime", "System.Boolean", 0xbd);
        Field(InformationClass, "levelOver", "System.Boolean", 0xc0);
        Field(InformationClass, "sceneWidth", "System.Single", 0xc4);
        Field(ProgressClass, "levelInformation", "InLevel.LevelInformation", 0x20);
        Field(ProgressClass, "prepared", "System.Boolean", 0x41);
        Field(ProgressClass, "isPlaying", "System.Boolean", 0x42);
        Field(ProgressClass, "_offset", "System.Double", 0x48);
        Field(ProgressClass, "_nowTime", "System.Double", 0x50);
        Field(ProgressClass, "timeReady", "System.Boolean", 0x65);
        Field(ChartClass, "chartDelayMs", "System.Int32", 0x14);
        Field(ChartClass, "challengeTimes", "System.Collections.Generic.List<InLevel.ChallengeTime>", 0x28);
        Field(ChallengeTimeClass, "checkPoint", "System.Single", 0x10);
        Field(ChallengeTimeClass, "start", "System.Single", 0x14);
        Field(ChallengeTimeClass, "end", "System.Single", 0x18);
        Field(ChallengeTimeClass, "transTime", "System.Single", 0x1c);
        Field(noteControl, "levelInformation", "InLevel.LevelInformation", 0x20);
        Field(noteControl, "notes", "InLevel.NoteInformation[]", 0x28);
        Field(noteControl, "allNotes", "InLevel.NoteInformation[]", 0x30);
        Field(noteData, "type", "System.Int32", 0x10);
        Field(noteData, "time", "System.Single", 0x14);
        Field(noteData, "otherInformations", "System.Collections.Generic.List<System.Single>", 0x20);
        Field(NoteClass, "lineInformation", "InLevel.LineInformation", 0x20);
        Field(NoteClass, "noteData", "InLevel.Note", 0x28);
        Field(NoteClass, "isActive", "System.Boolean", 0x30);
        Field(NoteClass, "destroyed", "System.Boolean", 0x31);
        Field(NoteClass, "realTime", "System.Single", 0x34);
        Field(NoteClass, "holdEndRealTime", "System.Single", 0x38);
        Field(NoteClass, "holdEndFlag", "UnityEngine.Transform", 0x40);
        Field(NoteClass, "holdLine", "UnityEngine.Transform", 0x48);
        Field(NoteClass, "lastFrameHoldLineLength", "System.Single", 0x50);
        Field(NoteClass, "isStaticNote", "System.Boolean", 0x54);
        Field(NoteClass, "missed", "System.Boolean", 0x55);
        Field(NoteClass, "inChallengeTime", "System.Boolean", 0x56);
        Field(NoteClass, "fingerIds", "System.Collections.Generic.List<System.Int32>", 0x58);
        Field(JudgeClass, "levelInformation", "InLevel.LevelInformation", 0x20);
        Field(JudgeClass, "notes", "System.Collections.Generic.List<InLevel.NoteInformation>", 0x38);
        Field(JudgeClass, "tapNotesWaitingForJudge", "System.Collections.Generic.List<InLevel.NoteInformation>", 0x40);
        Field(JudgeClass, "dragNotesWaitingForJudge", "System.Collections.Generic.List<InLevel.NoteInformation>", 0x48);
        Field(JudgeClass, "holdOnJudgeCount", "System.Int32", 0x50);
        Field(JudgeClass, "_judgeTime", "System.Single", 0x54);
        Field(JudgeClass, "_maxPerfectJudgeTimeInChallengeTime", "System.Single", 0x58);
        Field(JudgeClass, "_normalPerfectJudgeTimeInChallengeTime", "System.Single", 0x5c);
        Field(JudgeClass, "badTime", "System.Single", 0x60);
        Field(JudgeClass, "_nowTime", "System.Single", 0x64);
        Field(JudgeClass, "_sceneWidth", "System.Single", 0x68);
        Field(JudgeClass, "_instantiateReady", "System.Boolean", 0x6c);
        Field(JudgeClass, "<InstantiateBadHit>k__BackingField", "System.Boolean", 0x78);
        Field(JudgeClass, "<AutoPlay>k__BackingField", "System.Boolean", 0x79);
        Field(JudgeClass, "<FreeHold>k__BackingField", "System.Boolean", 0x7a);
        Field(HoldClass, "levelInformation", "InLevel.LevelInformation", 0x20);
        Field(HoldClass, "holdNotes", "System.Collections.Generic.List<InLevel.NoteInformation>", 0x28);
        Field(HoldClass, "runningHoldNotes", "System.Collections.Generic.List<InLevel.NoteInformation>", 0x30);
        Field(HoldClass, "_nowTime", "System.Single", 0x38);
        Field(HoldClass, "_speed", "System.Single", 0x3c);
        Field(HoldClass, "_holdLineLength", "System.Single", 0x40);
    }

    private IntPtr Class(string name)
    {
        var cls = _api.Class("Assembly-CSharp.dll", "InLevel", name);
        RequireClass(cls, "InLevel." + name);
        return cls;
    }
    private void RequireClass(IntPtr cls, string name)
    {
        var description = _api.InspectMetadataClass(cls);
        if (description.TypeName != name)
            throw new UnsupportedSignatureException("Target-state metadata has another exact class: " + name);
        _classes.Add(description);
    }
    private void Field(IntPtr cls, string name, string type, int offset)
        => _fields.Add(_api.InspectExactDeclaredReadField(cls, name, type, false, offset));
    private NativeMetadataMethod Bind(IntPtr cls, string name, Body body)
        => Bind(cls, name, "System.Void", body);
    private NativeMetadataMethod Bind(IntPtr cls, string name, string returns, Body body, params string[] parameters)
    {
        var method = _api.InspectDeclaredMethod(cls, name, parameters, returns, _module);
        if (method.Entry?.Rva != body.Rva || method.GenericMethod || method.InflatedMethod
            || (method.Flags & 0x10) != 0)
            throw new UnsupportedSignatureException("Target-state method metadata/entry differs: " + name);
        _methods.Add(method);
        return method;
    }

    private void BeginVerification()
    {
        if (Environment.CurrentManagedThreadId != _thread)
            throw new InvalidOperationException("Target-state profile must be verified on its owner thread.");
        if (Volatile.Read(ref _faulted) != 0)
            throw new UnsupportedSignatureException("The target-state source profile has been withdrawn.");
        if (Interlocked.CompareExchange(ref _checking, 1, 0) != 0)
            throw new InvalidOperationException("Target-state source verification cannot reenter.");
    }

    // Conversion only consumes the retained progress/chart graph. The complete
    // target profile is checked before constructing the plan and again before
    // using it. Check this exact declaration and code around each native call.
    public void VerifyChartToRealTime()
    {
        BeginVerification();
        try
        {
            _chart.VerifyCurrent(); VerifyModule();
            VerifyMethod(_chartToReal);
            VerifyUnmodifiedBody(_module, _code.ChartToReal);
            VerifyModule();
        }
        catch { Interlocked.Exchange(ref _faulted, 1); throw; }
        finally { Volatile.Write(ref _checking, 0); }
    }

    public void VerifyCurrent()
    {
        BeginVerification();
        try
        {
            _chart.VerifyCurrent(); VerifyModule();
            foreach (var expected in _classes)
                if (_api.InspectMetadataClass(expected.Class) != expected)
                    throw new UnsupportedSignatureException("Target-state class metadata changed: " + expected.TypeName);
            foreach (var field in _fields)
                if (_api.InspectExactDeclaredReadField(field.DeclaringClass, field.Name, field.TypeName, false, field.Offset) != field)
                    throw new UnsupportedSignatureException("Target-state field metadata changed: " + field.Name);
            foreach (var expected in _methods) VerifyMethod(expected);
            VerifyLevelStartBody(_module, _levelStart.MethodInfo, _levelStart.DeclaringClass.Class, _code.LevelStart);
            VerifyUnmodifiedBody(_module, _code.JudgeUpdate);
            VerifyUnmodifiedBody(_module, _code.HoldUpdate);
            VerifyUnmodifiedBody(_module, _code.ChartToReal);
            VerifyUnmodifiedBody(_module, _code.RealToChart);
            foreach (var constant in Constants)
            {
                var expected = Convert.FromHexString(constant.HexBytes);
                var address = IntPtr.Add(_module, constant.Rva);
                HookTargetValidation.VerifyReadable(address, (nuint)expected.Length);
                var actual = new byte[expected.Length]; Marshal.Copy(address, actual, 0, actual.Length);
                if (!actual.AsSpan().SequenceEqual(expected))
                    throw new UnsupportedSignatureException("A target-state source constant changed: " + constant.Name);
            }
            VerifyModule(); _chart.VerifyCurrent();
        }
        catch { Interlocked.Exchange(ref _faulted, 1); throw; }
        finally { Volatile.Write(ref _checking, 0); }
    }

    private void VerifyMethod(NativeMetadataMethod expected)
    {
        var current = _api.InspectDeclaredMethod(expected.DeclaringClass.Class, expected.Name,
            expected.ParameterTypes.ToArray(), expected.ReturnType, _module);
        if (current.MethodInfo != expected.MethodInfo || current.DeclaringClass != expected.DeclaringClass
            || current.Entry != expected.Entry || current.Flags != expected.Flags
            || current.ImplementationFlags != expected.ImplementationFlags || current.GenericMethod || current.InflatedMethod)
            throw new UnsupportedSignatureException("Target-state method metadata changed: " + expected.Name);
    }

    internal static void VerifyLevelStartBody(IntPtr module, IntPtr methodInfo, IntPtr declaringClass,
        NativeFirstInstallImageProfile image)
        => VerifyLevelStartBody(module, methodInfo, declaringClass,
            image.ImageSha256 == NativeFirstInstallImageProfile.Steam27110683 ? UpdatedCode.LevelStart : OriginalCode.LevelStart);

    private static void VerifyLevelStartBody(IntPtr module, IntPtr methodInfo, IntPtr declaringClass, Body body)
    {
        if (!ExactHookBroker.TryVerifyLevelStartOriginalBody(module, methodInfo, declaringClass, body.Rva))
            VerifyUnmodifiedBody(module, body);
    }

    private static void VerifyUnmodifiedBody(IntPtr module, Body body)
    {
        var address = IntPtr.Add(module, body.Rva);
        HookTargetValidation.VerifyExecutable(address, module);
        HookTargetValidation.VerifyReadable(address, (nuint)body.Length);
        var bytes = new byte[body.Length]; Marshal.Copy(address, bytes, 0, bytes.Length);
        if (!Convert.ToHexString(SHA256.HashData(bytes)).Equals(body.Sha256, StringComparison.OrdinalIgnoreCase))
            throw new UnsupportedSignatureException("A complete target-state source body changed: " + body.Name);
    }
    private void VerifyModule()
    {
        if (GetModuleHandle("GameAssembly.dll") != _module || GetModuleHandle(_path) != _module)
            throw new UnsupportedSignatureException("The target-state source module changed or was unloaded.");
    }
    internal sealed record Body(string Name, int Rva, int Length, string Sha256);
    internal sealed record DataConstant(string Name, int Rva, string HexBytes);
    internal static IReadOnlyList<DataConstant> Constants { get; } = Array.AsReadOnly(new DataConstant[]
    {
        new("SortAndHold.DoubleEpsilon", 0x17c4bc0, "8dedb5a0f7c6b03e"),
        new("SortAndHold.FloatAbsMask", 0x17c4c70, "ffffff7fffffff7fffffff7fffffff7f"),
    });
    // Reproduction: work/seek-target-policy-astra-20261108/verify-target-profile.py.
    // Full next-metadata spans include each complete image runtime-function body.
    // The producer remains the wrapped clock profile's responsibility. Converter
    // metadata is rechecked here too, so a redirected MethodInfo cannot bypass it.
    private sealed record CodeProfile(Body LevelStart, Body JudgeUpdate, Body HoldUpdate, Body ChartToReal, Body RealToChart);

    private static readonly CodeProfile OriginalCode = new(
        new("LevelControl.Start", ExactHookBroker.LevelStartBodyRva,
            ExactHookBroker.LevelStartBodyLength, ExactHookBroker.LevelStartBodySha256),
        new("NoteJudgeControl.Update", 0x3fd9e0, 8416, "8d9b7cf9dc1995d2a304f8532c4bc935e3291b9af3b724d7c6449b26d9ac7e98"),
        new("HoldControl.Update", 0x3e80e0, 3616, "127370acc502e038ad3a37a9409856303698b3da8b5d3b37b2a913292b5089fe"),
        new("ProgressControl.ChartTimeToRealTime", 0x400400, 624, "0a9e0327261de3d598c27d21a77f72adfbc5e9d587644b506a198008124efef2"),
        new("ProgressControl.RealTimeToChartTime", 0x400c80, 624, "198a612876421ca443fd64d8248f196f731b81764dcbbcd3dbc48021331b8d2c"));

    private static readonly CodeProfile UpdatedCode = new(
        new("LevelControl.Start", ExactHookBroker.UpdatedLevelStartBodyRva,
            ExactHookBroker.UpdatedLevelStartBodyLength, ExactHookBroker.UpdatedLevelStartBodySha256),
        new("NoteJudgeControl.Update", 0x3fdb10, 8416, "f43df982fc7754dec04b4a1678733c3f130a6b83220a63e25af96aad0440dae7"),
        new("HoldControl.Update", 0x3e8210, 3616, "bd8a49bd34b58bf91e69d35a86bada25c23a46828f0289be39715ade11359f89"),
        new("ProgressControl.ChartTimeToRealTime", 0x400530, 624, "a7d7e81119e38e4006e825f9788a922aa88d078d0d574b14bdd45b2211721244"),
        new("ProgressControl.RealTimeToChartTime", 0x400db0, 624, "aa56d67b948fb4ed19e93815107172c801cdd7f16202dae3f6b8e85ce755a916"));
    [DllImport("kernel32", CharSet = CharSet.Unicode)] private static extern IntPtr GetModuleHandle(string name);
    [DllImport("kernel32", CharSet = CharSet.Unicode)] private static extern uint GetModuleFileName(IntPtr module, StringBuilder path, int size);
}
