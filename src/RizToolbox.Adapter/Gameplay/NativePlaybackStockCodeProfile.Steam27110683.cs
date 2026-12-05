namespace RizToolbox.Adapter.Gameplay;

internal sealed partial class NativePlaybackStockCodeProfile
{
    // GetTime and Update use the same unwind-bounded originals as the clock profile.
    // Replay and Resume include the later spans that contain the actual audio calls.
    internal static readonly IReadOnlyList<Body> Steam27110683HookBodies = Array.AsReadOnly(new[]
    {
        new Body("MUGMusicPlayer.GetTime", 0x3fbc40, 626, "baaa810d6f73e1c6c31535bf5f7a9d7af6eae87245f5f5952c1a4578c5383b1f"),
        new Body("MUGMusicPlayer.Pause", 0x3fbec0, 160, "1e8ea1007ee6d2bfe914c04a06c9f5a2d1334baf6a6687e67aa45bea30ba966f"),
        new Body("MUGMusicPlayer.ReplayScheduled", 0x3fbf60, 560, "5e286a5359b21beda28715b243c5f86174e2b7f8dddd93949d0e78f59e8f7c3f"),
        new Body("MUGMusicPlayer.ResumeScheduled", 0x3fc190, 720, "fb9a58d3873d4830e176e16060210314c460d732f293b290de7330011a54636e"),
        new Body("ProgressControl.Play", 0x400830, 272, "811141cb597bac5e9997000804bc544f5df75164e3fa0eda8d9a52d32968de9d"),
        new Body("AudioSource.Pause", 0x1511770, 64, "52db7da079971f934e3f9200bef4ff32df645fc04e57486db5ddb5d5eceecf38"),
        new Body("AudioSource.PlayScheduled", 0x1511800, 96, "2bb01a8df104312aa302b109ecedb20fcd8bc9479c966fa512ca620d9a2ca4a4"),
        new Body("AudioSource.SetPitch", 0x15118f0, 80, "65e56effc1bc711b389593e55be2ed3d0deb943b025dd1ccdff00a7972e2e35c"),
        new Body("AudioSource.set_clip", 0x1511b50, 80, "a7cd0ecff23fa144ae7a152102e1c3e0b57bd76c1cf4adb68de337d472265c14"),
        new Body("AudioSource.set_time", 0x1511d30, 80, "3762f23fb1908eea84a096ff31a3b41d323e7259faaf26cdee8bcf9d98a656e2"),
        new Body("ProgressControl.<Start>d__25.MoveNext", 0x404ac0, 464, "ef14f10b78e22eeae6e71f74b74f36c4bc99b134e71a4d87e17c70d1584e3b03"),
        new Body("ProgressControl.set_MusicPlayer", 0x401830, 13, "7bc010186e50619e63d5ee88dfed34b62fbea331b1dcbf37453f4631781b85b9"),
        new Body("MUGMusicPlayer..ctor", 0x36c3e0, 64, "d9e5b877d7e952d3747cf8ee177244c56a9d8a6ada8c74d064ab85485a3a8450"),
        new Body("AudioSource.PlayHelper", 0x15117b0, 80, "a2faea1f26a811d70e1758f7a0d2e44536f61fe2400eeabc13e2489ae59f4e56"),
        new Body("AudioSource.Play(Double)", 0x1511860, 80, "64489d75280a97b3ccfb10db7cb67408c649f9b07b30e52fe9bc3263ba919081"),
        new Body("AudioSource.Play()", 0x15118b0, 64, "3e068f0b5f6750bdccacc45a8dac0abf58ba97c0832ac092c9b2df87ad362cc8"),
        new Body("AudioSource.Stop()", 0x1511940, 64, "54718ea4d231509072c22789f8caf3e86a954f24fcda17ed9408b63fe584f524"),
        new Body("AudioSource.Stop(Boolean)", 0x1511980, 80, "c55044d839223cc600fed1fb60efe21d0a76db83c582f17d62e8027abee2312c"),
        new Body("AudioSource.set_loop", 0x1511ba0, 80, "6a75ddbe55bf532b3dfd8835dd43d11dee777b12a9d136def2d99a722d9ac4b0"),
        new Body("ProgressControl.set_Clip", 0x401820, 13, "bfd5b3300b7ae80cf28ac1b4c95bf92c40553f259621f7c95844aa046dd5bbaf")
    });

    internal static readonly IReadOnlyList<Body> Steam27110683ReadOnlyBodies = Array.AsReadOnly(new[]
    {
        new Body("ProgressControl.Update", 0x401110, 1725, "d65ee7a1c4e6ec56a41dd9c91c1fc0a8705642fb7ed4e70e487e0d273baa8111"),
        new Body("DspTimeService.get_DspTime", 0x3f7970, 832, "7817f2d63217cc548a92f42095f1ac31c477ae51bdf41470d76665c25f17c71b"),
        new Body("AudioSettings.get_dspTime", 0x1511700, 48, "f9ef4d6f4be8911e6f7231fcf7404197bd20d937386f507846eddc3e767d8fba"),
        new Body("AudioSource.GetPitch/get_pitch", 0x1511730, 64, "0c971d4f497ed574a9618ac5640c978647c4b35787480d671d4b69ff0db6b3d2"),
        new Body("AudioSource.get_time", 0x1511ad0, 64, "bb23047352fb6ca3fba8ced4cc96c82470969c7f5d89544a7467ec4dd568ba9a"),
        new Body("AudioSource.get_clip", 0x15119d0, 64, "1ae3d00470e27367e201d41f3e11127804b6ec3faa308b571c9e2fcc7cc6aec6")
    });
}
