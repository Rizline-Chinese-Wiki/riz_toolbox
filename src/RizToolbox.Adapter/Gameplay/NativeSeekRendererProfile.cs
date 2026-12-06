using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using RizToolbox.Runtime;
using RizToolbox.Runtime.Hooks;

namespace RizToolbox.Adapter.Gameplay;

/// <summary>A chart profile alone does not identify renderer command methods.</summary>
internal interface ISeekRendererNativeProfile : ISeekChartNativeProfile
{
    IntPtr NoteClass { get; }
    IntPtr RendererClass { get; }
    IntPtr PoolClass { get; }
    IntPtr ChildClass { get; }
    IntPtr AppearMethod { get; }
    IntPtr DisappearMethod { get; }
}

/// <summary>Exact metadata and complete script/wrapper bodies for the pinned image.
/// Invokes no game methods. Includes allocation and dirty-return branches but does
/// not establish an inverse, engine callback closure, or deferred completion.</summary>
internal sealed class NativeSeekRendererProfile : ISeekRendererNativeProfile
{
    internal const string Fingerprint = GameplayClockNativeProfile.Fingerprint;
    internal const bool RuntimeEffectsVerified = false;
    internal const bool EngineConsumerClosureKnown = false;
    internal const bool ExactInverseKnown = false;
    internal const string Evidence = "Pinned GameAssembly " + Fingerprint
        + "; complete NoteInformation Appear/Disappear/SendRendererEvent, EasyPool and EasyPoolChild bodies;"
        + " exact Transform/Instantiate wrappers and directly used shared List helper bodies."
        + " Source evidence only: resolved engine internal calls, prefab callbacks, UnityEvent listeners,"
        + " coroutine completion and allocation cleanup remain unverified. Dirty returns remain pending.";

    private readonly NativeRuntime _api;
    private readonly ISeekChartNativeProfile _chart;
    private readonly ExactHookBroker.Binding? _coroutineStart;
    private NativeFirstInstall.PlaybackMembership? _unityMembership;
    private readonly int _thread = Environment.CurrentManagedThreadId;
    private readonly IntPtr _module;
    private readonly string _path;
    private readonly IReadOnlyDictionary<int, Body> _bodies;
    internal NativeFirstInstallImageProfile Image { get; }
    private readonly List<NativeMetadataMethod> _methods = new();
    private readonly List<NativeExactReadField> _fields = new();
    private const int StockCoroutineStartRva = 0x153d380, StockCoroutineStartLength = 272;
    private const string StockCoroutineStartHash = "e24c0c93ed499166a8e93f9b8cd76b70eb1f7a3f1ad5d9c7f738ba93a3c19be4";
    private const string UpdatedCoroutineStartHash = "f312a69ac70117e6bcf81b4a7b39b5f04327f1310ff2893f7ed007991826c978";
    private int _checking, _faulted;
    public IntPtr ChartClass => _chart.ChartClass;
    public IntPtr ProgressClass => _chart.ProgressClass;
    public IntPtr NoteClass { get; }
    public IntPtr RendererClass { get; }
    public IntPtr PoolClass { get; }
    public IntPtr ChildClass { get; }
    public IntPtr AppearMethod { get; }
    public IntPtr DisappearMethod { get; }
    internal IntPtr SendRendererEventMethod { get; }
    internal IntPtr ChildReturnMethod { get; }
    internal IntPtr PoolBorrowMethod { get; }
    internal IntPtr Module => _module;

    internal int? StockListenerRva(string method) => method switch
    {
        "StartEvents" => 0x38a460,
        "SetDirty" => _bodies.Values.Single(body => body.Name == "EasyPoolChild.SetDirty").Rva,
        "Play" => TweenOperationProfile.Get(NativeTweenOperation.Play).Rva,
        "ReturnToPool" => ExactHookBroker.RendererChildReturnSite(Image).Rva,
        _ => null
    };

