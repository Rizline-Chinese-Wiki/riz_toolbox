using System.Diagnostics;
using RizToolbox.Runtime.Hooks;

namespace RizToolbox.Adapter.Gameplay;

// The Fresh owner passes this only along one synchronous startup path. Reading
// the thread counter does not open an audit or grant code or source authority.
internal sealed class FreshSourceStartupTiming
{
    private readonly List<(string Stage, long Ticks, long FullImageAudits)> _steps = new(12);
    private long _timestamp = Stopwatch.GetTimestamp();
    private long _imageAudits = NativePlaybackExecutableSeal.ReadThreadFullImageAudits();
    private readonly long _initialPublicationVerifies = NativeEngineTransportFirstInstall.ReadThreadFullPublicationVerifies();
    private readonly long _initialNativeVerifyTicks = NativeEngineTransportFirstInstall.ReadThreadNativeVerifyTicks();

    internal void Complete(string stage)
    {
        var end = Stopwatch.GetTimestamp();
        var audits = NativePlaybackExecutableSeal.ReadThreadFullImageAudits();
        _steps.Add((stage, end - _timestamp, audits - _imageAudits));
        _timestamp = end;
        _imageAudits = audits;
    }

    internal string Describe() => "fullImageAudits=" + _steps.Sum(step => step.FullImageAudits) + " "
        + string.Join(" ", _steps.Select(step => FormattableString.Invariant(
            $"{step.Stage}Ms={step.Ticks * 1000d / Stopwatch.Frequency:F1}/{step.FullImageAudits}")));

    internal string DescribePublication()
    {
        var count = NativeEngineTransportFirstInstall.ReadThreadFullPublicationVerifies() - _initialPublicationVerifies;
        var ticks = NativeEngineTransportFirstInstall.ReadThreadNativeVerifyTicks() - _initialNativeVerifyTicks;
        return FormattableString.Invariant($"fullVerifies={count} nativeCallMs={ticks * 1000d / Stopwatch.Frequency:F1}");
    }
}
