using System.Text.Json;
using RizToolbox.Hosting;
using RizToolbox.Sdk;

namespace RizToolbox.Creator;

internal static partial class Program
{
    private static string Data(string game, string relative) => Ordinary(Path.Combine(game, "BepInEx", "RizToolbox", relative));

    private static HashSet<string> CheckSdk()
    {
        var manifest = Document(Tool("sdk/sdk-manifest.json"));
        var guide = Document(Tool("sdk/sdk-contracts.json"));
        var name = $"RizToolbox.Sdk.{SdkInfo.Version}.nupkg";
        var hash = Hash(Tool("sdk/" + name));
        Require(manifest.GetProperty("package").GetString() == name &&
            manifest.GetProperty("sha256").GetString() == hash &&
            guide.GetProperty("guideSha256").GetString() == SdkCapabilityGuide.Sha256 &&
            guide.GetProperty("target").GetString() == SdkCapabilityGuide.Target &&
            guide.GetProperty("sdkVersion").GetString() == SdkInfo.Version.ToString() &&
            guide.GetProperty("packageSha256").GetString() == hash && guide.GetProperty("schemaVersion").GetInt32() == 2,
            "Creator, SDK and capability index differ. Extract one complete Creator package.");
        var known = guide.GetProperty("capabilities").EnumerateArray().Where(c =>
            c.TryGetProperty("service", out var service) && !string.IsNullOrEmpty(service.GetString())).Select(c =>
            c.GetProperty("id").GetString()!).ToHashSet(StringComparer.Ordinal);
        Require(known.SetEquals(SdkCapabilityGuide.Entries.Where(x => x.Service != null).Select(x => x.Id)),
            "The Creator capability index differs from the installed SDK.");
        return known;
    }

    private static PluginPackageMetadata CheckMod(string folder, HashSet<string> sdk, string? game)
    {
        var info = PluginPackageLoader.ReadManifest(Ordinary(Path.Combine(folder, "plugin.json")));
        var m = info.Manifest;
        var name = Path.GetFileName(folder);
        Require(File.Exists(Ordinary(Path.Combine(folder, name + ".csproj"))) &&
            info.EntryAssembly == name + ".dll" && info.EntryType == name + ".Plugin",
            "Expected a Creator project matching the folder name and plugin.json entry.");
        foreach (var note in Installation.PlayerInstaller.CheckModCapabilities(m, game))
            Console.WriteLine(note);
        foreach (var id in m.RequiredCapabilities!)
            Require(sdk.Contains(id), $"Required capability '{id}' is not provided by this SDK.");
        if (game != null) CheckDependencies(m, game);
        else foreach (var dep in m.Dependencies!) Console.WriteLine($"Needs {dep.Id} >= {dep.MinVersion} (use --game to verify).");
        Console.WriteLine($"{m.Id} {m.Version} | SDK {SdkInfo.Version} | {m.RequiredCapabilities!.Count} required, {m.OptionalCapabilities!.Count} optional");
        return info;
    }

    private static void CheckDependencies(PluginManifest m, string game)
    {
        var mods = Data(game, "mods");
        ModInstallPolicy.Check(m, mods, path => Ordinary(path), allowUpdate: true);
    }

    private static string VerifyGame(string game)
    {
        game = Ordinary(game);
        using var stream = typeof(Program).Assembly.GetManifestResourceStream("game-profile.json")!;
        using var profile = JsonDocument.Parse(stream);
        var image = Ordinary(Path.Combine(game, "GameAssembly.dll"));
        Require(File.Exists(image) && Hash(image) == profile.RootElement.GetProperty("gameAssemblySha256").GetString(),
            "GameAssembly.dll does not match Steam 27110683.");
        var loader = Ordinary(Path.Combine(game, "BepInEx/plugins/RizToolbox/RizToolbox.Loader.dll"));
        Require(File.Exists(loader), "Install the matching Player before deploying a mod.");
        var sdk = Ordinary(Path.Combine(Path.GetDirectoryName(loader)!, "RizToolbox.Sdk.dll"));
        Require(File.Exists(sdk) && Hash(sdk) == Hash(Path.Combine(AppContext.BaseDirectory, "RizToolbox.Sdk.dll")),
            "Player and Creator have different SDK builds. Use both downloads from the same release.");
        return game;
    }

