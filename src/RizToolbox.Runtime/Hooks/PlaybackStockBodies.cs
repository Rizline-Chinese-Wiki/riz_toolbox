namespace RizToolbox.Runtime.Hooks;

internal sealed record PlaybackStockBody(string Name, int Rva, int Length, string Sha256, NativePlaybackSourceRole? Role = null);

/// <summary>Original physical function spans shared by stock code verification
/// and broker installation. GetTime has its own float-return ABI.</summary>
internal static class PlaybackStockBodies
{
    internal static PlaybackStockBody OriginalProgressUpdate { get; } =
        new("ProgressControl.Update", 0x400fe0, 1728, "850dc15418ec4e14c8981d2b56569c6399915fdf0d74a3f557e16f7bd33866c9");
    internal static PlaybackStockBody UpdatedProgressUpdate { get; } =
        new("ProgressControl.Update", 0x401110, 1725, "d65ee7a1c4e6ec56a41dd9c91c1fc0a8705642fb7ed4e70e487e0d273baa8111");
    internal static PlaybackStockBody OriginalAudioDspGetter { get; } =
        new("AudioSettings.get_dspTime", 0x15115d0, 48, "8566a8569dcc440d91e2064ac7cd98e1219988c926d2f5f7f4a90d7d43ae0861");
    internal static PlaybackStockBody UpdatedAudioDspGetter { get; } =
        new("AudioSettings.get_dspTime", 0x1511700, 48, "f9ef4d6f4be8911e6f7231fcf7404197bd20d937386f507846eddc3e767d8fba");

    internal static IReadOnlyList<PlaybackStockBody> ForImage(string fingerprint) => fingerprint switch
    {
        NativeFirstInstallImageProfile.Steam25977441 => Steam25977441,
        NativeFirstInstallImageProfile.Steam27110683 => Steam27110683,
        _ => throw new UnsupportedSignatureException("This stock image has no fixed playback source spans.")
    };

