using System.Diagnostics;
using RizToolbox.Core.Diagnostics;
using RizToolbox.Runtime;
using RizToolbox.Runtime.Hooks;
using RizToolbox.Sdk;

namespace RizToolbox.Adapter.Gameplay;

internal sealed partial class NativePlaybackStockRateHost
{
    private ExactHookBroker.Binding? _levelStartObserver;
    private LevelStartEvidence? _levelStartEvidence;
    private long _levelStartInvocationSequence;

    private void AttachLevelStartEvidence(ExactHookBroker broker, IntPtr module)
    {
        try
        {
            var level = _api.Class("Assembly-CSharp.dll", "InLevel", "LevelControl");
            var information = _api.Class("Assembly-CSharp.dll", "InLevel", "LevelInformation");
            var progress = _api.Class("Assembly-CSharp.dll", "InLevel", "ProgressControl");
            _api.RequireInstanceFieldLayout(level, "levelInformation", "InLevel.LevelInformation", 0x20);
            _api.RequireInstanceFieldLayout(information, "progressControl", "InLevel.ProgressControl", 0x28);
            _api.RequireInstanceFieldLayout(progress, "levelInformation", "InLevel.LevelInformation", 0x20);
            var startRva = _profile.GameAssemblySha256 == NativeFirstInstallImageProfile.Steam27110683
                ? ExactHookBroker.UpdatedLevelStartBodyRva : ExactHookBroker.LevelStartBodyRva;
            var target = _api.ResolveExactHook("local.initialization.start", module, level,
                "Start", Array.Empty<string>(), startRva, ExactHookAbi.InstanceVoid);
            _levelStartObserver = broker.ObserveLevelStart(target,
                self => !_stopped && _api.ObjectClass(self) == level,
                self => CaptureLevelStart(self, level, information, progress), ObserveLevelStartReturned);
            _log.TryLog(LogLevel.Info, "Playback LevelControl.Start observer attached.");
        }
        catch (Exception error)
        {
            _log.TryLog(LogLevel.Warning, "Playback LevelControl.Start observation could not attach.", error);
        }
    }

    private sealed record LevelStartInvocation(long Sequence, long BeforeTicks, LevelStartEvidence? Evidence,
        NativePlaybackStockClockRouter? Route, PlaybackSourceGroupLease? Group) : IDisposable
    {
        public void Dispose() => Evidence?.Dispose();
    }

    private LevelStartInvocation CaptureLevelStart(IntPtr self, IntPtr level, IntPtr information, IntPtr progress)
    {
        var sequence = ++_levelStartInvocationSequence;
        var before = Stopwatch.GetTimestamp();
        LevelStartEvidence? evidence = null;
        var prior = _run;
        // A second physical entry before association makes the earlier carrier
        // ambiguous, even if the game has reused its LevelControl object.
        if (_levelStartEvidence is { } previous)
        {
            _levelStartEvidence = null;
            ReleaseLevelStartEvidence(previous);
            _route?.PumpDestinationInitialization();
        }
        // Only a successor has a predecessor graph to correlate. Keep the normal
        // return observable even for the first song or an incomplete graph.
        if (_route is not null && prior is not null)
        {
            try
            {
                evidence = LevelStartEvidence.Capture(_api, self, level, information, progress, prior);
            }
            catch (Exception error) { _log.TryLog(LogLevel.Warning, "Playback LevelControl.Start destination graph unavailable on entry.", error); }
        }
        var group = _group;
        var route = _route;
        if (evidence is not null && group is not null && route is not null)
        {
            try
            {
                if (!evidence.TryObserveProgressStart(group, out var reason))
                    _log.TryLog(LogLevel.Info, $"Playback Progress.Start timing unavailable. {reason}");
            }
            catch (Exception error) { _log.TryLog(LogLevel.Warning, "Playback Progress.Start observation could not register.", error); }
            try
            {
                if (route.CanRegisterDestinationInitialization(evidence.PriorRun))
                {
                    var registered = evidence.TryRegisterDestination(route, out var reason, LogDestinationOutcome);
                    _log.TryLog(LogLevel.Info, registered
                        ? "Playback destination initializer registered before LevelControl.Start original."
                        : $"Playback destination initializer unavailable. {reason}");
                }
            }
            catch (NativePlaybackDestinationClip.NotLoadedException error)
            {
                evidence.RememberUnloadedDestination(error.Reference);
                _log.TryLog(LogLevel.Info, $"Playback destination audio is not loaded on LevelControl.Start entry. {error.Message}");
            }
            catch (Exception error) { _log.TryLog(LogLevel.Info, "Playback destination initializer cannot prove its early expected audio clip.", error); }
        }
        _log.TryLog(LogLevel.Info, $"Playback LevelControl.Start entered. beforeTicks={before}, priorRun={prior?.RunId}, retainedGraph={evidence is not null}.");
        return new(sequence, before, evidence, route, group);
    }