    private static void Doctor(string game)
    {
        Console.WriteLine($"Player | Steam 27110683 | {game}");
        var installed = Installation.PlayerInstaller.InspectBuild(game);
        var build = Document(Tool("sdk/player-build.json"));
        Require(build.GetProperty("schemaVersion").GetInt32() == 1 &&
            build.GetProperty("targetSteamBuildId").GetInt32() == 27110683 &&
            build.GetProperty("sdkVersion").GetString() == SdkInfo.Version.ToString() &&
            build.GetProperty("packageSha256").GetString() == Document(Tool("sdk/sdk-manifest.json")).GetProperty("sha256").GetString(),
            "Creator 构建记录与 SDK 不一致，请重新解压完整的 Creator。");
        Console.WriteLine($"{installed.Variant} | player.json SHA-256 {installed.Fingerprint}");
        const string host = "BepInEx/plugins/RizToolbox/";
        var hashes = build.GetProperty("runtime");
        var local = installed.Variant == "LOCAL";
        // LOCAL has a separately verified engine and Loader. Only the SDK and
        // the game profile are required to be byte-identical to ordinary Player.
        string[] common = { host + "RizToolbox.Sdk.dll", host + "profiles/steam-27110683.json" };
        var names = local ? common : hashes.EnumerateObject().Select(item => item.Name).ToArray();
        Require(common.All(names.Contains) && (local || names.Contains(host + "RizToolbox.Loader.dll")),
            "Creator 的 Player 构建记录不完整。");
        foreach (var name in names)
        {
            Require(installed.Runtime.TryGetValue(name, out var actual) &&
                hashes.TryGetProperty(name, out var expected) && expected.GetString() == actual,
                $"Player 和 Creator 来自不同构建，请使用同批次的下载。差异文件 {name}");
        }
        Console.WriteLine(local ? "LOCAL 安装记录、SDK 和游戏配置已核对。独立引擎使用 LOCAL 的构建指纹。" :
            "Player 运行时与 Creator 构建记录一致。");
        Console.WriteLine(installed.ObserversInstalled ? "be.789 观察插件已安装，归属与当前 Loader 一致。" : "be.789 观察插件未安装。");
        var startup = StartupSummary(game);
        Console.WriteLine(startup.Summary);
        if (HostOverviewNotice(game, startup.ProcessId) is { } notice) Console.WriteLine(notice);
        else Script("Get-RizCapabilities", "-GameDirectory", game, "-Overview");
    }

    internal static string? HostOverviewNotice(string game, int? startupProcess)
    {
        var path = Data(game, "status.json");
        if (!File.Exists(path)) return "暂无宿主快照，请先从 Steam 启动游戏。";
        // A normal shutdown leaves a final receipt. The live overview rejects that format.
        // Match Get-RizCapabilities' 32 MiB limit and allow the host to replace its snapshot.
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        if (file.Length > 32 * 1024 * 1024) throw new InvalidDataException("宿主快照过大，无法读取概览。");
        using var status = JsonDocument.Parse(file);
        var snapshot = status.RootElement;
        if (snapshot.TryGetProperty("stopped", out var stopped) && stopped.ValueKind == JsonValueKind.True)
            return "最近的快照显示宿主已停止，暂无实时概览。";
        // An exit before the first Unity tick can leave the previous run’s active snapshot on disk.
        if (startupProcess is null || !snapshot.TryGetProperty("processResources", out var process) ||
            process.ValueKind != JsonValueKind.Object || !process.TryGetProperty("processId", out var id) ||
            id.ValueKind != JsonValueKind.Number || !id.TryGetInt32(out var actual) || actual != startupProcess)
            return "无法将宿主快照与最近一次启动的进程匹配，已略过实时概览。请在游戏进入菜单后重试。";
        return null;
    }

