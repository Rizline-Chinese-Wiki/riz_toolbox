using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Text.Json;
using RizToolbox.Core.Diagnostics;
using RizToolbox.Loader;
using static Helpers;

internal static class RuntimeStartupChecks
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);

    internal static JsonElement ReadBootstrap(string root)
    {
        var wait = typeof(Bootstrap).GetMethod("WaitForStartupStatus", BindingFlags.Static | BindingFlags.NonPublic)!;
        return ReadReceipt(root, (LatestDiagnosticWaitResult)wait.Invoke(null, new object[] { Timeout })!);
    }

    private static JsonElement ReadReceipt(string root, LatestDiagnosticWaitResult result)
    {
        Check(result.Completed && result.Persisted && result.Revision > 0 && result.LastWritten == result.Revision,
            $"Startup revision {result.Revision} did not persist: {result.LastError}");
        var status = JsonSerializer.Deserialize<JsonElement>(File.ReadAllBytes(Path.Combine(root, "runtime-startup.json")));
        Check(status.GetProperty("revision").GetInt64() == result.Revision &&
            status.GetProperty("schemaVersion").GetInt32() == 1 &&
            status.GetProperty("processId").GetInt32() == Environment.ProcessId, "Wrong startup receipt on disk.");
        CheckTimings(status);
        return status;
    }

    private static void CheckTimings(JsonElement status)
    {
        var timings = status.GetProperty("timings");
        var managed = timings.GetProperty("managedStartedAtUtc").GetDateTimeOffset();
        var process = timings.GetProperty("processStartedAtUtc");
        var observed = timings.GetProperty("observedMs").GetInt64();
        Check(managed.Offset == TimeSpan.Zero && observed >= 0 &&
            (process.ValueKind == JsonValueKind.Null || process.GetDateTimeOffset() <= managed),
            "Invalid process or managed startup timing.");
        long Stage(string name, bool reached, long minimum = 0)
        {
            var field = timings.GetProperty(name);
            if (!reached)
            {
                Check(field.ValueKind == JsonValueKind.Null, "Invented startup stage " + name);
                return minimum;
            }
            var value = field.GetInt64();
            Check(value >= minimum && value <= observed, "Out-of-order startup stage " + name);
            return value;
        }

        var host = status.GetProperty("hostState").GetString();
        var started = status.GetProperty("firstHostTickSequence").ValueKind == JsonValueKind.Number;
        Stage("transportAttachedMs", status.GetProperty("installationState").GetString() == "Ready");
        var entered = Stage("firstTickEnteredMs", started);
        var initializing = Stage("hostInitializationStartedMs", started, entered);
        var initialized = Stage("hostInitializationCompletedMs",
            host is "RunningFirstTick" or "FirstTickFailed" or "FirstTickReturned", initializing);
        Stage("firstTickReturnedMs", host == "FirstTickReturned", initialized);
    }

    internal static void BlockedWriter()
    {
        var caller = Environment.CurrentManagedThreadId;
        var entered = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var written = new List<JsonElement>();
        using var reporter = new Reporter(persist: async copy =>
        {
            entered.TrySetResult(Environment.CurrentManagedThreadId);
            await release.Task.WaitAsync(Timeout).ConfigureAwait(false);
            written.Add(JsonSerializer.SerializeToElement(copy));
        });
        try
        {
            Check(entered.Task.WaitAsync(Timeout).GetAwaiter().GetResult() != caller, "Startup persisted on its caller.");
            var ticks = 0;
            Action unexpected = () => throw new InvalidOperationException("A competing first tick was admitted.");
            Action initialize = () => Task.Run(() =>
            {
                reporter.Call("TransportAttached");
                reporter.Call("RunFirstTick", 42L, unexpected, unexpected);
                reporter.Call("AdmissionFailed", new InvalidOperationException("late admission failure"));
            }).WaitAsync(Timeout).GetAwaiter().GetResult();
            reporter.Call("RunFirstTick", 41L, initialize, (Action)(() => ticks++));
            var held = reporter.Snapshot;
            var wait = reporter.Wait(TimeSpan.Zero);
            Check(ticks == 1 && held.Closed && held.Running == 1 && held.Queued == 1 && held.Peak == 2 &&
                held.Coalesced == held.Published - 2 && held.Coalesced > 0 && held.LastWritten == 0 &&
                wait.Revision == held.LastPublished && !wait.Completed && !wait.Persisted,
                "The first tick waited on persistence, lost its terminal copy or reported a premature write.");
        }
        finally { release.TrySetResult(true); }

        var done = reporter.Wait(Timeout);
        Check(done.Persisted && written.Count == 2 && written[0].GetProperty("installationState").GetString() == "Pending" &&
            written[0].GetProperty("hostState").GetString() == "AwaitingTransport" &&
            written[0].GetProperty("firstHostTickSequence").ValueKind == JsonValueKind.Null &&
            written[1].GetProperty("revision").GetInt64() == done.Revision &&
            written[1].GetProperty("installationState").GetString() == "Ready" &&
            written[1].GetProperty("hostState").GetString() == "FirstTickReturned" &&
            written[1].GetProperty("firstHostTickSequence").GetInt64() == 41 &&
            written[1].GetProperty("optionalWritesAllowedByStartup").GetBoolean() &&
            !written[1].GetProperty("grantsOperationPermission").GetBoolean(),
            "Blocked persistence did not retain the original pending snapshot and the terminal receipt in order.");
        CheckTimings(written[0]);
        CheckTimings(written[1]);
        var timings = written[1].GetProperty("timings");
        var attached = timings.GetProperty("transportAttachedMs").GetInt64();
        Check(timings.GetProperty("hostInitializationStartedMs").GetInt64() <= attached &&
            attached <= timings.GetProperty("hostInitializationCompletedMs").GetInt64(),
            "Transport attachment was not timed during initialization.");
    }

    internal static void FailedWrite()
    {
        var root = NewRoot();
        var path = Path.Combine(root, "runtime-startup.json");
        Directory.CreateDirectory(path); // Force the real atomic replacement to fail.
        using var reporter = new Reporter(root: root);
        var failed = reporter.Wait(Timeout);
        Check(failed.Completed && !failed.Persisted && failed.LastWritten == 0 && reporter.Snapshot.Failures == 1 &&
            !Directory.EnumerateFiles(root, "*.tmp").Any(), "Failed startup replacement claimed success or left a temporary file.");
        Directory.Delete(path);
        Action initialize = () => reporter.Call("TransportUnavailable", "transport failure");
        reporter.Call("RunFirstTick", 7L, initialize, (Action)(() => { }));
        reporter.Call("TransportAttached");
        var status = reporter.Read();
        Check(reporter.Snapshot.Closed && status.GetProperty("installationState").GetString() == "Unavailable" &&
            status.GetProperty("hostState").GetString() == "FirstTickReturned" &&
            status.GetProperty("detail").GetString() == "transport failure" &&
            !status.GetProperty("optionalWritesAllowedByStartup").GetBoolean(),
            "A failed write or late attachment lost the terminal transport failure.");
    }

    private static string NewRoot() => Path.Combine(AppContext.BaseDirectory, "case-data", "startup-" + Guid.NewGuid().ToString("N"));

    internal sealed class Reporter : IDisposable
    {
        private const BindingFlags Members = BindingFlags.Instance | BindingFlags.NonPublic;
        private static readonly Type ReporterType = typeof(Bootstrap).Assembly.GetType("RizToolbox.Loader.RuntimeStartupStatus", true)!;
        private readonly string _root;
        private readonly StructuredDiagnosticLogger _log;
        private readonly IDisposable _reporter;

        internal Reporter(string configuration = "{}", Func<object, Task>? persist = null, string? root = null)
        {
            _root = root ?? NewRoot();
            Directory.CreateDirectory(_root);
            _log = new StructuredDiagnosticLogger(new DiagnosticOptions(Path.Combine(_root, "diagnostics")));
            var settings = Reflect.Configuration(configuration);
            var args = persist is null ? new object[] { _root, settings, _log } : new object[] { _root, settings, _log, persist };
            _reporter = (IDisposable)Activator.CreateInstance(ReporterType, Members, null, args, null)!;
        }

        internal object? Call(string method, params object[] values)
        {
            try { return ReporterType.GetMethod(method, Members)!.Invoke(_reporter, values); }
            catch (TargetInvocationException error) when (error.InnerException is not null)
            { ExceptionDispatchInfo.Capture(error.InnerException).Throw(); throw; }
        }

        internal LatestDiagnosticWriterSnapshot Snapshot => (LatestDiagnosticWriterSnapshot)Call("GetWriterSnapshot")!;
        internal LatestDiagnosticWaitResult Wait(TimeSpan timeout) => (LatestDiagnosticWaitResult)Call("WaitForLatest", timeout)!;
        internal JsonElement Read() => ReadReceipt(_root, Wait(Timeout));
        public void Dispose() { _reporter.Dispose(); _log.Dispose(); }
    }
}
