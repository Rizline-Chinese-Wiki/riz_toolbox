using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using RizToolbox.Sdk;

namespace RizToolbox.Runtime.Hooks;

internal sealed partial class ExactHookBroker
{
    internal const int StockRendererChildReturnRva = 0x3f7ce0, StockRendererChildReturnLength = 48;
    internal const string StockRendererChildReturnSha256 = "b4a6d042e9b8f9437dd33c5c8a96abfb8c34cec230e8646e23e17433648bc43d";
    // SUB RSP,0x28; MOV RAX,[RCX+0x28]. The exact stock whole-body
    // preimage is required before this complete relocated prefix is admitted.
    private static readonly byte[] RendererChildReturnMovedPrefix = { 0x48, 0x83, 0xec, 0x28, 0x48, 0x8b, 0x41, 0x28 };

    internal const int StockRendererPoolBorrowRva = 0x3e57a0, StockRendererPoolBorrowLength = 768;
    internal const string StockRendererPoolBorrowSha256 = "d792371fe7cd6ce7995ac1498abc079a8dbd47f29b9ac9451c84d41eeb056958";
    // MOV [RSP+0x20], RBX; PUSH R14. This complete prefix is specific to the pinned GetItem entry.
    private static readonly byte[] RendererPoolBorrowMovedPrefix = { 0x48, 0x89, 0x5c, 0x24, 0x20, 0x41, 0x56 };

    internal const int StockRendererAppearRva = 0x3fcdc0, StockRendererAppearLength = 240;
    internal const string StockRendererAppearSha256 = "2d81789ec15171d3fe889383dc985f9c9ab23cf828da1e8692394ac2ddfa6334";
    private static readonly byte[] RendererAppearMovedPrefix = { 0x48, 0x89, 0x5c, 0x24, 0x08, 0x48, 0x89, 0x74, 0x24, 0x10 };

    internal sealed partial class Entry
    {
        internal bool RendererObservationCommitNotStarted;
        internal bool RendererAppearObservation;
        internal RendererObservationSite? RendererSite;
    }
    [ThreadStatic] private static Entry? _rendererAppearOriginal;
    [ThreadStatic] private static int _rendererGetItemDepth;
    internal static bool RendererAppearOwnsBorrow(VerifiedHookTarget target)
        => _rendererGetItemDepth == 1 && _rendererAppearOriginal?.Target == target;

    private static bool RendererBodyHashMatches(ReadOnlySpan<byte> bytes, string hash)
        => Convert.ToHexString(SHA256.HashData(bytes)).Equals(hash, StringComparison.OrdinalIgnoreCase);

    internal sealed record RendererObservationSite(string Name, ExactHookAbi Abi, int Rva, int Length, string Hash, int Parameters);
    private static readonly RendererObservationSite ChildReturnSite = new("ReturnToPool", ExactHookAbi.InstanceVoid,
        StockRendererChildReturnRva, StockRendererChildReturnLength, StockRendererChildReturnSha256, 0);
    private static readonly RendererObservationSite PoolBorrowSite = new("GetItem", ExactHookAbi.RendererPoolBorrowReference1,
        StockRendererPoolBorrowRva, StockRendererPoolBorrowLength, StockRendererPoolBorrowSha256, 1);
    private static readonly RendererObservationSite AppearSite = new("Appear", ExactHookAbi.InstanceVoid,
        StockRendererAppearRva, StockRendererAppearLength, StockRendererAppearSha256, 0);
    private static readonly RendererObservationSite UpdatedChildReturnSite = ChildReturnSite with
    {
        Rva = 0x3f7e10, Hash = "6bf3425c88382a49984c24be97946fce488e12cd78bf401fec7a63bf52066d7b"
    };
    private static readonly RendererObservationSite UpdatedPoolBorrowSite = PoolBorrowSite with
    {
        Rva = 0x3e58d0, Hash = "4033ddec050930be6ea87e07c41fa673a413e7c016e73dfdf84c730d03701610"
    };
    private static readonly RendererObservationSite UpdatedAppearSite = AppearSite with
    {
        Rva = 0x3fcef0, Hash = "b092ffb5babadb15cbf0b8fb0d8ab1a98912b3e8f23bcd0a257d194aedd2fbf7"
    };