    private void ObserveLevelStartReturned(LevelStartInvocation invocation)
    {
        var evidence = invocation.Evidence;
        _log.TryLog(LogLevel.Info, $"Playback LevelControl.Start returned. beforeTicks={invocation.BeforeTicks}, returnedTicks={Stopwatch.GetTimestamp()}.");
        if (_stopped || evidence is null || !ReferenceEquals(_run, evidence.PriorRun)) return;
        if (!evidence.TryRetainForObservation()) return;
        var previous = _levelStartEvidence;
        _levelStartEvidence = evidence;
        previous?.Release();
        if (invocation.Route is not { } route || invocation.Group is null) return;
        try
        {
            if (!evidence.TryTakeDestinationRetry(StillCurrent, evidence.ReadProgressStart, out var missing, out var reason))
            {
                if (missing is not null)
                    _log.TryLog(LogLevel.Info, $"Playback destination initializer skipped its returned retry. entryMissing={missing}. {reason}");
                return;
            }
            if (!route.CanRegisterDestinationInitialization(evidence.PriorRun))
            {
                _log.TryLog(LogLevel.Info, "Playback destination initializer skipped its returned retry because the exact route cannot register.");
                return;
            }
            var registered = evidence.TryRegisterDestination(route, out reason, LogDestinationOutcome, () =>
                StillCurrent() && evidence.DestinationRetryWindowOpen(evidence.ReadProgressStart()), allowLoadingObject: true);
            _log.TryLog(LogLevel.Info, registered
                ? $"Playback destination initializer registered on LevelControl.Start return. entryMissing={missing}."
                : $"Playback destination initializer unavailable on LevelControl.Start return. entryMissing={missing}. {reason}");
        }
        catch (NativePlaybackDestinationClip.NotLoadedException error)
        {
            _log.TryLog(LogLevel.Info, $"Playback destination audio is still not loaded on LevelControl.Start return. {error.Message}");
        }
        catch (Exception error)
        {
            _log.TryLog(LogLevel.Info, "Playback destination initializer could not retry on LevelControl.Start return.", error);
        }

        bool StillCurrent() => !_stopped && invocation.Sequence == _levelStartInvocationSequence
            && ReferenceEquals(_levelStartEvidence, evidence) && ReferenceEquals(_run, evidence.PriorRun)
            && ReferenceEquals(_route, route) && ReferenceEquals(_group, invocation.Group);
    }

    private void ReportLevelStartEvidence(GameEventState.PlaybackRunAssociation observed)
    {
        if (_levelStartEvidence is not { } evidence || ReferenceEquals(observed, evidence.PriorRun)) return;
        _levelStartEvidence = null;
        try
        {
            if (ReferenceEquals(_run, evidence.PriorRun) && evidence.Matches(observed))
            {
                _log.TryLog(LogLevel.Info, FormattableString.Invariant(
                    $"Playback LevelControl.Start carrier matched run {observed.RunId}. priorRun={evidence.PriorRun.RunId}, beforeTicks={evidence.BeforeTicks}, returnedTicks={evidence.ReturnedTicks}, observedTicks={Stopwatch.GetTimestamp()}, thread={Environment.CurrentManagedThreadId}, counterHz={Stopwatch.Frequency}."));
                evidence.MatchDestination(observed);
                if (evidence.DescribeDestination() is { } destination)
                    _log.TryLog(LogLevel.Info, $"Playback destination initializer at run association {observed.RunId}. {destination}");
                if (evidence.DescribeProgressStart() is { } timing)
                    _log.TryLog(LogLevel.Info, $"Playback Progress.Start timing for run {observed.RunId}. {timing}");
            }
            else
                _log.TryLog(LogLevel.Info, $"Playback LevelControl.Start graph did not match run {observed.RunId}. priorRun={evidence.PriorRun.RunId}.");
        }
        catch (Exception error) { _log.TryLog(LogLevel.Warning, "Playback LevelControl.Start correlation could not be read.", error); }
        finally { ReleaseLevelStartEvidence(evidence); }
    }

