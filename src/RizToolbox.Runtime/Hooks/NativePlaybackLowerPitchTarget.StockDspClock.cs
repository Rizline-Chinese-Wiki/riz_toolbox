using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace RizToolbox.Runtime.Hooks;

internal sealed partial class NativePlaybackLowerPitchTarget
{
    private StockDspClock? _dspClock;

    internal StockDspClock PrepareStockDspClock(NativeRuntime api)
    {
        var stock = _stock ?? throw new UnsupportedSignatureException("A stock DSP getter requires actual stock playback targets.");
        stock.RequireRuntime(api);
        _dspClock ??= new StockDspClock(this, api);
        VerifyStockDspClock(_dspClock);
        return _dspClock;
    }

    internal void VerifyStockDspClock(StockDspClock clock)
    {
        if (!ReferenceEquals(_dspClock, clock))
            throw new UnsupportedSignatureException("The DSP getter does not belong to this playback target family.");
        clock.VerifyCurrent();
    }

    // Read-only receipt for an existing ICall. Invocation and source lifetime
    // remain the responsibility of the rooted playback accessor.
    internal sealed class StockDspClock
    {
        private const uint NativeEntryRva = 0x1d4560;
        private const uint NativeBodyRva = 0xbacd40;
        private readonly NativePlaybackLowerPitchTarget _lower;
        private readonly NativeRuntime _api;
        private readonly List<NativePlaybackExecutableSeal.RangeSeal> _pins = new();
        private readonly NativePlaybackExecutableSeal.RangeSeal _cache;
        private readonly NativePlaybackExecutableSeal.RangeSeal _method;
        internal IntPtr MethodInfo { get; }
        internal IntPtr WrapperAddress { get; }
        internal IntPtr CacheAddress { get; }
        internal IntPtr NativeAddress { get; }

        internal StockDspClock(NativePlaybackLowerPitchTarget lower, NativeRuntime api)
        {
            (_lower, _api) = (lower, api);
            var (body, cacheRva) = lower.WrapperImageSha256 switch
            {
                NativeFirstInstallImageProfile.Steam25977441 => (PlaybackStockBodies.OriginalAudioDspGetter, 0x1fb05a0u),
                NativeFirstInstallImageProfile.Steam27110683 => (PlaybackStockBodies.UpdatedAudioDspGetter, 0x1fb05e0u),
                _ => throw new UnsupportedSignatureException("The game image has no fixed stock DSP getter.")
            };
            var wrapperRva = (uint)body.Rva;
            WrapperAddress = IntPtr.Add(lower.WrapperModule, body.Rva);
            NativeAddress = IntPtr.Add(lower.Module, (int)NativeEntryRva);
            var audio = api.Class("UnityEngine.AudioModule.dll", "UnityEngine", "AudioSettings");
            var declaration = api.InspectDeclaredStaticMethod(audio, "get_dspTime", Array.Empty<string>(), "System.Double", lower.WrapperModule);
            if (declaration.Entry?.Rva != body.Rva || declaration.GenericMethod || declaration.InflatedMethod
                || (declaration.Flags & (0x10 | 0x400)) != 0x10)
                throw new UnsupportedSignatureException("The stock Unity audio DSP getter differs from its pinned static declaration.");
            MethodInfo = declaration.MethodInfo;
            _method = NativePlaybackExecutableSeal.RangeSeal.Capture(MethodInfo,
                Marshal.SizeOf<HookTargetValidation.MethodInfo2022>(), IntPtr.Zero, image: false);

            PinBody(lower._wrapperFile, wrapperRva, body.Length, body.Sha256);
            PinSingleRuntimeFunction(lower._wrapperFile, lower.WrapperModule, wrapperRva, 42, 0x1ce4d30,
                Convert.FromHexString("0104010004420000"), _pins);
            PinName(lower._wrapperFile, 0x1854be8, "UnityEngine.AudioSettings::get_dspTime()\0");
            lower._wrapperFile.RequireZeroFill(cacheRva, IntPtr.Size);
            CacheAddress = IntPtr.Add(lower.WrapperModule, (int)cacheRva);
            _cache = NativePlaybackExecutableSeal.RangeSeal.Capture(CacheAddress, IntPtr.Size, lower.WrapperModule, image: true);
            if ((_cache.StartProtection & 0xff) is not (4 or 8))
                throw new UnsupportedSignatureException("The stock DSP resolver cache is not writable image data.");

            PinRegistrationSlot(0x1935d38, NativeEntryRva);
            PinRegistrationSlot(0x19366a8, 0x1931f70);
            PinName(lower._lowerFile, 0x1931f70, "UnityEngine.AudioSettings::get_dspTime\0");
            PinBody(lower._lowerFile, NativeEntryRva, 12, "0342f4be7d6414dcee961a8e2dc0cce093d834316da259d6c4883cf00af89c5b");
            PinBody(lower._lowerFile, NativeBodyRva, 234, "8ba5933b130825cbf9796a7ff51e0fb6c6c6eee58d0ed483c106b08f831c7481");
            PinSingleRuntimeFunction(lower._lowerFile, lower.Module, NativeBodyRva, 234, 0x1ac852c,
                Convert.FromHexString("0106020006720230"), _pins);
        }

        private void PinRegistrationSlot(uint slot, uint expected)
        {
            var seal = _lower._lowerFile.CaptureCanonical(slot, IntPtr.Size);
            if (!_lower._lowerFile.HasDir64(slot) || seal.StartProtection != 2
                || BitConverter.ToInt64(seal.Bytes) != IntPtr.Add(_lower.Module, (int)expected).ToInt64())
                throw new UnsupportedSignatureException("The stock Unity DSP registration slot differs from its exact native target.");
            _pins.Add(seal);
        }

        private void PinName(PinnedImageFile file, uint rva, string name)
        {
            var text = Encoding.ASCII.GetBytes(name);
            var seal = file.CaptureCanonical(rva, text.Length);
            if (seal.StartProtection != 2 || !seal.Bytes.AsSpan().SequenceEqual(text))
                throw new UnsupportedSignatureException("The stock DSP resolver or registration name changed.");
            _pins.Add(seal);
        }

        private void PinBody(PinnedImageFile file, uint rva, int length, string sha256)
        {
            var seal = file.CaptureCanonical(rva, length, executable: true);
            if (!Convert.ToHexString(SHA256.HashData(seal.Bytes)).Equals(sha256, StringComparison.OrdinalIgnoreCase))
                throw new UnsupportedSignatureException("A stock DSP getter function differs from its pinned body.");
            _pins.Add(seal);
        }

        internal void VerifyCurrent()
        {
            _lower._stock!.RequireRuntime(_api);
            _method.Verify();
            foreach (var pin in _pins) pin.Verify();
            _cache.VerifyMemoryIdentity();
            var resolved = Marshal.ReadIntPtr(CacheAddress);
            if (resolved != IntPtr.Zero && resolved != NativeAddress)
                throw new UnsupportedSignatureException("The stock DSP resolver cache points outside its exact Unity registration.");
        }
    }
}