    internal static RendererObservationSite RendererChildReturnSite(NativeFirstInstallImageProfile? image)
        => image?.ImageSha256 == NativeFirstInstallImageProfile.Steam27110683 ? UpdatedChildReturnSite : ChildReturnSite;
    internal static RendererObservationSite RendererPoolBorrowSite(NativeFirstInstallImageProfile? image)
        => image?.ImageSha256 == NativeFirstInstallImageProfile.Steam27110683 ? UpdatedPoolBorrowSite : PoolBorrowSite;
    internal static RendererObservationSite RendererAppearSite(NativeFirstInstallImageProfile? image)
        => image?.ImageSha256 == NativeFirstInstallImageProfile.Steam27110683 ? UpdatedAppearSite : AppearSite;

    internal static bool TryVerifyRendererChildReturnBody(IntPtr module, IntPtr methodInfo, IntPtr declaringClass, NativeFirstInstallImageProfile? image = null)
        => TryVerifyRendererObservationBody(module, methodInfo, declaringClass, IntPtr.Zero, RendererChildReturnSite(image));

    internal static bool TryVerifyRendererPoolBorrowBody(IntPtr module, IntPtr methodInfo, IntPtr declaringClass, IntPtr childClass, NativeFirstInstallImageProfile? image = null)
        => TryVerifyRendererObservationBody(module, methodInfo, declaringClass, childClass, RendererPoolBorrowSite(image));

    internal static bool TryVerifyRendererAppearBody(IntPtr module, IntPtr methodInfo, IntPtr declaringClass, NativeFirstInstallImageProfile? image = null)
        => TryVerifyRendererObservationBody(module, methodInfo, declaringClass, IntPtr.Zero, RendererAppearSite(image));

    private static bool TryVerifyRendererObservationBody(IntPtr module, IntPtr methodInfo, IntPtr declaringClass,
        IntPtr returnClass, RendererObservationSite site)
    {
        if (module == IntPtr.Zero || methodInfo == IntPtr.Zero || declaringClass == IntPtr.Zero)
            throw new UnsupportedSignatureException("Renderer observation requires its exact image and method identity.");
        var address = IntPtr.Add(module, site.Rva);
        lock (Gate)
        {
            if (!Entries.TryGetValue(address, out var entry) && !ReferenceCodeInstallations.ContainsKey(address))
                return false;
            if (entry is { RendererObservationCommitNotStarted: true })
                return false; // The caller still hashes the complete live, unmodified body.
            if (entry is null || entry.Target.Abi != site.Abi || entry.Target.MethodInfo != methodInfo
                || entry.Target.DeclaringClass != declaringClass || entry.Target.ReturnClass != returnClass
                || !ReferenceCodeInstallations.TryGetValue(address, out var installed)
                || installed is not ReferenceCodeIdentity code || code.Module != module || !code.Owns(entry))
                throw new UnsupportedSignatureException("Renderer observation has no exact committed broker and original body owner.");
            VerifyRendererObservationMetadata(entry.Target, site);
            code.VerifyOriginalBody(site.Length, site.Hash, site.Name);
            return true;
        }
    }

    internal void EnsureRendererChildReturnObservationSite(IntPtr module, VerifiedHookTarget target, NativeFirstInstallImageProfile? image = null)
        => EnsureRendererObservationSite(module, target, RendererChildReturnSite(image));

    internal void EnsureRendererPoolBorrowObservationSite(IntPtr module, VerifiedHookTarget target, NativeFirstInstallImageProfile? image = null)
        => EnsureRendererObservationSite(module, target, RendererPoolBorrowSite(image));

    internal void EnsureRendererAppearObservationSite(IntPtr module, VerifiedHookTarget target, NativeFirstInstallImageProfile? image = null)
        => EnsureRendererObservationSite(module, target, RendererAppearSite(image));