    internal static (string Summary, int? ProcessId) StartupSummary(string game)
    {
        (string, int?) unavailable = ("无法读取最近一次启动计时。", null);
        try
        {
            var path = Data(game, "runtime-startup.json");
            if (!File.Exists(path)) return ("暂无启动记录。", null);
            var snapshot = Document(path);
            if (snapshot.GetProperty("schemaVersion").GetInt32() != 1) return unavailable;
            static DateTimeOffset? Utc(JsonElement source, string name)
            {
                if (!source.TryGetProperty(name, out var field) || field.ValueKind != JsonValueKind.String ||
                    !field.TryGetDateTimeOffset(out var value) || value <= DateTimeOffset.UnixEpoch) return null;
                // A timestamp without a zone would silently use the reader's local time.
                var text = field.GetString()!;
                return text.EndsWith('Z') || text.EndsWith("+00:00", StringComparison.Ordinal) ? value : null;
            }
            var pid = snapshot.GetProperty("processId").GetInt32();
            if (pid <= 0 || Utc(snapshot, "observedAtUtc") is not { } observed) return unavailable;
            var header = FormattableString.Invariant(
                $"最近一次启动记录（未确认是否来自当前版本） | PID {pid} | {observed.UtcDateTime:yyyy-MM-dd HH:mm:ss.fff} UTC");
            if (snapshot.TryGetProperty("error", out var error) && error.ValueKind == JsonValueKind.Object)
                header += " | 启动出现错误";
            // Invalid configuration can still produce a successful first Tick without a host error.
            if (snapshot.TryGetProperty("runtime", out var runtime) && runtime.ValueKind == JsonValueKind.Object &&
                runtime.TryGetProperty("IsValid", out var valid) && valid.ValueKind == JsonValueKind.False)
                header += " | 运行配置无效，已关闭可选写入";
            if (!snapshot.TryGetProperty("timings", out var t) || t.ValueKind == JsonValueKind.Null)
                return (header + " | 无分段计时", pid);

            var observedMs = t.GetProperty("observedMs").GetInt64();
            if (observedMs < 0) return unavailable;
            long? Stamp(string key, long? earliest = 0)
            {
                if (!t.TryGetProperty(key, out var field) || field.ValueKind == JsonValueKind.Null) return null;
                var ms = field.GetInt64();
                if (earliest is null || ms < earliest || ms > observedMs) throw new FormatException();
                return ms;
            }
            var entered = Stamp("firstTickEnteredMs");
            var start = Stamp("hostInitializationStartedMs", entered);
            var end = Stamp("hostInitializationCompletedMs", start);
            var returned = Stamp("firstTickReturnedMs", end);
            // The transport may report attachment after the callback has already returned.
            var attached = Stamp("transportAttachedMs");
            long? estimate = null;
            if (Utc(t, "processStartedAtUtc") is { } origin && Utc(t, "managedStartedAtUtc") is { } entry &&
                entry >= origin && entry <= observed)
                estimate = (entry - origin).Ticks / TimeSpan.TicksPerMillisecond;

            static string Ms(long? value) => value.HasValue ? $"{value} ms" : "暂无数据";
            var summary = header + Environment.NewLine +
                $"  系统时间估算  进程启动 → 托管入口 {Ms(estimate)}" + Environment.NewLine +
                $"  单调计时  托管入口 → 宿主首回调 {Ms(entered)} | 宿主初始化 {Ms(end - start)} | 首个 Tick {Ms(returned - end)}" +
                (attached is null ? "" : Environment.NewLine + $"  独立计时  托管入口 → 传输附着 {Ms(attached)}");
            return (summary, pid);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException
            or JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
        {
            return unavailable;
        }
    }
}
