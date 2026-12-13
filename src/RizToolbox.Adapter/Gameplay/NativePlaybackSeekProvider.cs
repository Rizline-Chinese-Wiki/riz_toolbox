namespace RizToolbox.Adapter.Gameplay;

internal interface INativePlaybackSeekSource : IDisposable
{
    NativePlaybackBinding Binding { get; }
    NativePlaybackClock Clock { get; }
    GameEventState.PlaybackRunAssociation Run { get; }
    void VerifyAuthority();
    NativePlaybackRateSample Read();
    // Controlled source fixtures model continuous seconds without a Unity PCM backend.
    NativeSeekPcmPosition? ReadPcmPosition() => null;
    INativePlaybackTimeWrite PrepareTimeWrite();
}

/// <summary>A real continuous SetTime writer. A successful native write retains
/// its continuation even if a later API read fails; only that private continuation
/// may restore the old media position. Dispose never restores automatically.</summary>
internal interface INativePlaybackTimeWrite : IDisposable
{
    void VerifyCurrent();
    void Write(float mediaSeconds);
    void RestoreOriginal();
}
