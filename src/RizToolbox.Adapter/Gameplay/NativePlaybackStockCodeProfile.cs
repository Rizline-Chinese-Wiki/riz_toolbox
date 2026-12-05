using Body = RizToolbox.Runtime.Hooks.PlaybackStockBody;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using RizToolbox.Runtime;
using RizToolbox.Runtime.Hooks;

namespace RizToolbox.Adapter.Gameplay;

/// <summary>Fixed original bodies for the stock source lane. Metadata and code checks establish
/// offline evidence only. They cannot grant first-install admission or complete engine-writer coverage.</summary>
internal sealed partial class NativePlaybackStockCodeProfile
{
    internal const string Fingerprint = "853d6530d694079cf1cd596b3362c5bcb647da211541a008d7463999bc5b1b79";
    internal const int AudioDspGetterRva = 0x15115d0;

    // One row per physical entry. Both pitch declarations use the SetPitch row.
    internal static IReadOnlyList<Body> HookBodies => PlaybackStockBodies.Steam25977441;
    internal static IReadOnlyList<Body> ReadOnlyBodies { get; } = Array.AsReadOnly(new[]
    {
        PlaybackStockBodies.OriginalProgressUpdate,
        new Body("DspTimeService.get_DspTime", 0x3f7840, 832, "3f27ef0fe981fdef4f2d86c862f09587e441a5792ecb618288f672693f027bba"),
        new Body("AudioSettings.get_dspTime", AudioDspGetterRva, 48, "8566a8569dcc440d91e2064ac7cd98e1219988c926d2f5f7f4a90d7d43ae0861"),
        new Body("AudioSource.GetPitch/get_pitch", 0x1511600, 64, "0c82b98521d9fad4823565b75f0100d41d9ffde7eca873ce12fad20e2f73a53e"),
        new Body("AudioSource.get_time", 0x15119a0, 64, "a4ba853a9fe464869e67896cfd49b8ccbf23a262a3fdec6c7810a516b822093a"),
        new Body("AudioSource.get_clip", 0x15118a0, 64, "5b215a8b1e39d153ee72cbe0e9972398f7f44972c7d0b141e231387f0cedff04")
    });

    private readonly IntPtr _module;
    private readonly string _path;
    private readonly string _fingerprint;
    private readonly IReadOnlyList<Body> _hookBodies, _readOnlyBodies;
    private PlaybackSourceGroupLease? _group;
    private NativeRuntime.NativePlaybackStockTargets? _targets;
    private int _faulted;

    internal NativePlaybackStockCodeProfile(IntPtr module, PlaybackSourceGroupLease? group = null,
        NativeRuntime.NativePlaybackStockTargets? targets = null, NativePlaybackFilePreparation.PreparedFiles? preparedFiles = null)
    {
        if (!OperatingSystem.IsWindows() || IntPtr.Size != 8 || module == IntPtr.Zero)
            throw new UnsupportedSignatureException("Stock playback code requires a mapped Windows x64 image.");
        _module = module;
        var path = new StringBuilder(32768);
        var count = GetModuleFileName(module, path, path.Capacity);
        if (count == 0 || count >= path.Capacity)
            throw new UnsupportedSignatureException("The mapped stock playback image path is unavailable.");
        _path = path.ToString();
        if (preparedFiles is not null)
        {
            _fingerprint = preparedFiles.StockSha256;
            preparedFiles.VerifyStockImage(_path, _fingerprint);
        }
        else
        {
            using var file = File.OpenRead(_path);
            using var sha = SHA256.Create();
            _fingerprint = Convert.ToHexString(sha.ComputeHash(file)).ToLowerInvariant();
        }
        (_hookBodies, _readOnlyBodies) = _fingerprint switch
        {
            Fingerprint => (HookBodies, ReadOnlyBodies),
            NativeFirstInstallImageProfile.Steam27110683 => (Steam27110683HookBodies, Steam27110683ReadOnlyBodies),
            _ => throw new UnsupportedSignatureException("The stock playback image differs from the pinned fixed evidence.")
        };
        if ((group is null) != (targets is null) || targets is not null && targets.Module != module)
            throw new UnsupportedSignatureException("A source group profile requires its exact resolved stock target receipt.");
        if (group is null) VerifyCurrent();
        else AttachSourceGroup(group, targets!);
    }

    /// <summary>Only the actual joint installation lease can account for all twenty stock physical members.
    /// Caller spans, copied member records and alias arrays are not accepted.</summary>
    internal void AttachSourceGroup(PlaybackSourceGroupLease group, NativeRuntime.NativePlaybackStockTargets targets,
        bool requireFreshSourceProtocol = false)
        => AttachSourceGroup(group, targets, requireFreshSourceProtocol, clock: null, methodInfo: IntPtr.Zero);

    internal void AttachSourceGroup(PlaybackSourceGroupLease group, NativeRuntime.NativePlaybackStockTargets targets,
        GameplayClockCodeProfile clock, IntPtr methodInfo)
        => AttachSourceGroup(group, targets, requireFreshSourceProtocol: true, clock, methodInfo);