    private void LogDestinationOutcome(string outcome)
        => _log.TryLog(LogLevel.Info, $"Playback destination initializer outcome. {outcome}");

    private void ReleaseLevelStartEvidence()
    {
        var evidence = _levelStartEvidence;
        _levelStartEvidence = null;
        _levelStartObserver?.Dispose();
        _levelStartObserver = null;
        if (evidence is not null) ReleaseLevelStartEvidence(evidence);
    }

    private void RetireCancelledLevelStartEvidence()
    {
        if (_levelStartEvidence is not { } evidence) return;
        try { if (!evidence.DestinationCancelled()) return; }
        catch (Exception error) { _log.TryLog(LogLevel.Info, "Playback destination graph ended before host association.", error); }
        _levelStartEvidence = null;
        ReleaseLevelStartEvidence(evidence);
    }

    private void ReleaseLevelStartEvidence(LevelStartEvidence evidence)
    {
        try { evidence.Release(); }
        catch (Exception error) { _log.TryLog(LogLevel.Debug, "Playback LevelControl.Start observation cleanup failed.", error); }
    }

    // Retain the actual LevelControl carrier through its normal return and matching host commit.
    internal sealed class LevelStartEvidence : IDisposable
    {
        private readonly NativeRuntime _api;
        private readonly NativeRuntime.RootHandle _level, _information, _progress;
        private readonly int _thread = Environment.CurrentManagedThreadId;
        private bool _retainedForObservation, _disposed;
        private NativePlaybackDestinationClip.MissingReference? _missingDestinationAtEntry;
        private NativePlaybackStockSourceHub.DestinationStartWatch? _progressStartWatch;
        private NativePlaybackStockClockRouter.DestinationInitialization? _destination;

        internal bool TryObserveProgressStart(PlaybackSourceGroupLease group, out string? unavailableReason)
            => group.TryArmDestinationStartWatch(_api, _progress, null, out _progressStartWatch, out unavailableReason);

        internal string? DescribeProgressStart() => _progressStartWatch?.DescribeWithClipObservation();
        internal NativePlaybackStockSourceHub.DestinationStartInformation? ReadProgressStart()
            => _progressStartWatch is { DisarmRequested: false } watch ? watch.Read() : null;

        internal void RememberUnloadedDestination(NativePlaybackDestinationClip.MissingReference reason)
        {
            if (!_disposed && !_retainedForObservation && _thread == Environment.CurrentManagedThreadId)
                _missingDestinationAtEntry = reason;
        }

        internal bool TryTakeDestinationRetry(Func<bool> isCurrent,
            Func<NativePlaybackStockSourceHub.DestinationStartInformation?> readProgressStart,
            out NativePlaybackDestinationClip.MissingReference? missing, out string? reason)
        {
            reason = null;
            missing = null;
            if (_disposed || !_retainedForObservation || _thread != Environment.CurrentManagedThreadId) return false;
            // A consumed entry failure is never retried from another callback or a later pump.
            missing = _missingDestinationAtEntry;
            _missingDestinationAtEntry = null;
            if (missing is null) return false;
            if (!isCurrent() || _destination is not null || !DestinationGraphOpen())
            {
                reason = "The same returned destination graph is no longer open.";
                return false;
            }
            var timing = readProgressStart();
            if (DestinationRetryWindowOpen(timing)) return true;
            reason = timing is { } value
                ? $"The exact Progress.Start watch cannot prove zero entries. {value.DescribeTiming()}"
                : "The exact Progress.Start watch is unavailable.";
            return false;
        }

        internal bool DestinationRetryWindowOpen(NativePlaybackStockSourceHub.DestinationStartInformation? timing)
            // Start can call into Progress before returning. The live passive watch must prove zero entries.
            => !_disposed && _retainedForObservation && _thread == Environment.CurrentManagedThreadId
                && timing is { Status: NativePlaybackStockSourceHub.DestinationStartStatus.Watching,
                    Reason: NativePlaybackStockSourceHub.DestinationStartReason.None, Count: 0, Enumerator: 0 }
                && DestinationGraphOpen();