    internal static IReadOnlyList<PlaybackStockBody> Steam25977441 { get; } = Array.AsReadOnly(new[]
    {
        new PlaybackStockBody("MUGMusicPlayer.GetTime", 0x3fbb10, 640, "32ee6e9d92f72b234c4003acda0a03336795a3719cd0b7f83debdd0ff58399bc"),
        new PlaybackStockBody("MUGMusicPlayer.Pause", 0x3fbd90, 160, "6ed02e666fd0f1039a3ec777942542bab66f94ef9c5d4eb2c54bdbf510e14ce0", NativePlaybackSourceRole.Pause),
        new PlaybackStockBody("MUGMusicPlayer.ReplayScheduled", 0x3fbe30, 560, "3eba14c6de352d349c62e582be4d7e0620c4d32eb62d0a762735075328aaee44", NativePlaybackSourceRole.Replay),
        new PlaybackStockBody("MUGMusicPlayer.ResumeScheduled", 0x3fc060, 720, "34d0bff355b4b4efa623a8b81631cd736146af9dc07e9f1294b7fa4c9047bdca", NativePlaybackSourceRole.Resume),
        new PlaybackStockBody("ProgressControl.Play", 0x400700, 272, "b3514fac283f1f83e31092b96e98c904fc1fe2821bbe37de731fbf530b65b3b3", NativePlaybackSourceRole.ProgressPlay),
        new PlaybackStockBody("AudioSource.Pause", 0x1511640, 64, "6d0bfda80b85ad628d0bc2718bfd1b755e855f645641619805c14b39bff0d825", NativePlaybackSourceRole.PauseLeaf),
        new PlaybackStockBody("AudioSource.PlayScheduled", 0x15116d0, 96, "a85d60f8b5c097c377d0b998c4ea6bd90ce2a51f0b7226b8612ffa1cc2582cef", NativePlaybackSourceRole.PlayScheduled),
        new PlaybackStockBody("AudioSource.SetPitch", 0x15117c0, 80, "7f6d92b57a6420bd4fa11ecc508c0aaec5dca9f1dfd784cbd826e42ebbc2ea07", NativePlaybackSourceRole.SetPitch),
        new PlaybackStockBody("AudioSource.set_clip", 0x1511a20, 80, "72f5e3938703c06d264f6e35bb93c85c0642f7157f1540bf41faf6a70b201e90", NativePlaybackSourceRole.SetClip),
        new PlaybackStockBody("AudioSource.set_time", 0x1511c00, 80, "af9ed985ff99f5f8b1c58c0ca92ea565a2de6cac11381c9147dd8cccc4763b63", NativePlaybackSourceRole.SetTime),
        new PlaybackStockBody("ProgressControl.<Start>d__25.MoveNext", 0x404990, 464, "3eb62e2d6e6e515b3f9d5abe5971eb942b46de3e87c51b74b23728c9a38563f5", NativePlaybackSourceRole.ProgressStartMoveNext),
        new PlaybackStockBody("ProgressControl.set_MusicPlayer", 0x401700, 13, "0371e771ad93b0933dac17947821244eaa3537ea4353e77af9c85ef0cdac4dd8", NativePlaybackSourceRole.ProgressMusicPlayer),
        new PlaybackStockBody("MUGMusicPlayer..ctor", 0x36c3e0, 64, "d9e5b877d7e952d3747cf8ee177244c56a9d8a6ada8c74d064ab85485a3a8450", NativePlaybackSourceRole.PlayerConstructor),
        new PlaybackStockBody("AudioSource.PlayHelper", 0x1511680, 80, "06d58d145acd4c5bd2f505dcf45ca8228913149f105a567b42c616d63191cbc4", NativePlaybackSourceRole.AudioPlayHelper),
        new PlaybackStockBody("AudioSource.Play(Double)", 0x1511730, 80, "af45dbbe257899b158c056270345a029c7d7ff9f4fc6323d715e03d552082b3c", NativePlaybackSourceRole.AudioPlayDelayed),
        new PlaybackStockBody("AudioSource.Play()", 0x1511780, 64, "0b33e350a6fe9dc693e9d2f1799774e447e19b59cc5306fa09a16b90cca71a9b", NativePlaybackSourceRole.AudioPlay),
        new PlaybackStockBody("AudioSource.Stop()", 0x1511810, 64, "b18c02ed81b8e53b1aaa587a82aa10935e7305d53447cd4b67134df91cc97fed", NativePlaybackSourceRole.AudioStop),
        new PlaybackStockBody("AudioSource.Stop(Boolean)", 0x1511850, 80, "3e4301aaba1399affedb0ac196872763b2b969ac7a378339fb8a597bedda19d3", NativePlaybackSourceRole.AudioStopBoolean),
        new PlaybackStockBody("AudioSource.set_loop", 0x1511a70, 80, "bfd13a768216e2ccec1898e5c831cd4fd6ec1c5a83ff51fcabd808e80c743cf3", NativePlaybackSourceRole.AudioSetLoop),
        new PlaybackStockBody("ProgressControl.set_Clip", 0x4016f0, 13, "bb8036f89480f121c1bd96fd6bcd7c739d4d45f2bb58f562a0fb49b974aab390", NativePlaybackSourceRole.ProgressClip)
    });

