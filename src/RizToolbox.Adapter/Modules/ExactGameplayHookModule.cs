using System.Runtime.InteropServices;
using RizToolbox.Core.Hooks;
using RizToolbox.Runtime;
using RizToolbox.Runtime.Hooks;
using RizToolbox.Sdk;

namespace RizToolbox.Adapter.Modules;

/// <summary>Exact machine-entry observations for explicitly validated Windows game builds.</summary>
internal sealed class ExactGameplayHookModule : IAdapterModule
{
    private readonly NativeRuntime _api; private readonly IMainThreadDispatcher _main; private readonly ILogger _log;
    private readonly AdapterBuildProfile _profile; private readonly HookDispatcher _dispatcher; private readonly string _dobby;
    private ExactHookBroker? _broker;
    private readonly List<string> _declared = new();
    public AdapterModuleManifest Manifest { get; } = new("rizline.exact-hooks", new(1, 0), new[] { HookCapabilityIds.Observe },
        Array.Empty<string>(), Array.Empty<string>(), Array.Empty<AdapterSymbolRequirement>(),
        "Known Windows build. Each subscription verifies its own metadata, RVA and executable image before binding.");
    public double IntervalSeconds => 1;
    internal ExactGameplayHookModule(NativeRuntime api, IMainThreadDispatcher main, ILogger log,
        AdapterBuildProfile profile, HookDispatcher dispatcher, string dobbyPath)
    { _api = api; _main = main; _log = log; _profile = profile; _dispatcher = dispatcher; _dobby = dobbyPath; }
    public ModuleProbe Probe()
    {
        _main.VerifyAccess();
        if (_declared.Count != 0) return ModuleProbe.Available;
        if (!ControllerEventProfile.Matches(_profile))
            return ModuleProbe.Unsupported("UnsupportedBuild: controller observations require a verified Windows x64 image and Unity version.");
        var module = GetModuleHandle("GameAssembly.dll");
        DeclareTargets(() => _broker ??= new ExactHookBroker(_dobby, _main, _log),
            (entry, id) => entry.Resolve(_api, module, id, _api.Class("Assembly-CSharp.dll", "", entry.Type)),
            _api.ExactHookReceiverMatches);
        return ModuleProbe.Available;
    }

    internal void DeclareTargets(Func<ExactHookBroker> broker,
        Func<ControllerEventProfile.Method, string, VerifiedHookTarget> resolve, Func<IntPtr, IntPtr, bool> matches)
    {
        _main.VerifyAccess();
        if (_declared.Count != 0) throw new InvalidOperationException("Hook points already declared.");
        try
        {
            Add(GameHookPoints.Judge, ControllerEventProfile.Judge, "void(instance, enum32, float32, MethodInfo*)",
                (call, kind, delta) => new JudgeHookObservation(call, kind, delta));
            Control(GameHookPoints.Pause, ControllerEventProfile.Pause);
            Control(GameHookPoints.Resume, ControllerEventProfile.Resume);
            Control(GameHookPoints.Retry, ControllerEventProfile.Retry);
            Control(GameHookPoints.Back, ControllerEventProfile.Back);
            Control(GameHookPoints.Skip, ControllerEventProfile.Skip);
        }
        catch { Release(); throw; }

        void Control(HookPoint<ControllerHookObservation> point, ControllerEventProfile.Method entry)
            => Add(point, entry, "void(instance, MethodInfo*)", (call, _, _) => new ControllerHookObservation(call));

        void Add<T>(HookPoint<T> point, ControllerEventProfile.Method entry, string signature, Func<long, int, float, T> snapshot)
        {
            var result = _dispatcher.Declare(point, signature, _profile.GameAssemblySha256,
                $"{entry.Type}.{entry.Name} @ 0x{entry.Rva:X}. Exact metadata and executable RVA checked on first subscription.",
                () =>
                {
                    try
                    {
                        var target = resolve(entry, point.Id);
                        if (target.Abi != entry.Abi || target.Id != point.Id)
                            throw new UnsupportedSignatureException("Resolved hook target differs from the declared point.");
                        var binding = broker().Bind(target, receiver => matches(receiver, target.DeclaringClass),
                            (phase, call, kind, delta) => _dispatcher.Publish(point, phase, snapshot(call, kind, delta)));
                        return OperationResult<HookDispatcher.Source>.Ok(new(binding, binding.Describe));
                    }
                    catch (Exception error) when (error is NotSupportedException or MissingMemberException or TypeLoadException)
                    {
                        return OperationResult<HookDispatcher.Source>.Fail(ErrorCode.UnsupportedSignature,
                            error.Message, HookCapabilityIds.Observe, point.Id);
                    }
                });
            if (!result.Success) throw new UnsupportedSignatureException(result.Error!.Message);
            _declared.Add(point.Id);
        }
    }

    public void Register(ModuleRegistration registration)
        => registration.RegisterScoped<IHookService>(HookCapabilityIds.Observe, context => _dispatcher.ForPlugin(context));
    public ModuleProbe Tick() => _declared.Count != 0 ? ModuleProbe.Available : ModuleProbe.Unsupported("No declared hook points.");
    public void Release()
    {
        foreach (var id in _declared) _dispatcher.Withdraw(id);
        _declared.Clear();
    }
    [DllImport("kernel32", CharSet = CharSet.Unicode)] private static extern IntPtr GetModuleHandle(string name);
}
