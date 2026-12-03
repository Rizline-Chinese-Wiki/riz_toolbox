using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace RizToolbox.Runtime.Hooks;

internal readonly record struct NativeRendererTriggerCallers(IntPtr ChildInvoke, IntPtr StartEventsInline, IntPtr ChildOffsetDispatch = default);

internal sealed partial class NativeFirstInstall
{
    internal NativeRendererTriggerCallers ReadRendererTriggerCallers(IntPtr module)
    {
        RequireKnown();
        if (module != Module || GetModuleHandle("GameAssembly.dll") != Module)
            throw new UnsupportedSignatureException("Renderer trigger observation lost its fixed game module.");
        return VerifyRendererTriggerCallers(module, UnityTarget);
    }

    internal static NativeRendererTriggerCallers VerifyRendererTriggerCallers(IntPtr module, IntPtr unityInvoke)
    {
        if (unityInvoke != IntPtr.Add(module, 0x15642e0))
            throw new UnsupportedSignatureException("Renderer trigger observation does not own the fixed UnityEvent.Invoke target.");
        // StartTrigger's coroutine branch also reaches its direct Invoke.
        // StartEvents' true delayed branch skips its direct Invoke.
        var child = Verify(0x3f7d20, 0x3f7e40, 0x3f7e27, "20d367bdcc748b34ece1636bfc4b910743cef2b99495c4742c4d441e2ef69847");
        var inline = Verify(0x38a460, 0x38a6e0, 0x38a68e, "4ade395caa0b2f98cc975a2a0ab505d1ffc2bfc843b54577f9680ab170470992");
        var startOffset = IntPtr.Add(module, 0x3f7df6);
        if (!RelativeBranch(startOffset, 0xe8, IntPtr.Add(module, 0x153d380)))
            throw new UnsupportedSignatureException("The renderer offset call no longer reaches the fixed coroutine start.");
        return new(child, inline, IntPtr.Add(startOffset, 5));

        IntPtr Verify(int begin, int end, int call, string hash)
        {
            var address = IntPtr.Add(module, begin);
            var bytes = new byte[end - begin];
            HookTargetValidation.VerifyExecutable(address, module);
            HookTargetValidation.VerifyExecutable(IntPtr.Add(module, end - 1), module);
            HookTargetValidation.VerifyReadable(address, (nuint)bytes.Length);
            Marshal.Copy(address, bytes, 0, bytes.Length);
            if (!SHA256.HashData(bytes).AsSpan().SequenceEqual(Convert.FromHexString(hash))
                || !RelativeBranch(IntPtr.Add(module, call), 0xe8, unityInvoke))
                throw new UnsupportedSignatureException("A fixed renderer trigger call or its containing original body has changed.");
            return IntPtr.Add(module, call + 5);
        }
    }
}
