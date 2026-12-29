using System.Diagnostics;
using System.Text.Json;
using RizToolbox.Adapter;
using RizToolbox.Core.Diagnostics;
using RizToolbox.Sdk;

namespace RizToolbox.Loader;

internal sealed class RuntimeStartupStatus : IDisposable
{
    private enum HostState { AwaitingTransport, AwaitingUnity, AdmissionFailed, InitializingHost, HostInitializationFailed, RunningFirstTick, FirstTickFailed, FirstTickReturned }

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };
    private readonly RuntimeConfigurationStatus _configuration;
    private readonly ILogger _log;
    private readonly Stopwatch _elapsed;
    private readonly LatestDiagnosticWriter<StartupCopy> _writer;
    private readonly object _gate = new();
    private long _revision;
    private long? _transportAttachedMs, _firstTickEnteredMs, _hostInitializationStartedMs,
        _hostInitializationCompletedMs, _firstTickReturnedMs;
    private string _installationState = "Pending";
    private HostState _hostState = HostState.AwaitingTransport;
    private long? _firstHostTickSequence;
    private OperationError? _installationError, _hostError;
    private string? _installationDetail, _hostDetail;
    private StartupAdapterProfile? _adapterProfile;

    private sealed record StartupAdapterProfile(string Id, string GameAssemblySha256, string UnityVersion,
        string TickAssembly, string TickNamespace, string TickType, string TickMethod);

    // Wire names stay local to these records so nested runtime, profile and SDK fields retain their casing.
    private sealed record StartupCopy(int schemaVersion, long revision, int processId, DateTimeOffset observedAtUtc,
        RuntimeConfigurationStatus runtime, StartupAdapterProfile? adapterProfile, string installationState,
        string hostState, long? firstHostTickSequence, OperationError? error, string? detail,
        bool optionalWritesAllowedByStartup, bool grantsOperationPermission, StartupTimings timings);
    private sealed record StartupTimings(DateTimeOffset managedStartedAtUtc, long observedMs, long? transportAttachedMs,
        long? firstTickEnteredMs, long? hostInitializationStartedMs, long? hostInitializationCompletedMs,
        long? firstTickReturnedMs, DateTimeOffset? processStartedAtUtc = null);

    private readonly DateTimeOffset _managedStartedAtUtc;

    internal RuntimeStartupStatus(string dataRoot, RuntimeConfiguration configuration, ILogger log)
        : this(dataRoot, configuration, log, null) { }

    internal RuntimeStartupStatus(string dataRoot, RuntimeConfiguration configuration, ILogger log, Func<object, Task>? persist)
        : this(dataRoot, configuration, log, Stopwatch.StartNew(), DateTimeOffset.UtcNow, persist) { }

    internal RuntimeStartupStatus(string dataRoot, RuntimeConfiguration configuration, ILogger log,
        Stopwatch elapsed, DateTimeOffset managedStartedAtUtc, Func<object, Task>? persist = null)
    {
        _configuration = configuration.CaptureStatus();
        _log = log;
        _elapsed = elapsed;
        _managedStartedAtUtc = managedStartedAtUtc;
        var path = Path.Combine(dataRoot, "runtime-startup.json");
        persist ??= snapshot => WriteAsync(path, snapshot);
        // Process inspection can be slow or denied. Only the consumer evaluates it, once, even on failure.
        var processStart = new Lazy<DateTimeOffset?>(() => ReadProcessStart(managedStartedAtUtc));
        _writer = new(async copy =>
        {
            try
            {
                var timings = copy.timings with { processStartedAtUtc = processStart.Value };
                await persist(copy with { timings = timings }).ConfigureAwait(false);
            }
            catch (Exception error)
            {
                Warn(log, error);
                throw; // Preserve the distinction between a completed attempt and a persisted receipt.
            }
        });
        Publish();
    }

    internal void AdapterProfileSelected(AdapterBuildProfile profile, TypeBinding tick)
    {
        lock (_gate)
            _adapterProfile = new(profile.Id, profile.GameAssemblySha256, profile.UnityVersion,
                tick.Assembly, tick.Namespace, tick.Name, profile.TickMethod);
    }

    internal void TransportAttached()
    {
        lock (_gate)
        {
            if (_installationState != "Pending") return;
            _transportAttachedMs = _elapsed.ElapsedMilliseconds;
            _installationState = "Ready";
            if (_hostState == HostState.AwaitingTransport) _hostState = HostState.AwaitingUnity;
            Publish();
        }
    }

    internal void TransportUnavailable(string? detail)
    {
        lock (_gate)
        {
            if (_installationError is not null || IsTerminal) return;
            _installationState = "Unavailable";
            _installationError = new(ErrorCode.CapabilityUnavailable, "当前游戏版本或安装状态不受支持。");
            _installationDetail = detail;
            Publish();
        }
    }

    internal void AdmissionFailed(Exception error)
    {
        lock (_gate)
        {
            if (_firstHostTickSequence.HasValue || _installationError is not null || _hostState == HostState.AdmissionFailed) return;
            RecordHostFailure(HostState.AdmissionFailed, ErrorCode.CapabilityUnavailable, "首个 Unity Tick 未通过运行时检查。", error);
        }
    }

    internal void RunFirstTick(long sequence, Action initialize, Action tick)
    {
        var enteredMs = _elapsed.ElapsedMilliseconds;
        lock (_gate)
        {
            if (_firstHostTickSequence.HasValue || _installationError is not null || _hostState == HostState.AdmissionFailed) return;
            _firstHostTickSequence = sequence;
            _firstTickEnteredMs = enteredMs;
            _hostState = HostState.InitializingHost;
            _hostInitializationStartedMs = _elapsed.ElapsedMilliseconds;
            Publish();
        }

        try { initialize(); }
        catch (Exception error)
        {
            lock (_gate) RecordHostFailure(HostState.HostInitializationFailed, ErrorCode.InternalError, "宿主初始化失败。", error);
            throw;
        }
        lock (_gate)
        {
            _hostInitializationCompletedMs = _elapsed.ElapsedMilliseconds;
            _hostState = HostState.RunningFirstTick;
            Publish();
        }

        try { tick(); }
        catch (Exception error)
        {
            lock (_gate) RecordHostFailure(HostState.FirstTickFailed, ErrorCode.InternalError, "宿主首个 Tick 未正常返回。", error);
            throw;
        }
        lock (_gate)
        {
            _firstTickReturnedMs = _elapsed.ElapsedMilliseconds;
            _hostState = HostState.FirstTickReturned;
            Publish();
        }
    }

    private void RecordHostFailure(HostState state, ErrorCode code, string message, Exception error)
    {
        _hostState = state;
        _hostError = new(code, message);
        try { _hostDetail = error.Message; } catch { _hostDetail = message; }
        Publish();
    }

    // A callback can finish before Start reports attachment. Keep both halves of that race,
    // including a tick already in progress when the transport announces a failure.
    private bool IsTerminal => _installationState == "Unavailable"
        ? _hostState is not (HostState.InitializingHost or HostState.RunningFirstTick)
        : _installationState == "Ready" && _hostState is HostState.AdmissionFailed or HostState.HostInitializationFailed
            or HostState.FirstTickFailed or HostState.FirstTickReturned;

    private void Publish()
    {
        try
        {
            var copy = new StartupCopy(1, ++_revision, Environment.ProcessId, DateTimeOffset.UtcNow,
                _configuration, _adapterProfile, _installationState, _hostState.ToString(), _firstHostTickSequence,
                _installationError ?? _hostError, _installationError is null ? _hostDetail : _installationDetail,
                optionalWritesAllowedByStartup: _installationState == "Ready"
                    && _hostState == HostState.FirstTickReturned && _configuration.AllowOptionalWrites,
                grantsOperationPermission: false,
                timings: new(_managedStartedAtUtc, _elapsed.ElapsedMilliseconds, _transportAttachedMs,
                    _firstTickEnteredMs, _hostInitializationStartedMs, _hostInitializationCompletedMs, _firstTickReturnedMs));
            _writer.Publish(copy.revision, copy, terminal: IsTerminal);
        }
        catch (Exception error) { Warn(_log, error); }
    }

    private static DateTimeOffset? ReadProcessStart(DateTimeOffset managedStart)
    {
        try
        {
            using var process = Process.GetCurrentProcess();
            DateTimeOffset started = process.StartTime.ToUniversalTime();
            return started > DateTimeOffset.UnixEpoch && started <= managedStart ? started : null;
        }
        catch { return null; }
    }

    private static async Task WriteAsync(string path, object copy)
    {
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            await File.WriteAllTextAsync(temporary, JsonSerializer.Serialize(copy, Json)).ConfigureAwait(false);
            await HostMailboxSnapshot.PublishAsync(temporary, path).ConfigureAwait(false);
        }
        catch
        {
            try { File.Delete(temporary); } catch { }
            throw;
        }
    }

    private static void Warn(ILogger log, Exception error)
    {
        try { log.Log(LogLevel.Warning, "Cannot write runtime startup status.", error); } catch { }
    }

    internal LatestDiagnosticWriterSnapshot GetWriterSnapshot() => _writer.GetSnapshot();
    internal LatestDiagnosticWaitResult WaitForLatest(TimeSpan timeout) =>
        _writer.WaitThrough(GetWriterSnapshot().LastPublished, timeout);

    public void Dispose() => _writer.Dispose();
}
