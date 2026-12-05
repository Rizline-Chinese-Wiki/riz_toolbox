using RizToolbox.Runtime.Hooks;
using Body = RizToolbox.Runtime.Hooks.PlaybackStockBody;
namespace RizToolbox.Adapter.Gameplay;

internal sealed partial class NativePlaybackStockCodeProfile
{
    internal static IReadOnlyList<Body> Steam27110683HookBodies => PlaybackStockBodies.Steam27110683;

    internal static readonly IReadOnlyList<Body> Steam27110683ReadOnlyBodies = Array.AsReadOnly(new[]
    {
        PlaybackStockBodies.UpdatedProgressUpdate,
        new Body("DspTimeService.get_DspTime", 0x3f7970, 832, "7817f2d63217cc548a92f42095f1ac31c477ae51bdf41470d76665c25f17c71b"),
        new Body("AudioSettings.get_dspTime", 0x1511700, 48, "f9ef4d6f4be8911e6f7231fcf7404197bd20d937386f507846eddc3e767d8fba"),
        new Body("AudioSource.GetPitch/get_pitch", 0x1511730, 64, "0c971d4f497ed574a9618ac5640c978647c4b35787480d671d4b69ff0db6b3d2"),
        new Body("AudioSource.get_time", 0x1511ad0, 64, "bb23047352fb6ca3fba8ced4cc96c82470969c7f5d89544a7467ec4dd568ba9a"),
        new Body("AudioSource.get_clip", 0x15119d0, 64, "1ae3d00470e27367e201d41f3e11127804b6ec3faa308b571c9e2fcc7cc6aec6")
    });
}
