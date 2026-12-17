namespace RizToolbox.Runtime.Hooks;

// The Steam update moved the Unity event, coroutine stop and Single event
// entries by the same displacement. All five Tween entries stayed in place.
// These are facts of two fingerprinted images, never a caller-supplied RVA.
internal sealed class NativeFirstInstallImageProfile
{
    internal const string Steam25977441 = "853d6530d694079cf1cd596b3362c5bcb647da211541a008d7463999bc5b1b79";
    internal const string Steam27110683 = "426a5482c4a6f67055ef0d1e9ef67b246e4334dc8fc776d5071367da5e2307ba";
    internal static readonly NativeFirstInstallImageProfile Original = new(Steam25977441, 0);
    internal static readonly NativeFirstInstallImageProfile Updated = new(Steam27110683, 0x130);

    private NativeFirstInstallImageProfile(string imageSha256, int displacement)
        => (ImageSha256, Displacement) = (imageSha256, displacement);

    internal string ImageSha256 { get; }
    internal int Displacement { get; }
    internal int CoroutineStartRva(bool named) => (named ? 0x153d490 : 0x153d380) + Displacement;
    internal int CoroutineStopRva(CoroutineStopDeclaration declaration) => declaration.Rva + Displacement;
    internal int UnityUnwindRva => 0x1db3fb4;
    internal int UnityRva => 0x15642e0 + Displacement;
    internal int UnityEndRva => 0x156454e + Displacement;
    internal int UnityMidReturnRva => 0x1564420 + Displacement;
    internal int ListPrepareRva => 0x154e1d0 + Displacement;
    internal int DirectListenerRva => 0x154e5b0 + Displacement;
    internal int SingleInvokeRva => 0xbc0ff0 + Displacement;
    internal int SingleMidReturnRva => 0xbc108c + Displacement;
    internal int SingleLoopRva => 0xbc1090 + Displacement;
    internal uint OperationRva(uint index, uint originalRva)
        => index is >= 20 and <= 24 ? originalRva : originalRva + (uint)Displacement;

    internal static NativeFirstInstallImageProfile FromHash(string fingerprint) => fingerprint switch
    {
        Steam25977441 => Original,
        Steam27110683 => Updated,
        _ => throw new UnsupportedSignatureException("The loaded game file differs from the native producer's pinned builds.")
    };
}