    internal static void VerifyStockCoroutineStart(ExactHookBroker.Binding binding, IntPtr module, NativeFirstInstallImageProfile image)
        => binding.VerifyOriginalBody(module, IntPtr.Add(module, image.CoroutineStartRva(named: false)), StockCoroutineStartLength,
            image == UpdatedImage ? UpdatedCoroutineStartHash : StockCoroutineStartHash);

    internal NativeSeekRendererProfile(NativeRuntime api, ISeekChartNativeProfile chartProfile,
        ExactHookBroker.Binding? coroutineStart = null)
    {
        ArgumentNullException.ThrowIfNull(api); ArgumentNullException.ThrowIfNull(chartProfile);
        _api = api; _chart = chartProfile; _coroutineStart = coroutineStart;
        if (!OperatingSystem.IsWindows() || IntPtr.Size != 8)
            throw new UnsupportedSignatureException("Renderer source evidence requires the pinned Windows x64 image.");
        _module = GetModuleHandle("GameAssembly.dll");
        if (_module == IntPtr.Zero) throw new UnsupportedSignatureException("The actual renderer image is absent.");
        var path = new StringBuilder(32768);
        var count = GetModuleFileName(_module, path, path.Capacity);
        if (count == 0 || count >= path.Capacity)
            throw new UnsupportedSignatureException("The mapped renderer image path is unavailable.");
        _path = path.ToString();
        using (var file = File.OpenRead(_path))
        using (var hash = SHA256.Create())
            Image = NativeFirstInstallImageProfile.FromHash(Convert.ToHexString(hash.ComputeHash(file)).ToLowerInvariant());
        _bodies = Image == UpdatedImage ? UpdatedBodyProfile : OriginalBodyProfile;
        _chart.VerifyCurrent();
        NoteClass = api.Class("Assembly-CSharp.dll", "InLevel", "NoteInformation");
        RendererClass = api.NestedClass(NoteClass, "NoteRenderer");
        PoolClass = api.Class("Assembly-CSharp.dll", "InLevel", "EasyPool");
        ChildClass = api.Class("Assembly-CSharp.dll", "InLevel", "EasyPoolChild");
        var color = api.NestedClass(ChildClass, "ColorTarget");
        var trigger = api.NestedClass(ChildClass, "Trigger");
        var offset = api.NestedClass(ChildClass, "<OffsetTrigger>d__9");
        RequireClass(NoteClass, "InLevel.NoteInformation");
        RequireClass(RendererClass, "InLevel.NoteInformation.NoteRenderer");
        RequireClass(PoolClass, "InLevel.EasyPool");
        RequireClass(ChildClass, "InLevel.EasyPoolChild");
        RequireClass(color, "InLevel.EasyPoolChild.ColorTarget");
        RequireClass(trigger, "InLevel.EasyPoolChild.Trigger");
        RequireClass(offset, "InLevel.EasyPoolChild.<OffsetTrigger>d__9");
        Field(NoteClass, "noteRenderers", "InLevel.NoteInformation.NoteRenderer[]", 0x60);
        Field(NoteClass, "_index", "System.Int32", 0x68);
        Field(RendererClass, "poolIndex", "System.Int32", 0x10);
        Field(RendererClass, "pool", "InLevel.EasyPool", 0x18);
        Field(RendererClass, "poolChild", "InLevel.EasyPoolChild", 0x20);
        Field(RendererClass, "poolChildTransformPlan", "UnityEngine.Transform", 0x28);
        Field(RendererClass, "active", "System.Boolean", 0x30);
        Field(PoolClass, "easyPoolChild", "InLevel.EasyPoolChild", 0x20);
        Field(PoolClass, "poolSize", "System.Int32", 0x28);
        Field(PoolClass, "_childCount", "System.Int32", 0x2c);
        Field(PoolClass, "_childList", "System.Collections.Generic.List<InLevel.EasyPoolChild>", 0x30);
        Field(PoolClass, "_dirtyChildList", "System.Collections.Generic.List<InLevel.EasyPoolChild>", 0x38);
        Field(ChildClass, "targetComponent", "UnityEngine.Component", 0x20);
        Field(ChildClass, "parentPool", "InLevel.EasyPool", 0x28);
        Field(ChildClass, "triggers", "System.Collections.Generic.List<InLevel.EasyPoolChild.Trigger>", 0x30);
        Field(ChildClass, "dirty", "System.Boolean", 0x38);
        Field(ChildClass, "colorTargets", "System.Collections.Generic.List<InLevel.EasyPoolChild.ColorTarget>", 0x40);
        Field(color, "sprite", "UnityEngine.SpriteRenderer", 0x10);
        Field(color, "color", "UnityEngine.Color", 0x18);
        Field(trigger, "events", "UnityEngine.Events.UnityEvent", 0x10);
        Field(trigger, "offset", "System.Single", 0x18);
        Field(offset, "<>1__state", "System.Int32", 0x10);
        Field(offset, "<>2__current", "System.Object", 0x18);
        Field(offset, "<>4__this", "InLevel.EasyPoolChild", 0x20);
        Field(offset, "index", "System.Int32", 0x28);
        AppearMethod = Bind(NoteClass, "Appear", "System.Void", ExactHookBroker.StockRendererAppearRva);
        DisappearMethod = Bind(NoteClass, "Disappear", "System.Void", 0x3fceb0);
        SendRendererEventMethod = Bind(NoteClass, "SendRendererEvent", "System.Void", 0x3fcf70, "System.Int32");
        PoolBorrowMethod = Bind(PoolClass, "GetItem", "InLevel.EasyPoolChild", ExactHookBroker.StockRendererPoolBorrowRva, "UnityEngine.Transform");
        Bind(PoolClass, "ReturnToPool", "System.Void", 0x3e5d20, "InLevel.EasyPoolChild");
        Bind(PoolClass, "Start", "System.Void", 0x3e5f10);
        Bind(PoolClass, "LateUpdate", "System.Void", 0x3e5aa0);
        Bind(ChildClass, "Reset", "System.Void", 0x3f7c00);
        Bind(ChildClass, "StartTrigger", "System.Void", 0x3f7d20, "System.Int32");
        ChildReturnMethod = Bind(ChildClass, "ReturnToPool", "System.Void", ExactHookBroker.StockRendererChildReturnRva);
        Bind(ChildClass, "SetDirty", "System.Void", 0x3f7d10);
        Bind(ChildClass, "OffsetTrigger", "System.Collections.IEnumerator", 0x3f7b80, "System.Int32");
        Bind(offset, "MoveNext", "System.Boolean", 0x403d40);
        var component = api.Class("UnityEngine.CoreModule.dll", "UnityEngine", "Component");
        var transform = api.Class("UnityEngine.CoreModule.dll", "UnityEngine", "Transform");
        var sprite = api.Class("UnityEngine.CoreModule.dll", "UnityEngine", "SpriteRenderer");
        var unityEvent = api.Class("UnityEngine.CoreModule.dll", "UnityEngine.Events", "UnityEvent");
        var mono = api.Class("UnityEngine.CoreModule.dll", "UnityEngine", "MonoBehaviour");
        var unityObject = api.Class("UnityEngine.CoreModule.dll", "UnityEngine", "Object");
        Bind(component, "get_transform", "UnityEngine.Transform", 0x1536440);
        Bind(transform, "set_parent", "System.Void", 0x1561e60, "UnityEngine.Transform");
        Bind(transform, "SetParent", "System.Void", 0x1560d30, "UnityEngine.Transform");
        Bind(transform, "SetParent", "System.Void", 0x1560d80, "UnityEngine.Transform", "System.Boolean");
        Bind(transform, "set_localPosition", "System.Void", 0x1561cd0, "UnityEngine.Vector3");
        Bind(transform, "set_localRotation", "System.Void", 0x1561d70, "UnityEngine.Quaternion");
        Bind(transform, "set_localScale", "System.Void", 0x1561e10, "UnityEngine.Vector3");
        Bind(transform, "get_parent", "UnityEngine.Transform", 0x1560470);
        Bind(transform, "get_localPosition", "UnityEngine.Vector3", 0x1561640);
        Bind(transform, "get_localRotation", "UnityEngine.Quaternion", 0x15616e0);
        Bind(transform, "get_localScale", "UnityEngine.Vector3", 0x1561780);
        Bind(sprite, "set_color", "System.Void", 0x155c010, "UnityEngine.Color");
        Bind(unityEvent, "Invoke", "System.Void", 0x15642e0);
        Bind(mono, "StartCoroutine", "UnityEngine.Coroutine", 0x153d380, "System.Collections.IEnumerator");
        BindStatic(unityObject, "Instantiate", "UnityEngine.Object", 0x153faa0, "UnityEngine.Object", "UnityEngine.Transform", "System.Boolean");
        VerifyCurrent();
    }

