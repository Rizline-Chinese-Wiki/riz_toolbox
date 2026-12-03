using System.Security.Cryptography;
using System.Runtime.InteropServices;
using System.Text;

namespace RizToolbox.Runtime.Hooks;

internal sealed partial class ExactHookBroker
{
    internal const int StockRendererChildReturnRva = 0x3f7ce0, StockRendererChildReturnLength = 48;
    internal const string StockRendererChildReturnSha256 = "b4a6d042e9b8f9437dd33c5c8a96abfb8c34cec230e8646e23e17433648bc43d";
    // SUB RSP,0x28; MOV RAX,[RCX+0x28]. The exact stock whole-body
    // preimage is required before this complete relocated prefix is admitted.
    private static readonly byte[] RendererChildReturnMovedPrefix = { 0x48, 0x83, 0xec, 0x28, 0x48, 0x8b, 0x41, 0x28 };

    internal sealed partial class Entry
    {
        internal bool RendererReturnCommitNotStarted;
    }

    private static bool RendererChildReturnHashMatches(ReadOnlySpan<byte> bytes)
        => Convert.ToHexString(SHA256.HashData(bytes)).Equals(StockRendererChildReturnSha256, StringComparison.OrdinalIgnoreCase);

    internal static bool TryVerifyRendererChildReturnBody(IntPtr module, IntPtr methodInfo, IntPtr declaringClass)
    {
        if (module == IntPtr.Zero || methodInfo == IntPtr.Zero || declaringClass == IntPtr.Zero)
            throw new UnsupportedSignatureException("Renderer return verification requires its exact image and method identity.");
        var address = IntPtr.Add(module, StockRendererChildReturnRva);
        lock (Gate)
        {
            if (!Entries.TryGetValue(address, out var entry) && !ReferenceCodeInstallations.ContainsKey(address))
                return false;
            if (entry is { RendererReturnCommitNotStarted: true })
                return false; // The caller still hashes the complete live, unmodified body.
            if (entry is null || entry.Target.Abi != ExactHookAbi.InstanceVoid || entry.Target.MethodInfo != methodInfo
                || entry.Target.DeclaringClass != declaringClass || entry.Target.ReturnClass != IntPtr.Zero
                || !ReferenceCodeInstallations.TryGetValue(address, out var installed)
                || installed is not ReferenceCodeIdentity code || code.Module != module || !code.Owns(entry))
                throw new UnsupportedSignatureException("Renderer return has no exact committed broker and original body owner.");
            code.VerifyOriginalBody(StockRendererChildReturnLength, StockRendererChildReturnSha256, "EasyPoolChild.ReturnToPool");
            return true;
        }
    }

    internal void EnsureRendererChildReturnObservationSite(IntPtr module, VerifiedHookTarget target)
    {
        _main.VerifyAccess();
        lock (Gate)
        {
            if (_engine is not DobbyDetourEngine engine || target.Abi != ExactHookAbi.InstanceVoid
                || target.Address != IntPtr.Add(module, StockRendererChildReturnRva) || target.ReturnClass != IntPtr.Zero)
                throw new UnsupportedSignatureException("Renderer return requires the exact stock void entry and real Dobby owner.");
            VerifyRendererChildReturnMetadata(target);
            if (TryVerifyRendererChildReturnBody(module, target.MethodInfo, target.DeclaringClass)) return;
            if (Entries.ContainsKey(target.Address))
                throw new UnsupportedSignatureException("The optional renderer return preparation did not reach native commit.");
            if (!RendererChildReturnHashMatches(NativePlaybackExecutableSeal.RangeSeal.Capture(target.Address,
                StockRendererChildReturnLength, module, true, true).Bytes))
                throw new UnsupportedSignatureException("The original EasyPoolChild.ReturnToPool body differs from its fixed profile.");

            var entry = new Entry { Target = target, Engine = engine, RendererReturnCommitNotStarted = true };
            entry.Replacement = new InstanceVoid((receiver, method) => InvokeVoid(entry, receiver, method));
            Entries.Add(target.Address, entry);
            try
            {
                var code = ReferenceCodeIdentity.TryCapture(entry, engine, _main, _log)
                    ?? throw new UnsupportedSignatureException("The optional renderer return has no exact original-code preparation.");
                var originalAddress = engine.Prepare(target, Marshal.GetFunctionPointerForDelegate(entry.Replacement));
                code.VerifyPreparedRendererReturn(originalAddress);
                var original = Marshal.GetDelegateForFunctionPointer<InstanceVoid>(originalAddress);
                Volatile.Write(ref entry.Original, original);
                entry.RendererReturnCommitNotStarted = false;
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

    private static void VerifyRendererChildReturnMetadata(VerifiedHookTarget target)
    {
        HookTargetValidation.VerifyReadable(target.MethodInfo, (nuint)Marshal.SizeOf<HookTargetValidation.MethodInfo2022>());
        var method = Marshal.PtrToStructure<HookTargetValidation.MethodInfo2022>(target.MethodInfo);
        if (method.MethodPointer != target.Address || method.Class != target.DeclaringClass
            || method.Class == IntPtr.Zero || method.ReturnType == IntPtr.Zero || method.ParameterCount != 0
            || (method.Flags & (0x10 | 0x400)) != 0 || (method.Bitfield & 3) != 0)
            throw new UnsupportedSignatureException("The renderer return no longer has its exact instance void metadata.");
        var name = Encoding.ASCII.GetBytes("ReturnToPool\0");
        HookTargetValidation.VerifyReadable(method.Name, (nuint)name.Length);
        if (!NativePlaybackExecutableSeal.RangeSeal.Read(method.Name, name.Length).AsSpan().SequenceEqual(name))
            throw new UnsupportedSignatureException("The renderer return method name differs from its fixed declaration.");
    }
}