        internal bool TryRegisterDestination(NativePlaybackStockClockRouter route, out string? reason,
            Action<string> reportOutcome, Func<bool>? stillBeforeProgressStart = null, bool allowLoadingObject = false)
        {
            var informationClass = _api.ObjectClass(_information.Target);
            _api.RequireInstanceFieldLayout(informationClass, "levelOver", "System.Boolean", 0xC0);
            _api.RequireInstanceFieldLayout(informationClass, "crashed", "System.Boolean", 0xC1);
            if (!DestinationGraphOpen())
            {
                reason = "The actual destination graph ended before registration.";
                return false;
            }
            var clip = NativePlaybackDestinationClip.Capture(_api, _progress, allowLoadingObject);
            try
            {
                _destination = route.RegisterDestinationInitialization(PriorRun, _progress, _information.Target.ToInt64(), clip, out reason,
                    stillBeforeProgressStart, reportOutcome);
                return _destination is not null;
            }
            finally { if (_destination is null) clip.Dispose(); }
        }
        internal bool DestinationCancelled() => _destination is not null && !DestinationGraphOpen();
        internal void MatchDestination(GameEventState.PlaybackRunAssociation run)
        { if (_destination is not null && DestinationGraphOpen()) _destination.TryAssociate(run); }
        internal string? DescribeDestination() => _destination?.Describe();

        private bool DestinationGraphOpen() => MatchesRetainedGraph()
            && !_api.Read<bool>(_information.Target, "levelOver") && !_api.Read<bool>(_information.Target, "crashed");
        internal GameEventState.PlaybackRunAssociation PriorRun { get; }
        internal long BeforeTicks { get; }
        internal long ReturnedTicks { get; private set; }

        private LevelStartEvidence(NativeRuntime api, NativeRuntime.RootHandle level, NativeRuntime.RootHandle information,
            NativeRuntime.RootHandle progress, GameEventState.PlaybackRunAssociation priorRun, long beforeTicks)
            => (_api, _level, _information, _progress, PriorRun, BeforeTicks) = (api, level, information, progress, priorRun, beforeTicks);

        internal static LevelStartEvidence Capture(NativeRuntime api, IntPtr self, IntPtr levelClass, IntPtr informationClass,
            IntPtr progressClass, GameEventState.PlaybackRunAssociation priorRun)
        {
            var before = Stopwatch.GetTimestamp();
            var level = api.RetainExactObject(self, levelClass);
            NativeRuntime.RootHandle? information = null, progress = null;
            try
            {
                information = api.RetainExactObject(api.Read<IntPtr>(level.Target, "levelInformation"), informationClass);
                progress = api.RetainExactObject(api.Read<IntPtr>(information.Target, "progressControl"), progressClass);
                var evidence = new LevelStartEvidence(api, level, information, progress, priorRun, before);
                if (!evidence.MatchesRetainedGraph()) throw new InvalidOperationException("The actual Start receiver has a different Progress graph.");
                return evidence;
            }
            catch
            {
                try { progress?.Dispose(); }
                finally { try { information?.Dispose(); } finally { level.Dispose(); } }
                throw;
            }
        }

        internal bool TryRetainForObservation()
        {
            if (_disposed || _retainedForObservation || _thread != Environment.CurrentManagedThreadId || !MatchesRetainedGraph()) return false;
            ReturnedTicks = Stopwatch.GetTimestamp();
            _retainedForObservation = true;
            return true;
        }

        internal bool Matches(GameEventState.PlaybackRunAssociation run)
        {
            if (_disposed || !_retainedForObservation || _thread != Environment.CurrentManagedThreadId
                || run.RunId == PriorRun.RunId || run.SessionId != PriorRun.SessionId || run.Information != _information.Target.ToInt64()) return false;
            run.VerifyHostCurrent();
            using var controller = _api.RetainExactObject(new(run.Controller), _api.Class("Assembly-CSharp.dll", "", "NormalModeInLevelController"));
            var matches = _api.Read<IntPtr>(controller.Target, "LevelInformation") == _information.Target && MatchesRetainedGraph();
            run.VerifyHostCurrent();
            return matches;
        }

        private bool MatchesRetainedGraph()
            => _api.Read<IntPtr>(_level.Target, "levelInformation") == _information.Target
            && _api.Read<IntPtr>(_information.Target, "progressControl") == _progress.Target
            && _api.Read<IntPtr>(_progress.Target, "levelInformation") == _information.Target;

        public void Dispose() { if (!_retainedForObservation) Release(); }

        internal void Release()
        {
            if (_disposed) return;
            _disposed = true;
            // The group retains its independent Progress root until disarm is
            // acknowledged, including when an original call has yet to return.
            try { _destination?.CancelUnmatched(); _progressStartWatch?.TryDisarm(); }
            finally
            {
                try { _progress.Dispose(); }
                finally { try { _information.Dispose(); } finally { _level.Dispose(); } }
            }
        }
    }
}