    private void EnsureRendererObservationSite(IntPtr module, VerifiedHookTarget target, RendererObservationSite site)
    {
        _main.VerifyAccess();
        lock (Gate)
        {
            if (_engine is not DobbyDetourEngine engine || target.Abi != site.Abi
                || target.Address != IntPtr.Add(module, site.Rva) || (target.ReturnClass == IntPtr.Zero) != (site.Parameters == 0))
                throw new UnsupportedSignatureException("Renderer observation requires its exact stock entry and real Dobby owner.");
            VerifyRendererObservationMetadata(target, site);
            if (TryVerifyRendererObservationBody(module, target.MethodInfo, target.DeclaringClass, target.ReturnClass, site)) return;
            if (Entries.ContainsKey(target.Address))
                throw new UnsupportedSignatureException("The optional renderer observation preparation did not reach native commit.");
            if (!RendererBodyHashMatches(NativePlaybackExecutableSeal.RangeSeal.Capture(target.Address,
                site.Length, module, true, true).Bytes, site.Hash))
                throw new UnsupportedSignatureException("The original renderer observation body differs from its fixed profile.");

            var entry = new Entry { Target = target, Engine = engine, RendererObservationCommitNotStarted = true,
                RendererSite = site, RendererAppearObservation = site.Name == "Appear" };
            entry.Replacement = site.Parameters == 0
                ? new InstanceVoid((receiver, method) => InvokeVoid(entry, receiver, method))
                : new RendererPoolBorrowReference1((receiver, parent, method) => InvokeRendererPoolBorrow(entry, receiver, parent, method));
            Entries.Add(target.Address, entry);
            try
            {
                var code = ReferenceCodeIdentity.TryCapture(entry, engine, _main, _log)
                    ?? throw new UnsupportedSignatureException("The optional renderer observation has no exact original-code preparation.");
                var originalAddress = engine.Prepare(target, Marshal.GetFunctionPointerForDelegate(entry.Replacement));
                code.VerifyPreparedRendererObservation(originalAddress);
                Delegate original = site.Parameters == 0
                    ? Marshal.GetDelegateForFunctionPointer<InstanceVoid>(originalAddress)
                    : Marshal.GetDelegateForFunctionPointer<RendererPoolBorrowReference1>(originalAddress);
                Volatile.Write(ref entry.Original, original);
                entry.RendererObservationCommitNotStarted = false;
                engine.Commit(target);
                code.Installed(original);
            }
            catch (Exception error)
            {
                Volatile.Write(ref entry.NativeInstallFailure, error.GetType().Name);
                throw;
            }
        }
    }

