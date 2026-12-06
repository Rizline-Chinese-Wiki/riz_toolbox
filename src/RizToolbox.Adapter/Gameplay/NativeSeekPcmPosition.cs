using RizToolbox.Sdk;

namespace RizToolbox.Adapter.Gameplay;

internal readonly record struct NativeSeekPcmPosition(int Frame, int Frequency, int ClipFrames, float MediaSeconds)
{
    // Unity time uses one Single multiplication before truncating to a PCM
    // frame. The getter converts the Int32 frame to Single before division.
    // Reusing the rounded getter value for a setter can select a lower frame.
    internal NativeSeekPcmPosition Predict(float commandSeconds)
    {
        var frames = (double)(commandSeconds * Frequency);
        if (!double.IsFinite(frames) || frames < 0 || Math.Truncate(frames) > ClipFrames)
            throw new GameplayStateException(ErrorCode.InvalidArgument, "The native Seek command maps outside the clip's PCM frames.");
        var frame = (int)frames;
        return this with { Frame = frame, MediaSeconds = (float)frame / Frequency };
    }

    internal float RestorationCommand(float clipLength)
    {
        if (!float.IsFinite(clipLength) || clipLength <= 0 || Frequency <= 0 || ClipFrames <= 0
            || Frame < 0 || Frame > ClipFrames || MediaSeconds != (float)Frame / Frequency
            || MediaSeconds > clipLength)
            throw new GameplayStateException(ErrorCode.ObservationUnavailable, "The paused PCM baseline is outside the retained clip.");

        if (SelectsFrame(MediaSeconds)) return MediaSeconds;

        // Positive IEEE-754 Singles increase with unsigned bit order; Unity's
        // product is monotone. Find the first legal argument reaching the
        // original frame, and refuse when no argument actually selects it.
        var low = 0;
        var high = BitConverter.SingleToInt32Bits(clipLength);
        while (low < high)
        {
            var middle = low + (high - low) / 2;
            var product = (double)(BitConverter.Int32BitsToSingle(middle) * Frequency);
            if (product < Frame) low = middle + 1;
            else high = middle;
        }
        var candidate = BitConverter.Int32BitsToSingle(low);
        if (!SelectsFrame(candidate))
            throw new GameplayStateException(ErrorCode.ObservationUnavailable, "No native Single time command selects the original paused PCM frame.");
        return candidate;
    }

    private bool SelectsFrame(float commandSeconds) => Math.Truncate((double)(commandSeconds * Frequency)) == Frame;
}
