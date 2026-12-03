using System.Security.Cryptography;

namespace RizToolbox.Runtime.Hooks;

internal sealed partial class ExactHookBroker
{
    internal static VerifiedHookTarget ResolveStockResultBack(NativeRuntime api, IntPtr module, string imageSha256)
    {
        // The stock entry sets leave, invokes onBack and obtains the scene
        // from the result's metadata before StartNextScene. A LOCAL hook
        // remains the normal entry when its original body is still sealed.
        const int length = 0x420;
        const string hash = "2c1642ffd1b12192e6fa473920120552f69e8c6e3168ed24c3ff5b3b9e04fbc7";
        var target = LocalRunCommandTarget.Resolve(api, module, imageSha256, LocalRunCommand.ResultBack).Target;
        lock (Gate)
        {
            if (Entries.TryGetValue(target.Address, out var entry))
            {
                if (entry.Target.Abi != target.Abi || entry.Target.MethodInfo != target.MethodInfo
                    || entry.Target.DeclaringClass != target.DeclaringClass
                    || !ReferenceCodeInstallations.TryGetValue(target.Address, out var installed)
                    || installed is not ReferenceCodeIdentity code || code.Module != module || !code.Owns(entry))
                    throw new UnsupportedSignatureException("The stock result Back entry has no exact installed broker owner.");
                code.VerifyOriginalBody(length, hash, "LevelOverControl.Back");
            }
            else
            {
                var body = NativePlaybackExecutableSeal.RangeSeal.Capture(target.Address, length, module, image: true, executable: true);
                if (!Convert.ToHexString(SHA256.HashData(body.Bytes)).Equals(hash, StringComparison.OrdinalIgnoreCase))
                    throw new UnsupportedSignatureException("The complete stock result Back body changed.");
                body.Verify();
            }
        }
        return target;
    }
}
