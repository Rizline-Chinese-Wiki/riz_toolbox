using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using RizToolbox.Runtime;
using RizToolbox.Runtime.Hooks;

namespace RizToolbox.Adapter.Gameplay;

/// <summary>Optional provider path for a concrete broker-owned hook lease. A provider's generic
/// capability probe or source description cannot replace this private current code receipt.</summary>
internal interface INativePlaybackGetTimeHookProvider
{
    NativePlaybackGetTimeHookLease? CaptureGetTimeHook();
}

/// <summary>Code evidence for the pinned image, independent of metadata/root admission.
/// A mapped image can be checked without invoking any of its methods. Only a broker lease
/// can account for a changed GetTime head. A registered LOCAL Update owner
/// accounts for its exact branch, and each complete original remains pinned.</summary>
internal sealed partial class GameplayClockCodeProfile
{
    internal const int GetTimeRva = 0x3fbb10;
    private readonly IntPtr _module;
    private readonly string _modulePath;
    private readonly GameplayClockCodeProfile _registered;
    private readonly int _thread = Environment.CurrentManagedThreadId;
    private NativePlaybackGetTimeHookLease? _getTimeHook;
    private IntPtr _methodInfo;
    private readonly PristineEvidence _calls;
    private readonly (string Producer, ClockBody Body)[] _bodies;
    private ClockBody GetTimeBody => _bodies[^1].Body;
    internal int UpdateRva => _calls.Update.Rva;
    internal int RealToChartRva => _calls.RealToChart.Rva;
    internal int ChartToRealRva => _calls.ChartToReal.Rva;
    internal int ChartDelayRva => _calls.ChartDelay.Rva;
    internal int GetTimeEntryRva => GetTimeBody.Rva;
    internal int ProgressUpdateReturnRva => _calls.GetTimeCallRva + 5;
    internal string ImageSha256 { get; }

    // The original control lane includes the aligned padding already covered
    // by its broker leases. The updated build uses the observed unwind/RET extents.
    private static readonly (string Producer, ClockBody Body)[] OriginalControlBodies =
    {
        ("InLevel.ProgressControl.Update", new(0x400fe0, 1728, "850dc15418ec4e14c8981d2b56569c6399915fdf0d74a3f557e16f7bd33866c9")),
        ("InLevel.ProgressControl.RealTimeToChartTime", new(0x400c80, 624, "198a612876421ca443fd64d8248f196f731b81764dcbbcd3dbc48021331b8d2c")),
        ("InLevel.ProgressControl.ChartTimeToRealTime", new(0x400400, 624, "0a9e0327261de3d598c27d21a77f72adfbc5e9d587644b506a198008124efef2")),
        ("InLevel.Chart.get_ChartDelay", new(0x3e5670, 32, "917d0db5fe3e213e43ba17fda6356f3da6d6db1ab08f42bd6d8bee9ae6126934")),
        ("Pigeon.MUGToolkit.Core.MUGMusicPlayer.GetTime", new(GetTimeRva, 640, "32ee6e9d92f72b234c4003acda0a03336795a3719cd0b7f83debdd0ff58399bc"))
    };

    internal GameplayClockCodeProfile(IntPtr module, NativePlaybackGetTimeHookLease? lease = null, IntPtr methodInfo = default,
        NativePlaybackFilePreparation.PreparedFiles? preparedFiles = null)
        : this(module, preparedFiles)
    {
        if (lease is null) VerifyCurrent();
        else AttachGetTimeHook(lease, methodInfo);
    }

    internal static GameplayClockCodeProfile ForMetadata(IntPtr module, NativePlaybackFilePreparation.PreparedFiles? preparedFiles)
        => new(module, preparedFiles);

    private GameplayClockCodeProfile(IntPtr module, NativePlaybackFilePreparation.PreparedFiles? preparedFiles)
    {
        _modulePath = ReadModulePath(module);
        _module = module;
        _registered = this;
        ImageSha256 = preparedFiles?.StockSha256 ?? ReadImageFingerprint(_modulePath);
        preparedFiles?.VerifyStockImage(_modulePath, ImageSha256);
        (_calls, _bodies) = ImageSha256 switch
        {
            GameplayClockNativeProfile.Fingerprint => (Steam25977441, OriginalControlBodies),
            Steam27110683Fingerprint => (Steam27110683, GetUpdatedControlBodies()),
            _ => throw new UnsupportedSignatureException("The mapped clock image fingerprint differs from the pinned consumer evidence.")
        };
    }