    private void RequireClass(IntPtr cls, string name)
    {
        if (_api.InspectMetadataClass(cls).TypeName != name)
            throw new UnsupportedSignatureException("Renderer metadata has another exact class: " + name);
    }
    private void Field(IntPtr cls, string name, string type, int offset)
        => _fields.Add(_api.InspectExactDeclaredReadField(cls, name, type, false, offset));
    private IntPtr Bind(IntPtr cls, string name, string returns, int rva, params string[] parameters)
        => Save(_api.InspectDeclaredMethod(cls, name, parameters, returns, _module), rva, false);
    private IntPtr BindStatic(IntPtr cls, string name, string returns, int rva, params string[] parameters)
        => Save(_api.InspectDeclaredStaticMethod(cls, name, parameters, returns, _module), rva, true);
    private IntPtr Save(NativeMetadataMethod method, int rva, bool isStatic)
    {
        if (!_bodies.TryGetValue(rva, out var expected) || method.Entry?.Rva != expected.Rva
            || method.GenericMethod || method.InflatedMethod || ((method.Flags & 0x10) != 0) != isStatic)
            throw new UnsupportedSignatureException("Renderer method metadata/entry differs: " + method.Name);
        _methods.Add(method);
        return method.MethodInfo;
    }
    public void VerifyCurrent()
    {
        if (Environment.CurrentManagedThreadId != _thread)
            throw new InvalidOperationException("Renderer profile must be verified on its owner thread.");
        if (Volatile.Read(ref _faulted) != 0)
            throw new UnsupportedSignatureException("The renderer source profile has been withdrawn.");
        if (Interlocked.CompareExchange(ref _checking, 1, 0) != 0)
            throw new InvalidOperationException("Renderer source verification cannot reenter.");
        try
        {
            _chart.VerifyCurrent(); VerifyModule();
            foreach (var field in _fields)
                if (_api.InspectExactDeclaredReadField(field.DeclaringClass, field.Name, field.TypeName, false, field.Offset) != field)
                    throw new UnsupportedSignatureException("Renderer field metadata changed: " + field.Name);
            foreach (var expected in _methods)
            {
                var current = (expected.Flags & 0x10) != 0
                    ? _api.InspectDeclaredStaticMethod(expected.DeclaringClass.Class, expected.Name, expected.ParameterTypes.ToArray(), expected.ReturnType, _module)
                    : _api.InspectDeclaredMethod(expected.DeclaringClass.Class, expected.Name, expected.ParameterTypes.ToArray(), expected.ReturnType, _module);
                if (current.MethodInfo != expected.MethodInfo || current.DeclaringClass != expected.DeclaringClass
                    || current.Entry != expected.Entry || current.Flags != expected.Flags
                    || current.ImplementationFlags != expected.ImplementationFlags || current.GenericMethod || current.InflatedMethod)
                    throw new UnsupportedSignatureException("Renderer method metadata changed: " + expected.Name);
            }
            foreach (var (originalRva, body) in _bodies)
            {
                var address = IntPtr.Add(_module, body.Rva);
                if (originalRva == ExactHookBroker.StockRendererPoolBorrowRva
                    && ExactHookBroker.TryVerifyRendererPoolBorrowBody(_module, PoolBorrowMethod, PoolClass, ChildClass, Image))
                    continue;
                if (originalRva == ExactHookBroker.StockRendererChildReturnRva
                    && ExactHookBroker.TryVerifyRendererChildReturnBody(_module, ChildReturnMethod, ChildClass, Image))
                    continue;
                if (originalRva == ExactHookBroker.StockRendererAppearRva
                    && ExactHookBroker.TryVerifyRendererAppearBody(_module, AppearMethod, NoteClass, Image))
                    continue;
                if (originalRva == StockCoroutineStartRva && _coroutineStart is not null)
                {
                    // The actual installed Start observer proves its exact live
                    // patch and reconstructs the entire pre-install body hash.
                    VerifyStockCoroutineStart(_coroutineStart, _module, Image);
                    continue;
                }
                HookTargetValidation.VerifyExecutable(address, _module);
                HookTargetValidation.VerifyReadable(address, (nuint)body.Length);
                var bytes = new byte[body.Length]; Marshal.Copy(address, bytes, 0, bytes.Length);
                var matchesStock = Convert.ToHexString(SHA256.HashData(bytes)).Equals(body.Sha256, StringComparison.OrdinalIgnoreCase);
                if (body.Rva == Image.UnityRva && (_unityMembership is not null || !matchesStock))
                {
                    _unityMembership ??= NativeFirstInstall.RequireReady().RequirePlaybackGroupAdoptionEvidence();
                    _unityMembership.VerifyRendererUnityInvoke(_module, address, bytes, body.Sha256);
                    continue;
                }
                if (!matchesStock)
                    throw new UnsupportedSignatureException("A complete renderer source body changed: " + body.Name);
            }
            VerifyModule(); _chart.VerifyCurrent();
        }
        catch { Interlocked.Exchange(ref _faulted, 1); throw; }
        finally { Volatile.Write(ref _checking, 0); }
    }
    private void VerifyModule()
    {
        if (GetModuleHandle("GameAssembly.dll") != _module || GetModuleHandle(_path) != _module)
            throw new UnsupportedSignatureException("The renderer source module changed or was unloaded.");
    }
    internal sealed record Body(string Name, int Rva, int Length, string Sha256);
    // File-only reproduction: work/seek-target-semantics-astra-20261108/extract-renderer-profile.py.
    // Full next-metadata spans include every image runtime-function instruction.
    // Five anonymous shared helpers use exact PE runtime-function bounds; no
    // generic MethodInfo identity or internal-call target closure is invented.
    internal static IReadOnlyList<Body> Bodies { get; } = Array.AsReadOnly(new Body[]
    {
        new("NoteInformation.Appear", ExactHookBroker.StockRendererAppearRva,
            ExactHookBroker.StockRendererAppearLength, ExactHookBroker.StockRendererAppearSha256),
        new("NoteInformation.Disappear", 0x3fceb0, 192, "ba8e0a2ed2e06049734477c36523af49be3c77a3d6e9ee0d80a566b70b7e40d1"),
        new("NoteInformation.SendRendererEvent", 0x3fcf70, 160, "a801199c38e7975bc74ab9c30815a74b4d7b1d7febf5ce697c17e9d79be71929"),
        new("EasyPool.GetItem", ExactHookBroker.StockRendererPoolBorrowRva,
            ExactHookBroker.StockRendererPoolBorrowLength, ExactHookBroker.StockRendererPoolBorrowSha256),
        new("EasyPool.ReturnToPool", 0x3e5d20, 496, "1426b37df64c476786e627d837d01ef937a4963dfe02859fb05926bd973f39f5"),
        new("EasyPool.Start", 0x3e5f10, 320, "ae556d146e76dff53ac549b1a3697f371dd8231f99e1020d5b45116119fa1850"),
        new("EasyPool.LateUpdate", 0x3e5aa0, 640, "31f075f4ebe00544f2c220108e42ffc3acd95714ddaeba550780f91fcfcc4aff"),
        new("EasyPoolChild.Reset", 0x3f7c00, 224, "78021c382e7119117b8d95e2cea8ab22f5cf24303280e0c3acfee3863afd0125"),
        new("EasyPoolChild.StartTrigger", 0x3f7d20, 288, "20d367bdcc748b34ece1636bfc4b910743cef2b99495c4742c4d441e2ef69847"),
        new("EasyPoolChild.ReturnToPool", ExactHookBroker.StockRendererChildReturnRva,
            ExactHookBroker.StockRendererChildReturnLength, ExactHookBroker.StockRendererChildReturnSha256),
        new("EasyPoolChild.SetDirty", 0x3f7d10, 16, "106b55a152383dc6fe499560c29d8dcd11c085e831951cce148f4629e8428c4c"),
        new("EasyPoolChild.OffsetTrigger", 0x3f7b80, 128, "d71ba48bc603a83b8575a4a9662aff6ae92503aca32a4ef44d5fbb3c8ff07457"),
        new("OffsetTrigger.MoveNext", 0x403d40, 288, "575a9b4a85ca6e289f37606fe431e382e013c6ff1d841c6e34617d6ff7efb2d4"),
        new("Component.get_transform", 0x1536440, 64, "140cdc11d450d35fe4483722d36501b7cc517fbe4f25532967c205125a0de1da"),
        new("Transform.set_parent", 0x1561e60, 192, "d0b316c1dcd93eafd1782b729de3291cfc1f87818e2db75f44c82273156382cb"),
        new("Transform.SetParent(Transform)", 0x1560d30, 80, "6276460d175df8aaeb3f8fd40873154efc32288cdec2ee80f812586a410093b2"),
        new("Transform.SetParent(Transform,Boolean)", 0x1560d80, 96, "bfcbdf4f759720fdc20bd1b1cbe40683ac00a170e56f3484b5a4ed1c63e9d28c"),
        new("Transform.set_localPosition", 0x1561cd0, 80, "2c7935a8b473251506fc074d13e9b7a0de7a5bc73ea4dc9d6e58fa12038ec09b"),
        new("Transform.set_localRotation", 0x1561d70, 80, "bed827a378327de73a02900f09220765f88ce81c0516fe196e0c9e2a6471f166"),
        new("Transform.set_localScale", 0x1561e10, 80, "1210fd239927e170d8217a27c4cb538fd6ea748ab1210243681913274ee32cf3"),
        new("Transform.get_parent", 0x1560470, 64, "2518545c8a00396c913446b0ecb31843d6778cdf31988a80c0e58a4cb81c85fa"),
        new("Transform.get_localPosition", 0x1561640, 80, "612e70f7eec18a576df840931de06002cb68726cb1b57e0361fc2458378ba0c2"),
        new("Transform.get_localRotation", 0x15616e0, 80, "137baac237d0a1753ef7fb200f02cf00b19dfe2984c05029ab36f51d40614605"),
        new("Transform.get_localScale", 0x1561780, 80, "67f3737384dcb03edc6dd36f10e77ac7fd9130187c694af8e73c1b46f45389cb"),
        new("SpriteRenderer.set_color", 0x155c010, 80, "f809f08bd003bfeabd74ab9181ce256b8e202aa1a57263029d4651dc7bd2a780"),
        new("UnityEvent.Invoke", 0x15642e0, 624, "625f2c70ab6f2aee5aef7c8aca789fc925873511c71bb14b683ec9e6e2b4e43c"),
        new("MonoBehaviour.StartCoroutine(IEnumerator)", StockCoroutineStartRva, StockCoroutineStartLength, StockCoroutineStartHash),
        new("Object.Instantiate(Object,Transform,Boolean)", 0x153faa0, 992, "aa3dea004bd80b799a4f41891ee09b63ec3541b60bf81bda575b0e5873b148b8"),
        new("GetItem.InstantiateSharedThunk", 0x5a92c0, 169, "c2e9723939d4b39ed8e1bf1d22bfd589bd64a671bd547f07a480b012ffbbda74"),
        new("List.ReferenceAdd", 0x33b0, 97, "a89c2219156971b73bd518871bd60d364dbb1db88ee05808942015db34addbb6"),
        new("List.ReferenceGetItem", 0x9a40b0, 70, "336f92376243f021da75b7c0e64ffe6f56d998f777141e0f7af467455dc53ce0"),
        new("List.ReferenceRemoveAt", 0x9dced0, 140, "0655c2661d535ca81a4e59187f102a6f7d9cfcb655e6db1f5efc2a961c051662"),
        new("List.ReferenceAddWithResize", 0x9d73f0, 213, "747508cf69ce0ae7e90041724baebf0dcae60e3759476f458c7e697d035c6477"),
    });
    private static readonly NativeFirstInstallImageProfile UpdatedImage =
        NativeFirstInstallImageProfile.FromHash(NativeFirstInstallImageProfile.Steam27110683);