    private static void VerifyRendererObservationMetadata(VerifiedHookTarget target, RendererObservationSite site)
    {
        HookTargetValidation.VerifyReadable(target.MethodInfo, (nuint)Marshal.SizeOf<HookTargetValidation.MethodInfo2022>());
        var method = Marshal.PtrToStructure<HookTargetValidation.MethodInfo2022>(target.MethodInfo);
        if (method.MethodPointer != target.Address || method.Class != target.DeclaringClass
            || method.Class == IntPtr.Zero || method.ReturnType == IntPtr.Zero || method.ParameterCount != site.Parameters
            || (site.Parameters != 0 && method.Parameters == IntPtr.Zero)
            || (method.Flags & (0x10 | 0x400)) != 0 || (method.Bitfield & 3) != 0)
            throw new UnsupportedSignatureException("The renderer observation no longer has its exact instance metadata.");
        var name = Encoding.ASCII.GetBytes(site.Name + "\0");
        HookTargetValidation.VerifyReadable(method.Name, (nuint)name.Length);
        if (!NativePlaybackExecutableSeal.RangeSeal.Read(method.Name, name.Length).AsSpan().SequenceEqual(name))
            throw new UnsupportedSignatureException("The renderer observation method name differs from its fixed declaration.");
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate IntPtr RendererPoolBorrowReference1(IntPtr pool, IntPtr parent, IntPtr method);

    internal sealed record RendererPoolBorrowProbe(Action<IntPtr, IntPtr> Enter, Action<IntPtr, IntPtr, IntPtr, bool> Exit);

    internal sealed partial class Entry
    {
        internal RendererPoolBorrowProbe? PoolBorrowProbe, SelectedPoolBorrowProbe;
        internal long PoolBorrowInFlight;
    }

    internal sealed class RendererPoolBorrowBinding : IDisposable
    {
        private readonly Entry _entry;
        private readonly RendererPoolBorrowProbe _probe;
        private readonly IMainThreadDispatcher _main;
        internal RendererPoolBorrowBinding(Entry entry, RendererPoolBorrowProbe probe, IMainThreadDispatcher main)
            => (_entry, _probe, _main) = (entry, probe, main);
        internal bool Drained => Interlocked.Read(ref _entry.PoolBorrowInFlight) == 0
            && Volatile.Read(ref _entry.ProbeFault) == 0 && Volatile.Read(ref _entry.NativeInstallFailure) is null;
        public void Dispose()
        {
            _main.VerifyAccess();
            lock (Gate)
            {
                if (ReferenceEquals(_entry.PoolBorrowProbe, _probe)) Volatile.Write(ref _entry.PoolBorrowProbe, null);
                if (ReferenceEquals(_entry.SelectedPoolBorrowProbe, _probe)) Volatile.Write(ref _entry.SelectedPoolBorrowProbe, null);
            }
        }
    }

    internal RendererPoolBorrowBinding BindRendererPoolBorrow(VerifiedHookTarget target, RendererPoolBorrowProbe probe)
        => BindRendererPoolBorrow(target, probe, selectedChild: false);

    internal RendererPoolBorrowBinding BindSelectedRendererPoolBorrow(VerifiedHookTarget target, RendererPoolBorrowProbe probe)
        => BindRendererPoolBorrow(target, probe, selectedChild: true);

    private RendererPoolBorrowBinding BindRendererPoolBorrow(VerifiedHookTarget target, RendererPoolBorrowProbe probe, bool selectedChild)
    {
        _main.VerifyAccess();
        lock (Gate)
        {
            if (!Entries.TryGetValue(target.Address, out var entry) || entry.Target != target
                || target.Abi != ExactHookAbi.RendererPoolBorrowReference1
                || entry.RendererObservationCommitNotStarted || entry.NativeInstallFailure is not null
                || (selectedChild ? entry.PoolBorrowProbe is null || entry.SelectedPoolBorrowProbe is not null : entry.PoolBorrowProbe is not null))
                throw new UnsupportedSignatureException("A renderer borrow probe requires the idle exact broker entry.");
            var binding = new RendererPoolBorrowBinding(entry, probe, _main);
            if (selectedChild) Volatile.Write(ref entry.SelectedPoolBorrowProbe, probe);
            else Volatile.Write(ref entry.PoolBorrowProbe, probe);
            return binding;
        }
    }

    internal static IntPtr InvokeRendererPoolBorrow(Entry entry, IntPtr pool, IntPtr parent, IntPtr method)
    {
        if (Original(entry) is not RendererPoolBorrowReference1 original) return IntPtr.Zero;
        Interlocked.Increment(ref entry.PoolBorrowInFlight);
        ++_rendererGetItemDepth;
        var probe = Volatile.Read(ref entry.PoolBorrowProbe);
        var selected = Volatile.Read(ref entry.SelectedPoolBorrowProbe);
        var returned = false;
        var child = IntPtr.Zero;
        try
        {
            try { probe?.Enter(pool, method); }
            catch { Interlocked.Exchange(ref entry.ProbeFault, 1); }
            try { selected?.Enter(pool, method); }
            catch { Interlocked.Exchange(ref entry.ProbeFault, 1); }
            child = original(pool, parent, method);
            returned = true;
            return child;
        }
        finally
        {
            try
            {
                try { selected?.Exit(pool, parent, child, returned); }
                catch { Interlocked.Exchange(ref entry.ProbeFault, 1); }
                try { probe?.Exit(pool, parent, child, returned); }
                catch { Interlocked.Exchange(ref entry.ProbeFault, 1); }
            }
            finally { --_rendererGetItemDepth; Interlocked.Decrement(ref entry.PoolBorrowInFlight); }
        }
    }

}
