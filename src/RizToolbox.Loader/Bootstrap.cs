using System.Diagnostics;
using RizToolbox.Adapter;
using RizToolbox.Core.Diagnostics;
using RizToolbox.Runtime;
using RizToolbox.Sdk;

namespace RizToolbox.Loader;

public static class Bootstrap
{
    private static RuntimeBridge? _bridge;
    private static ToolboxHost? _host;
    private static RuntimeStartupStatus? _startup;
    private static int _started;
    internal static string GameRoot => Path.GetDirectoryName(Environment.ProcessPath!)!;
    internal static string DataRoot => Path.Combine(GameRoot, "BepInEx", "RizToolbox");

    // Explicit diagnostic checks can wait for a receipt. Bootstrap and Unity never do.
    internal static LatestDiagnosticWaitResult WaitForStartupStatus(TimeSpan timeout) =>
        (_startup ?? throw new InvalidOperationException("Startup status is not initialized.")).WaitForLatest(timeout);

    public static void Start()
    {
        if (Interlocked.CompareExchange(ref _started, 1, 0) != 0) return;
        var elapsed = Stopwatch.StartNew();
        var managedStartedAtUtc = DateTimeOffset.UtcNow;
        Directory.CreateDirectory(DataRoot);
        var configuration = RuntimeConfiguration.Load(Path.Combine(DataRoot, "runtime.json"));
        var log = new StructuredDiagnosticLogger(new DiagnosticOptions(Path.Combine(DataRoot, "diagnostics"))
        {
            TextLogPath = Path.Combine(DataRoot, "toolbox.log"),
            MinimumLevel = configuration.MinimumLogLevel
        });
        var startup = _startup = new RuntimeStartupStatus(DataRoot, configuration, log, elapsed, managedStartedAtUtc);
        AppDomain.CurrentDomain.ProcessExit += (_, _) =>
        {
            // The status writer has a 250 ms drain budget and may still log a write failure.
            try { startup.Dispose(); }
            finally { log.Dispose(); }
        };
        try
        {
            if (configuration.ConfigurationError is { } error)
                log.Log(LogLevel.Error, error.Message + " " + configuration.ConfigurationDetail);
            log.Log(LogLevel.Info, $"Runtime mode {configuration.Mode}; full tick audit={configuration.FullAuditEachTick}; proof plugins={configuration.EnableProofPlugins}; optional writes={configuration.AllowOptionalWrites}; fixed at startup. {configuration.AssuranceBoundary}");
            var image = FileHash.RetainGameImage(Path.Combine(GameRoot, "GameAssembly.dll"));
            AppDomain.CurrentDomain.ProcessExit += (_, _) => image.Dispose();
            var hash = image.Fingerprint;
            var profile = BuildProfiles.Select(Path.Combine(Path.GetDirectoryName(typeof(Bootstrap).Assembly.Location)!, "profiles"), hash);
            log.Log(LogLevel.Info, $"RizToolbox {typeof(Bootstrap).Assembly.GetName().Version?.ToString(3)} starting; adapter profile {profile.Id}; diagnostic session {log.SessionId}.");
            var tick = profile.Types[profile.TickType];
            startup.AdapterProfileSelected(profile, tick);
            _bridge = new RuntimeBridge(tick.Assembly,
                tick.Namespace, tick.Name, profile.TickMethod, (api, hostTickSequence) =>
                {
                    if (_host is { } host)
                    {
                        host.Tick(hostTickSequence);
                        return;
                    }
                    startup.RunFirstTick(hostTickSequence, () =>
                    {
                        _host = new ToolboxHost(api, profile, log, configuration);
                        log.TryLog(LogLevel.Info, "Unity main-thread host initialized.");
                    }, () => _host!.Tick(hostTickSequence));
                }, log, options: new RuntimeExecutionOptions(configuration.Mode == RuntimeMode.Developer, configuration.FullAuditEachTick),
                measure: sample => _host?.RecordRuntimeEntry(sample), admissionFailed: startup.AdmissionFailed);
            _bridge.Start();
            if (_bridge.IsReady) startup.TransportAttached();
            else startup.TransportUnavailable(_bridge.StartupFailureDetail);
        }
        catch (Exception ex)
        {
            startup.TransportUnavailable(ex.Message);
            log.Log(LogLevel.Error, "当前游戏版本或安装状态不受支持。 Host not started.", ex);
        }
    }
}
