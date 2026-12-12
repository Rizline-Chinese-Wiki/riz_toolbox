using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace RizToolbox.Runtime.Hooks;

internal sealed partial class NativePlaybackLowerPitchTarget
{
    private StockPcmPosition? _pcmPosition;

    internal int ReadStockPcmPosition(NativeRuntime api, NativeRuntime.RootHandle source)
    {
        var stock = _stock ?? throw new UnsupportedSignatureException("PCM position requires the actual stock playback group.");
        stock.RequireRuntime(api);
        _pcmPosition ??= new(this);
        return _pcmPosition.Read(api, source);
    }

    // The Windows player retains this registered getter even when GameAssembly
    // strips AudioSource.get_timeSamples. It has one object parameter and returns Int32.
    private sealed class StockPcmPosition
    {
        private const uint BodyRva = 0x1d9350;
        private const int BodyLength = 438;
        private const uint NameRva = 0x19326a0;

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int GetPcmFrame(IntPtr source);

        private readonly NativePlaybackLowerPitchTarget _lower;
        private readonly List<NativePlaybackExecutableSeal.RangeSeal> _pins = new();
        private readonly GetPcmFrame _read;

        internal StockPcmPosition(NativePlaybackLowerPitchTarget lower)
        {
            _lower = lower;
            var file = lower._lowerFile;
            PinRegistration(0x1935ea8, BodyRva);
            PinRegistration(0x1936818, NameRva);
            var name = Encoding.ASCII.GetBytes("UnityEngine.AudioSource::get_timeSamples\0");
            var nameSeal = file.CaptureCanonical(NameRva, name.Length);
            if (nameSeal.StartProtection != 2 || !nameSeal.Bytes.AsSpan().SequenceEqual(name))
                throw new UnsupportedSignatureException("The Unity PCM registration name changed.");
            _pins.Add(nameSeal);

            var body = file.CaptureCanonical(BodyRva, BodyLength, executable: true);
            if (!Convert.ToHexString(SHA256.HashData(body.Bytes)).Equals(
                "1b1acda99248e267db41ac926525258a50e08c777dd31731ae1384d665bd5bd6", StringComparison.OrdinalIgnoreCase))
                throw new UnsupportedSignatureException("The complete Unity PCM getter differs from its pinned function.");
            _pins.Add(body);
            PinSingleRuntimeFunction(file, lower.Module, BodyRva, BodyLength, 0x1ac9704,
                Convert.FromHexString("01120600127411001234100012b20b50"), _pins);
            _read = Marshal.GetDelegateForFunctionPointer<GetPcmFrame>(IntPtr.Add(lower.Module, (int)BodyRva));
        }

        private void PinRegistration(uint slot, uint expected)
        {
            var file = _lower._lowerFile;
            var seal = file.CaptureCanonical(slot, IntPtr.Size);
            if (!file.HasDir64(slot) || seal.StartProtection != 2
                || BitConverter.ToInt64(seal.Bytes) != IntPtr.Add(_lower.Module, (int)expected).ToInt64())
                throw new UnsupportedSignatureException("The Unity PCM registration no longer points into its exact image.");
            _pins.Add(seal);
        }

        internal int Read(NativeRuntime api, NativeRuntime.RootHandle source)
        {
            var sourceClass = api.Class("UnityEngine.AudioModule.dll", "UnityEngine", "AudioSource");
            var receiver = source.Target;
            if (api.ObjectClass(receiver) != sourceClass)
                throw new UnsupportedSignatureException("The PCM reader requires the retained exact AudioSource.");
            foreach (var pin in _pins) pin.Verify();
            var frame = _read(receiver);
            foreach (var pin in _pins) pin.Verify();
            _lower._stock!.RequireRuntime(api);
            if (source.Target != receiver || api.ObjectClass(receiver) != sourceClass)
                throw new UnsupportedSignatureException("The PCM receiver changed during native readback.");
            return frame;
        }
    }
}