    private void AttachSourceGroup(PlaybackSourceGroupLease group, NativeRuntime.NativePlaybackStockTargets targets,
        bool requireFreshSourceProtocol, GameplayClockCodeProfile? clock, IntPtr methodInfo)
    {
        ArgumentNullException.ThrowIfNull(group); ArgumentNullException.ThrowIfNull(targets);
        if (_group is not null || targets.Module != _module || targets.ImageSha256 != _fingerprint || Volatile.Read(ref _faulted) != 0)
            throw new InvalidOperationException("A stock code profile accepts one matching current source group.");
        try
        {
            VerifyModule();
            if (clock is null) VerifyAttachedBodies(group, targets, requireFreshSourceProtocol);
            else clock.AttachStockGetTimeHook(group, methodInfo, this, targets);
            _targets = targets; _group = group;
        }
        catch { Interlocked.Exchange(ref _faulted, 1); throw; }
    }

    internal void VerifyCurrent()
    {
        if (Volatile.Read(ref _faulted) != 0)
            throw new UnsupportedSignatureException("The stock playback code profile has been withdrawn.");
        try
        {
            VerifyModule();
            if (_group is { } group) VerifyAttachedBodies(group, _targets!);
            else VerifyPinnedBodies(_hookBodies.Concat(_readOnlyBodies));
        }
        catch { Interlocked.Exchange(ref _faulted, 1); throw; }
    }

    internal void VerifyAttachedGroup(PlaybackSourceGroupLease expectedGroup, GameplayClockCodeProfile? clock = null)
    {
        if (_group is null || !ReferenceEquals(_group, expectedGroup))
            throw new UnsupportedSignatureException("The stock code profile is not attached to this playback group.");
        if (clock is null) { VerifyCurrent(); return; }

        // Both profiles read fixed code only. Finish the joint exit audit before
        // the router can drain completions, sample a clock or transfer ownership.
        using var verification = expectedGroup.BeginSourceVerification();
        if (Volatile.Read(ref _faulted) != 0)
            throw new UnsupportedSignatureException("The stock playback code profile has been withdrawn.");
        try
        {
            VerifyModule();
            VerifyAttachedBodies(verification, _targets!, requireFreshSourceProtocol: false);
        }
        catch { Interlocked.Exchange(ref _faulted, 1); throw; }
        clock.VerifyAttachedConsumers(verification);
    }

    internal void VerifyReadOnlyBodies(PlaybackSourceGroupLease group, NativeRuntime.NativePlaybackStockTargets targets)
    {
        if (Volatile.Read(ref _faulted) != 0 || !ReferenceEquals(_group, group) || !ReferenceEquals(_targets, targets))
            throw new UnsupportedSignatureException("The retained stock reader profile has been withdrawn or identifies another group.");
        try
        {
            VerifyModule();
            VerifyPinnedBodies(_readOnlyBodies);
        }
        catch { Interlocked.Exchange(ref _faulted, 1); throw; }
    }

    private void VerifyModule()
    {
        if (GetModuleHandle(_path) != _module)
            throw new UnsupportedSignatureException("The mapped stock playback module changed or was unloaded.");
    }

    private void VerifyAttachedBodies(PlaybackSourceGroupLease group, NativeRuntime.NativePlaybackStockTargets targets,
        bool requireFreshSourceProtocol = false)
    {
        using var verification = group.BeginSourceVerification();
        VerifyAttachedBodies(verification, targets, requireFreshSourceProtocol);
    }

    internal void VerifyAttachedBodies(ExactHookBroker.PlaybackSourceInstallGroup.SourceVerificationScope verification,
        NativeRuntime.NativePlaybackStockTargets targets, bool requireFreshSourceProtocol)
    {
        var bodies = _hookBodies.Select(body => (Address: IntPtr.Add(_module, body.Rva), Hash: body.Sha256, body.Length)).ToArray();
        if (!verification.MatchesStockOriginalBodies(targets, bodies))
            throw new UnsupportedSignatureException("A source group original body differs from the fixed stock profile.");
        VerifyPinnedBodies(_readOnlyBodies);
        if (requireFreshSourceProtocol) verification.RequireStockProtocol(targets);
    }

    private void VerifyPinnedBodies(IEnumerable<Body> bodies)
    {
        foreach (var body in bodies)
        {
            var address = IntPtr.Add(_module, body.Rva);
            if (ExactHookBroker.TryVerifyLocalProgressUpdateBody(_module, address, body.Length, body.Sha256)
                || ExactHookBroker.TryVerifyDormantProgressPlayBody(_module, address, body.Length, body.Sha256)) continue;
            HookTargetValidation.VerifyExecutable(address, _module);
            HookTargetValidation.VerifyReadable(address, (nuint)body.Length);
            var bytes = new byte[body.Length]; Marshal.Copy(address, bytes, 0, bytes.Length);
            if (!Convert.ToHexString(SHA256.HashData(bytes)).Equals(body.Sha256, StringComparison.OrdinalIgnoreCase))
                throw new UnsupportedSignatureException("A stock playback source/reader body changed: " + body.Name);
        }
    }

    [DllImport("kernel32", CharSet = CharSet.Unicode)] private static extern IntPtr GetModuleHandle(string name);
    [DllImport("kernel32", CharSet = CharSet.Unicode)] private static extern uint GetModuleFileName(IntPtr module, StringBuilder path, int size);
}