    private static (string Producer, ClockBody Body)[] GetUpdatedControlBodies() => new (string, ClockBody)[]
    {
        ("InLevel.ProgressControl.Update", Steam27110683.Update),
        ("InLevel.ProgressControl.RealTimeToChartTime", Steam27110683.RealToChart),
        ("InLevel.ProgressControl.ChartTimeToRealTime", Steam27110683.ChartToReal),
        ("InLevel.Chart.get_ChartDelay", Steam27110683.ChartDelay),
        ("Pigeon.MUGToolkit.Core.MUGMusicPlayer.GetTime", Steam27110683.GetTime)
    };

    internal void AttachGetTimeHook(NativePlaybackGetTimeHookLease lease, IntPtr methodInfo)
    {
        ArgumentNullException.ThrowIfNull(lease);
        if (methodInfo == IntPtr.Zero || _getTimeHook is not null)
            throw new InvalidOperationException("The code profile needs one exact metadata identity and one once-only GetTime hook lease.");
        VerifyModule();
        // Let the broker observe image changes before a local body check can throw.
        // Restoring changed bytes must not revive an already faulted hook owner.
        VerifyHookBody(lease, methodInfo);
        VerifyReadOnlyBodies();
        VerifyHookBody(lease, methodInfo);
        _methodInfo = methodInfo; _getTimeHook = lease;
    }

    internal void AttachStockGetTimeHook(PlaybackSourceGroupLease group, IntPtr methodInfo,
        NativePlaybackStockCodeProfile stock, NativeRuntime.NativePlaybackStockTargets targets)
    {
        if (!ReferenceEquals(_registered, this) || _thread != Environment.CurrentManagedThreadId
            || methodInfo == IntPtr.Zero || _getTimeHook is not null)
            throw new InvalidOperationException("The clock code profile needs its owner thread and one exact GetTime attachment.");

        var lease = group.GetTimeLease;
        using (var verification = group.BeginSourceVerification())
        {
            VerifyStockConsumers(verification, lease, methodInfo);
            stock.VerifyAttachedBodies(verification, targets, requireFreshSourceProtocol: true);
        }

        // The exit audit must succeed before publishing either profile.
        _methodInfo = methodInfo;
        _getTimeHook = lease;
    }

    internal void VerifyAttachedConsumers(ExactHookBroker.PlaybackSourceInstallGroup.SourceVerificationScope verification)
    {
        if (!ReferenceEquals(_registered, this) || _thread != Environment.CurrentManagedThreadId || _getTimeHook is null)
            throw new UnsupportedSignatureException("A joint profile audit needs the attached Clock on its registered thread.");
        VerifyStockConsumers(verification, _getTimeHook, _methodInfo);
    }

    private void VerifyStockConsumers(ExactHookBroker.PlaybackSourceInstallGroup.SourceVerificationScope verification,
        NativePlaybackGetTimeHookLease lease, IntPtr methodInfo)
    {
        var getTime = GetTimeBody;
        void VerifyGetTime()
        {
            if (!verification.MatchesGetTimeOriginalBody(lease, _module, IntPtr.Add(_module, getTime.Rva),
                    methodInfo, getTime.Sha256, getTime.Length))
                throw new UnsupportedSignatureException("The broker's complete original GetTime body differs from the pinned unit profile.");
        }
        VerifyGetTime();
        VerifyReadOnlyBodies();
        VerifyGetTime();
    }

    internal void VerifyCurrent()
    {
        VerifyModule();
        if (_getTimeHook is { } hook) VerifyHookBody(hook, _methodInfo);
        VerifyReadOnlyBodies();
        if (_getTimeHook is { } lease) VerifyHookBody(lease, _methodInfo);
        else VerifyBody(_bodies[^1].Producer, GetTimeBody);
    }

    // Startup/Attach and explicit VerifyCurrent retain the complete fixed-body
    // audit. A Standard read checks this installed consumer registration and
    // its actual native GetTime channel, without re-hashing unrelated code.
    internal void VerifyOperation()
    {
        if (!ReferenceEquals(_registered, this) || _thread != Environment.CurrentManagedThreadId)
            throw new UnsupportedSignatureException("The clock consumer profile belongs to its actual registered owner thread.");
        if (_getTimeHook is null)
        {
            // Without a registered native channel, the fixed body audit remains
            // the only authority for this standalone consumer.
            VerifyCurrent();
            return;
        }
        VerifyModule();
        if (_getTimeHook is { } hook)
            hook.VerifyOperationCurrent(_module, IntPtr.Add(_module, GetTimeEntryRva), _methodInfo);
        foreach (var (_, body) in _bodies)
            HookTargetValidation.VerifyExecutable(IntPtr.Add(_module, body.Rva), _module);
        VerifyModule();
    }

