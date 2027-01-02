using System.Diagnostics;
using System.Globalization;
using RizToolbox.Core.Diagnostics;
using RizToolbox.Runtime.Hooks;
using RizToolbox.Sdk;

namespace RizToolbox.Adapter;

internal sealed class AdapterSlowDiagnostics
{
    private const int ReportsPerWindow = 4;
    private static readonly long SlowThresholdTicks = Stopwatch.Frequency / 10;
    private static readonly long ReportWindowTicks = 10 * Stopwatch.Frequency;

    private readonly ILogger _log;
    private readonly Func<long> _timestamp;
    private ReportWindow _phases, _activations;
    internal static readonly bool LocalTimingsEnabled = Environment.GetCommandLineArgs().Contains("--riztoolbox-local-timings");
    private readonly Dictionary<(bool Module, string Name), Timing>? _timings;
    private long _timingWindow;
    internal bool CollectsTimings => _timings is not null;

    internal AdapterSlowDiagnostics(ILogger log, Func<long>? timestamp = null, bool? collectTimings = null)
    {
        _log = log;
        _timestamp = timestamp ?? Stopwatch.GetTimestamp;
        if (collectTimings ?? LocalTimingsEnabled) _timings = new();
    }

    internal readonly record struct Measurement(long Timestamp, long Allocated);

    internal Measurement Start() => new(_timestamp(), GC.GetAllocatedBytesForCurrentThread());

    internal void ObservePhase(Measurement start, long hostTickSequence, string phase, bool completed)
    {
        if (_timings is not null) ObserveTickCost(start, hostTickSequence, phase, module: false);
        if (!TryMeasure(start, phase, ref _phases, out var elapsedMs, out var allocated)) return;

        var outcome = completed ? "completed" : "faulted";
        _log.TryLog(LogLevel.Warning, string.Create(CultureInfo.InvariantCulture,
            $"Slow adapter phase '{phase}' hostTick={hostTickSequence} elapsedMs={elapsedMs:F1} allocatedBytes={allocated} outcome={outcome}."));
    }

    // Opt-in LOCAL transitions only. Do not sample normal play or retain game objects.
    internal sealed class TransitionTime
    {
        private readonly ILogger _log;
        private long _clock, _allocations, _audits, _publicationChecks, _nativeTicks;
        internal TransitionTime(ILogger log) { _log = log; Reset(); }
        private void Reset()
        {
            _allocations = GC.GetAllocatedBytesForCurrentThread();
            _audits = NativePlaybackExecutableSeal.ReadThreadFullImageAudits();
            _publicationChecks = NativeEngineTransportFirstInstall.ReadThreadFullPublicationVerifies();
            _nativeTicks = NativeEngineTransportFirstInstall.ReadThreadNativeVerifyTicks();
            _clock = Stopwatch.GetTimestamp();
        }
        internal void Step(string phase)
        {
            var elapsed = (Stopwatch.GetTimestamp() - _clock) * 1000.0 / Stopwatch.Frequency;
            var allocated = GC.GetAllocatedBytesForCurrentThread() - _allocations;
            if (elapsed >= 10)
            {
                var audits = NativePlaybackExecutableSeal.ReadThreadFullImageAudits() - _audits;
                var checks = NativeEngineTransportFirstInstall.ReadThreadFullPublicationVerifies() - _publicationChecks;
                var nativeMs = (NativeEngineTransportFirstInstall.ReadThreadNativeVerifyTicks() - _nativeTicks) * 1000.0 / Stopwatch.Frequency;
                _log.TryLog(LogLevel.Info, FormattableString.Invariant(
                    $"LOCAL transition stage={phase} elapsedMs={elapsed:F2} allocated={allocated} images={audits} publicationChecks={checks} nativeVerifyMs={nativeMs:F2}"));
            }
            Reset();
        }
    }
    internal static TransitionTime? MeasureTransition(ILogger log) => LocalTimingsEnabled ? new(log) : null;

    // Opt-in attribution for long charts. Report only work >= 1 ms in a
    // bounded set of host-owned phases/modules. Samples never prove readiness.
    private sealed class Timing
    {
        internal int Count;
        internal long Total, Peak;
    }

    internal void ObserveTickCost(Measurement start, long hostTickSequence, string name, bool module = true)
    {
        if (_timings is null) return;
        var elapsed = _timestamp() - start.Timestamp;
        var window = hostTickSequence / 1024;
        if (window != _timingWindow)
        {
            foreach (var (key, value) in _timings)
            {
                var kind = key.Module ? "module" : "phase";
                _log.TryLog(LogLevel.Info, string.Create(CultureInfo.InvariantCulture,
                    $"LOCAL tick >=1ms window={_timingWindow} {kind}={key.Name} count={value.Count} totalMs={value.Total * 1000d / Stopwatch.Frequency:F2} maxMs={value.Peak * 1000d / Stopwatch.Frequency:F2}"));
            }
            _timings.Clear();
            _timingWindow = window;
        }
        if (elapsed < Stopwatch.Frequency / 1000) return;
        if (!_timings.TryGetValue((module, name), out var item))
        {
            if (_timings.Count >= 64) return;
            _timings.Add((module, name), item = new Timing());
        }
        ++item.Count; item.Total += elapsed; item.Peak = Math.Max(item.Peak, elapsed);
    }

    internal void ObserveActivation(Measurement start, long hostTickSequence, string moduleId, int attempt, AdapterModuleState state)
    {
        if (!TryMeasure(start, moduleId, ref _activations, out var elapsedMs, out var allocated)) return;

        _log.TryLog(LogLevel.Warning, string.Create(CultureInfo.InvariantCulture,
            $"Slow adapter activation '{moduleId}' hostTick={hostTickSequence} elapsedMs={elapsedMs:F1} allocatedBytes={allocated} attempt={attempt} state={state}."));
    }

    private bool TryMeasure(Measurement start, string name, ref ReportWindow window, out double elapsedMs, out long allocated)
    {
        elapsedMs = 0;
        allocated = 0;
        var now = _timestamp();
        var elapsed = now - start.Timestamp;
        if (elapsed < SlowThresholdTicks) return false;

        allocated = GC.GetAllocatedBytesForCurrentThread() - start.Allocated;
        if (!window.TryAdmit(name, now)) return false;
        elapsedMs = elapsed * 1000d / Stopwatch.Frequency;
        return true;
    }

    private struct ReportWindow
    {
        private long _resetAt;
        private HashSet<string>? _names;

        // Activation has a separate allowance so retries cannot crowd out other phases.
        internal bool TryAdmit(string name, long now)
        {
            if (now >= _resetAt)
            {
                _resetAt = now + ReportWindowTicks;
                _names?.Clear();
            }

            _names ??= new(StringComparer.Ordinal);
            return _names.Count < ReportsPerWindow && _names.Add(name);
        }
    }
}