    private static Body FromObservation(string name, ExactHookBroker.RendererObservationSite site)
        => new(name, site.Rva, site.Length, site.Hash);

    // Named bodies are matched by their complete declarations. Shared helpers
    // are matched by exact incoming calls and verified runtime-function bounds.
    private static readonly Body[] UpdatedBodies =
    {
        FromObservation("NoteInformation.Appear", ExactHookBroker.RendererAppearSite(UpdatedImage)),
        new("NoteInformation.Disappear", 0x3fcfe0, 192, "b7143e53cfba0de3b2f3c4749308172310c208df319f3073ae537ec398d3663c"),
        new("NoteInformation.SendRendererEvent", 0x3fd0a0, 160, "de1942b6222fef8294c7109f1afe9dba8a24b2e11ec3ab4ca7776f9deb918289"),
        FromObservation("EasyPool.GetItem", ExactHookBroker.RendererPoolBorrowSite(UpdatedImage)),
        new("EasyPool.ReturnToPool", 0x3e5e50, 496, "d0b623aa9e3cc2d3e83502b378976fcb9ac1e729ed3a6f3ebe2af63860224f8f"),
        new("EasyPool.Start", 0x3e6040, 320, "f028dca016794b443d41e5560114ce33d5e8ccd584c5a12b2888ab3cedc42c3f"),
        new("EasyPool.LateUpdate", 0x3e5bd0, 640, "4cc192dd00ce5d53142c2a255c068acb977aabab2e76053a5a9e1dff7619162f"),
        new("EasyPoolChild.Reset", 0x3f7d30, 224, "0b2e740cc6f4bff79c298dd5e2f1826c7f08a86b44553b3656439646d9ce32ee"),
        new("EasyPoolChild.StartTrigger", 0x3f7e50, 288, "0066cbc701b9ea7317be202b8fd3b5457d609bdaf9bcab99e6d88de12203b093"),
        FromObservation("EasyPoolChild.ReturnToPool", ExactHookBroker.RendererChildReturnSite(UpdatedImage)),
        new("EasyPoolChild.SetDirty", 0x3f7e40, 16, "106b55a152383dc6fe499560c29d8dcd11c085e831951cce148f4629e8428c4c"),
        new("EasyPoolChild.OffsetTrigger", 0x3f7cb0, 128, "8c288e1b89dec54baa477d7bae56dad674bc07645212cae69bf4658e8b562600"),
        new("OffsetTrigger.MoveNext", 0x403e70, 288, "c20e80db64a6e49889ea8282b3e26173926943564d6e08a20cf5776e365859be"),
        new("Component.get_transform", 0x1536570, 64, "c302197a7f52ee831171edd417c538d11be4dace0b4bc9e1c48974a7fa3a305d"),
        new("Transform.set_parent", 0x1561f90, 192, "741ad924acb6eb5e36f2c5b0ad82f063a673eef627b207bc53473ab782c4fe1c"),
        new("Transform.SetParent(Transform)", 0x1560e60, 80, "0fcd4331e5c1b16f569cde194047825f772fb1c2e34cdcdf33aca7be1bf89aa0"),
        new("Transform.SetParent(Transform,Boolean)", 0x1560eb0, 96, "cfcb1ebd56a549417f8aceafae093279ab6dc297c592f61767814b8acedc178b"),
        new("Transform.set_localPosition", 0x1561e00, 80, "4c533671ba6a14e3b81b7302e3355d321a7e60dc7bedfdf01e720903d50ffc66"),
        new("Transform.set_localRotation", 0x1561ea0, 80, "3bcdf5e676154b37ca3160d396daa14ae35a528c96437d72fd9b064e5ce8b75d"),
        new("Transform.set_localScale", 0x1561f40, 80, "5f5662cea3687371121d8c855d0c95b01ef9c2df34534bf85297fb4b8a1d1df8"),
        new("Transform.get_parent", 0x15605a0, 64, "09e49aaeb95b191f10de03d5017dc885e3d2982e652f02e73a55f7272837ea25"),
        new("Transform.get_localPosition", 0x1561770, 80, "7ec53d0e01d3b2c7c367ded04eb0cb12578391971e8c14d282532fbd307598a8"),
        new("Transform.get_localRotation", 0x1561810, 80, "8714ec0c0b8b317d0a4bee964618ecc953452df21d878417965a304f878b52ba"),
        new("Transform.get_localScale", 0x15618b0, 80, "c9620180c260fda0ed552e3811dadef5a0c0c39342d228cc9facfa3cdbea1c91"),
        new("SpriteRenderer.set_color", 0x155c140, 80, "e8a160cd689d8aa4da4776a785cec39bfeb8fc9801c5a1a7816bd26f53967336"),
        new("UnityEvent.Invoke", 0x1564410, 624, "705def8f92af978c93b2a6782f7ba347354de2b44ea8543809d87d7db828252a"),
        new("MonoBehaviour.StartCoroutine(IEnumerator)", UpdatedImage.CoroutineStartRva(named: false), StockCoroutineStartLength, UpdatedCoroutineStartHash),
        new("Object.Instantiate(Object,Transform,Boolean)", 0x153fbd0, 992, "b08c17b6c1d6c14dd20b775f3cf68ebc4a1333d945a9e8d77dc7d0b6cb1933bb"),
        new("GetItem.InstantiateSharedThunk", 0x5a93f0, 169, "23d3b1323bd4f5b16dc0ab790538b73bbb42a0d4bddb4347da070b214c07543a"),
        new("List.ReferenceAdd", 0x33b0, 97, "e7cf700812ae6470da155141533d83c4ff11b97953a263fcd6b6af64c87802c0"),
        new("List.ReferenceGetItem", 0x9a41e0, 70, "42a39bc84e217887d7976c3369d6012a6e02e9047ca90c4d4a4e286b3b5a1370"),
        new("List.ReferenceRemoveAt", 0x9dd000, 140, "ccad98fd57b5de7906e501850de176268349ca69c4d87d11a051a3cc9068f01c"),
        new("List.ReferenceAddWithResize", 0x9d7520, 213, "8fa9c1edad0069d0b9d06e9a940c38255c9f6d8b938ac22a43e5aa1d2ed99126"),
    };

    private static readonly IReadOnlyDictionary<int, Body> OriginalBodyProfile = Bodies.ToDictionary(body => body.Rva);
    private static readonly IReadOnlyDictionary<int, Body> UpdatedBodyProfile = Bodies.ToDictionary(body => body.Rva,
        body => UpdatedBodies.Single(updated => updated.Name == body.Name));

    [DllImport("kernel32", CharSet = CharSet.Unicode)] private static extern IntPtr GetModuleHandle(string name);
    [DllImport("kernel32", CharSet = CharSet.Unicode)] private static extern uint GetModuleFileName(IntPtr module, StringBuilder path, int size);
}