    // A consumer must retain the same concrete broker lease attached at
    // installation. Equal module/MethodInfo scalars and a copied lease do not
    // establish ownership of this running channel.
    internal void VerifyOperation(NativePlaybackGetTimeHookLease expectedHook)
    {
        ArgumentNullException.ThrowIfNull(expectedHook);
        if (!ReferenceEquals(_registered, this) || _thread != Environment.CurrentManagedThreadId
            || !ReferenceEquals(_getTimeHook, expectedHook))
            throw new UnsupportedSignatureException("The running clock consumer does not own its originally attached GetTime lease.");
        VerifyOperation();
    }
    // Seek's nested chart readers share the already admitted clock. Check the
    // installed GetTime channel on both sides of the fixed consumer bodies.
    internal void VerifySeekChart()
    {
        if (_getTimeHook is not { } hook)
        {
            VerifyCurrent();
            return;
        }
        VerifyOperation(hook);
        VerifyReadOnlyBodies();
        VerifyOperation(hook);
    }

    // GetTime is verified by its retained broker lease. A caller brackets
    // these other fixed body checks with that exact channel's live checks.
    internal void VerifyReadOnlyBodies()
    {
        VerifyModule();
        foreach (var (producer, body) in _bodies)
            if (body.Rva != GetTimeEntryRva) VerifyBody(producer, body);
        PlaybackStockOccurrenceSites.VerifyDirectCall(_module, ProgressUpdateReturnRva, IntPtr.Add(_module, GetTimeEntryRva));
        PlaybackStockOccurrenceSites.VerifyDirectCall(_module, _calls.RealToChartCallRva + 5, IntPtr.Add(_module, RealToChartRva));
    }

    private void VerifyModule() => VerifyMappedModule(_module, _modulePath);

    private static void VerifyMappedModule(IntPtr module, string path)
    {
        if (GetModuleHandle(path) != module)
            throw new UnsupportedSignatureException("The mapped clock code image changed or was unloaded.");
    }

    private static string ReadModulePath(IntPtr module)
    {
        if (!OperatingSystem.IsWindows() || IntPtr.Size != 8 || module == IntPtr.Zero)
            throw new UnsupportedSignatureException("Clock code evidence requires a mapped Windows x64 image.");
        var path = new StringBuilder(32768);
        var count = GetModuleFileName(module, path, path.Capacity);
        if (count == 0 || count >= path.Capacity)
            throw new UnsupportedSignatureException("The mapped clock image path is unavailable.");
        return path.ToString();
    }

    private static string ReadImageFingerprint(string path)
    {
        using var file = File.OpenRead(path);
        using var sha = SHA256.Create();
        return Convert.ToHexString(sha.ComputeHash(file)).ToLowerInvariant();
    }
    private void VerifyHookBody(NativePlaybackGetTimeHookLease lease, IntPtr methodInfo)
    {
        if (!lease.MatchesOriginalBody(_module, IntPtr.Add(_module, GetTimeEntryRva), methodInfo, GetTimeBody.Sha256, GetTimeBody.Length))
            throw new UnsupportedSignatureException("The broker's complete original GetTime body differs from the pinned unit profile.");
    }
    private void VerifyBody(string producer, ClockBody body)
    {
        var address = IntPtr.Add(_module, body.Rva);
        if (ExactHookBroker.TryVerifyLocalProgressUpdateBody(_module, address, body.Length, body.Sha256)) return;
        VerifyBodyBytes(_module, producer, body.Rva, body.Length, body.Sha256);
    }

    private static byte[] VerifyBodyBytes(IntPtr module, string producer, int rva, int length, string sha256)
    {
        var address = IntPtr.Add(module, rva);
        HookTargetValidation.VerifyExecutable(address, module);
        HookTargetValidation.VerifyReadable(address, (nuint)length);
        var bytes = new byte[length];
        Marshal.Copy(address, bytes, 0, bytes.Length);
        if (!Convert.ToHexString(SHA256.HashData(bytes)).Equals(sha256, StringComparison.OrdinalIgnoreCase))
            throw new UnsupportedSignatureException($"The body of clock producer {producer} at RVA 0x{rva:X} differs from the pinned SHA-256 digest.");
        return bytes;
    }
    [DllImport("kernel32", CharSet = CharSet.Unicode)] private static extern IntPtr GetModuleHandle(string name);
    [DllImport("kernel32", CharSet = CharSet.Unicode)] private static extern uint GetModuleFileName(IntPtr module, StringBuilder path, int size);
}