    internal static IReadOnlyList<PlaybackStockBody> Steam27110683 { get; } = Array.AsReadOnly(new[]
    {
        new PlaybackStockBody("MUGMusicPlayer.GetTime", 0x3fbc40, 626, "baaa810d6f73e1c6c31535bf5f7a9d7af6eae87245f5f5952c1a4578c5383b1f"),
        new PlaybackStockBody("MUGMusicPlayer.Pause", 0x3fbec0, 160, "1e8ea1007ee6d2bfe914c04a06c9f5a2d1334baf6a6687e67aa45bea30ba966f", NativePlaybackSourceRole.Pause),
        new PlaybackStockBody("MUGMusicPlayer.ReplayScheduled", 0x3fbf60, 560, "5e286a5359b21beda28715b243c5f86174e2b7f8dddd93949d0e78f59e8f7c3f", NativePlaybackSourceRole.Replay),
        new PlaybackStockBody("MUGMusicPlayer.ResumeScheduled", 0x3fc190, 720, "fb9a58d3873d4830e176e16060210314c460d732f293b290de7330011a54636e", NativePlaybackSourceRole.Resume),
        new PlaybackStockBody("ProgressControl.Play", 0x400830, 272, "811141cb597bac5e9997000804bc544f5df75164e3fa0eda8d9a52d32968de9d", NativePlaybackSourceRole.ProgressPlay),
        new PlaybackStockBody("AudioSource.Pause", 0x1511770, 64, "52db7da079971f934e3f9200bef4ff32df645fc04e57486db5ddb5d5eceecf38", NativePlaybackSourceRole.PauseLeaf),
        new PlaybackStockBody("AudioSource.PlayScheduled", 0x1511800, 96, "2bb01a8df104312aa302b109ecedb20fcd8bc9479c966fa512ca620d9a2ca4a4", NativePlaybackSourceRole.PlayScheduled),
        new PlaybackStockBody("AudioSource.SetPitch", 0x15118f0, 80, "65e56effc1bc711b389593e55be2ed3d0deb943b025dd1ccdff00a7972e2e35c", NativePlaybackSourceRole.SetPitch),
        new PlaybackStockBody("AudioSource.set_clip", 0x1511b50, 80, "a7cd0ecff23fa144ae7a152102e1c3e0b57bd76c1cf4adb68de337d472265c14", NativePlaybackSourceRole.SetClip),
        new PlaybackStockBody("AudioSource.set_time", 0x1511d30, 80, "3762f23fb1908eea84a096ff31a3b41d323e7259faaf26cdee8bcf9d98a656e2", NativePlaybackSourceRole.SetTime),
        new PlaybackStockBody("ProgressControl.<Start>d__25.MoveNext", 0x404ac0, 464, "ef14f10b78e22eeae6e71f74b74f36c4bc99b134e71a4d87e17c70d1584e3b03", NativePlaybackSourceRole.ProgressStartMoveNext),
        new PlaybackStockBody("ProgressControl.set_MusicPlayer", 0x401830, 13, "7bc010186e50619e63d5ee88dfed34b62fbea331b1dcbf37453f4631781b85b9", NativePlaybackSourceRole.ProgressMusicPlayer),
        new PlaybackStockBody("MUGMusicPlayer..ctor", 0x36c3e0, 64, "d9e5b877d7e952d3747cf8ee177244c56a9d8a6ada8c74d064ab85485a3a8450", NativePlaybackSourceRole.PlayerConstructor),
        new PlaybackStockBody("AudioSource.PlayHelper", 0x15117b0, 80, "a2faea1f26a811d70e1758f7a0d2e44536f61fe2400eeabc13e2489ae59f4e56", NativePlaybackSourceRole.AudioPlayHelper),
        new PlaybackStockBody("AudioSource.Play(Double)", 0x1511860, 80, "64489d75280a97b3ccfb10db7cb67408c649f9b07b30e52fe9bc3263ba919081", NativePlaybackSourceRole.AudioPlayDelayed),
        new PlaybackStockBody("AudioSource.Play()", 0x15118b0, 64, "3e068f0b5f6750bdccacc45a8dac0abf58ba97c0832ac092c9b2df87ad362cc8", NativePlaybackSourceRole.AudioPlay),
        new PlaybackStockBody("AudioSource.Stop()", 0x1511940, 64, "54718ea4d231509072c22789f8caf3e86a954f24fcda17ed9408b63fe584f524", NativePlaybackSourceRole.AudioStop),
        new PlaybackStockBody("AudioSource.Stop(Boolean)", 0x1511980, 80, "c55044d839223cc600fed1fb60efe21d0a76db83c582f17d62e8027abee2312c", NativePlaybackSourceRole.AudioStopBoolean),
        new PlaybackStockBody("AudioSource.set_loop", 0x1511ba0, 80, "6a75ddbe55bf532b3dfd8835dd43d11dee777b12a9d136def2d99a722d9ac4b0", NativePlaybackSourceRole.AudioSetLoop),
        new PlaybackStockBody("ProgressControl.set_Clip", 0x401820, 13, "bfd5b3300b7ae80cf28ac1b4c95bf92c40553f259621f7c95844aa046dd5bbaf", NativePlaybackSourceRole.ProgressClip)
    });
}
