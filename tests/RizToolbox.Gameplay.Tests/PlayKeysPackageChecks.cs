using System.Diagnostics;
using System.Reflection;
using RizToolbox.Adapter;
using RizToolbox.Core;
using RizToolbox.Core.Input;
using RizToolbox.Hosting;
using RizToolbox.Sdk;

internal static class PlayKeysPackageChecks
{
    internal static int Run(string directory)
    {
        static void Check(bool ok, string reason)
        {
            if (!ok) throw new InvalidOperationException(reason);
        }

        using var loaded = PluginPackageLoader.LoadDirectory(directory, new Logger());
        Check(loaded.Diagnostics.Count == 0, "PlayKeys package validation failed.");
        var plugin = loaded.Plugins.Single();
        var id = plugin.Manifest.Id;
        Check(id == "sample.play-keys", "Unexpected mod ID.");
        // Verify the packaged clock guard without a real minute-long stall or a production clock override.
        var delay = plugin.GetType().GetMethod("RetryElapsedMilliseconds", BindingFlags.Static | BindingFlags.NonPublic)!
            .CreateDelegate<Func<long, long, int?>>();
        long now = Stopwatch.GetTimestamp(), limit = now + 60 * Stopwatch.Frequency;
        Check(delay(now, now) == 0 && delay(now, now + 9 * Stopwatch.Frequency) == 9000 &&
            delay(now, limit) == 60000 && delay(now, limit + 1) is null && delay(now, now - 1) is null,
            "The retry delay must be measured on the request clock within the observation window.");
        bool associated = true;
        using var f = new Fixture(values:true, matchesCurrentGameplayRun: (_, _, _, _) => associated);
        var registry = new CapabilityRegistry(new("test","test","test","test"));
        var log = new KeyLog();
        var events = new EventHub(log);
        var runs = new GameEventState();
        runs.BindPublisher(events, change => events.Publish(change));
        runs.SetAvailability(scenes:true, runs:true, pause:true);
        runs.Scene("NormalMode");
        long graph = 0;
        const string chart = "chart.Sample.EZ";
        const string local = "riztoolbox.local/sample.local-library/tide-signal/chart/easy";
        const string privatePath = @"C:\songs\custom.chart";
        string retryPrefix = "";
        int presses = 0, acceptedRetry = 0, observedRetry = 0;
        using var broker = new InputActionBroker(f.Main,log);
        using var host = new PluginHost(registry,f.Main,events,log);
        registry.RegisterScoped<IInputActionService>(UiInputCapabilityIds.Actions,c => new Keys(broker,c.PluginId));
        registry.RegisterScoped<IGameplayControlService>(GameplayCapabilityIds.Controls,f.Service.ControlsForPlugin);
        Check(host.Register(plugin).Success,"PlayKeys registration failed.");
        long time = 0;
        void Frame()
        {
            f.SampleControls();
            events.Publish(new FrameUpdate(++time));
        }
        void Key(string name) => broker.Dispatch(new[] { new InputBinding(InputDeviceKind.Keyboard,name) },InputActionContext.Gameplay);
        var requests = new HashSet<Guid>();
        string Accept(string key, GameplayControlAction action)
        {
            string expected = $"key={key} action={action} run={f.Lifecycle!.RunId} request=";
            const string suffix = " stage=accepted";
            Key(key);
            string line = log.Take();
            Check(line.StartsWith(expected, StringComparison.Ordinal) && line.EndsWith(suffix, StringComparison.Ordinal) &&
                line.Length == expected.Length + 32 + suffix.Length &&
                Guid.TryParseExact(line[expected.Length..^suffix.Length], "N", out var request) &&
                request != Guid.Empty && requests.Add(request), $"Invalid or repeated request: {line}");
            if (action == GameplayControlAction.Retry)
            {
                retryPrefix = $"retry request={line[expected.Length..^suffix.Length]} run={f.Lifecycle!.RunId}";
                string origin = runs.RunId == f.Lifecycle!.RunId
                    ? $"session={runs.SessionId} revision={runs.Revision} chart={(runs.ChartId is chart or local ? runs.ChartId : "-")}"
                    : "session=- revision=- chart=-";
                log.Expect($"{retryPrefix} stage=bound paused=True levelOver=False {origin}");
                acceptedRetry = ++presses;
                log.Expect($"F7 诊断 #{acceptedRetry} 请求已受理，等待回执。" +
                    (runs.RunId == f.Lifecycle!.RunId ? "" : "无法跟踪新局。"));
            }
            Check(log.Empty, "Acceptance was reported as completion inside the input callback.");
            return line[..^suffix.Length];
        }
        void Press(string key, GameplayControlAction action, string immediate = "True", Action? beforeFrame = null)
        {
            int before=f.Backend.Dispatches.Count;
            string accepted = Accept(key, action);
            Key(key);
            string repeated = key == "F6" ? "Toggle" : "Retry";
            log.Expect($"key={key} action={repeated} run=- request=- stage=ignored reason=Pending error=-");
            if (key == "F7") log.Expect($"F7 诊断 #{++presses} 已忽略，上一项操作仍在处理。");
            Check(f.Backend.Dispatches.Count == before,"Action ran inside the key callback.");
            f.Service.PumpControlCommand();
            f.Service.PumpControlCommand();
            Check(log.Empty, "A receipt was emitted outside FrameUpdate.");
            beforeFrame?.Invoke();
            Frame();
            log.Expect($"{accepted} stage=completed state=Succeeded dispatched=True immediate={immediate} error=-");
            // The later ignored press has a different number. A start can precede this receipt.
            if (key == "F7") log.Expect($"F7 诊断 #{acceptedRetry} 已确认派发，" +
                (observedRetry == acceptedRetry ? "已观察到新局。" : "尚未确认新局。"));
            Check(log.Empty, "The command produced duplicate receipts.");
            Check(f.Backend.Dispatches.Count == before + 1 && f.Backend.Dispatches.Last() == action,
                $"Expected exactly one {action} dispatch.");
            Check(f.Controls.GetState().Value?.CurrentOwner is null,"A completed hotkey retained control.");
        }

        for (int i=0;i<20;i++)
        {
            // First activation has no lifecycle provider. Later ones use the real scoped adapter.
            if (i == 1) registry.RegisterScoped<IGameLifecycleService>(GameLifecycleCapabilityIds.Lifecycle, runs.ForPlugin);
            if (i > 0)
            {
                runs.Controller(++graph, true, false, i switch { 5 => privatePath, 11 or 12 or 13 => local, _ => chart });
                f.Lifecycle = runs.LifecycleSnapshot();
            }
            presses = acceptedRetry = observedRetry = 0;
            Check(host.Enable(id).Success,"Cannot enable PlayKeys.");
            Frame();
            Check(broker.GetBindings().Count==2,"Expected one binding per key.");
            Check(log.Empty, "A previous activation delivered a stale receipt.");
            int before=f.Backend.Dispatches.Count;
            using (broker.PushFocus("tester","modal",true,()=>true)) Key("F6");
            Check(log.Empty, "Modal focus did not intercept the key.");
            Key("F7"); // Original retry is available only in the pause menu.
            log.Expect($"key=F7 action=Retry run={f.Lifecycle!.RunId} request=- stage=rejected error=InvalidGameState");
            log.Expect($"F7 诊断 #{++presses} 请求被拒绝，请在暂停菜单中重试。");
            f.Service.PumpControlCommand();
            Check(before==f.Backend.Dispatches.Count,"Modal input or playing retry reached the game.");
            if (i == 0)
            {
                string stale = Accept("F6", GameplayControlAction.Pause);
                f.Backend.ControllerIdentity++;
                f.Lifecycle = f.Lifecycle! with { RunId = Guid.NewGuid().ToString("N") };
                f.Service.PumpControlCommand();
                Frame();
                log.Expect($"{stale} stage=completed state=Rejected dispatched=- immediate=- error=TargetExpired");
                Check(before == f.Backend.Dispatches.Count, "A stale pause reached the replacement controller.");
            }
            if (i == 1)
            {
                // Lose the original run inside Retry, before a run-bound receipt can be issued.
                Press("F6", GameplayControlAction.Pause);
                string retry = Accept("F7", GameplayControlAction.Retry);
                f.Backend.OnDispatch = () => associated = false;
                f.Service.PumpControlCommand();
                f.Backend.OnDispatch = null;
                f.Service.PumpControlCommand();
                Check(log.Empty, "The unassociated retry was reported before FrameUpdate.");
                Frame();
                log.Expect($"{retry} stage=completed state=Unknown dispatched=- immediate=- error=TargetExpired");
                log.Expect($"F7 诊断 #{acceptedRetry} 派发结果未知，尚未确认新局。");
                Key("F6");
                log.Expect("key=F6 action=Toggle run=- request=- stage=ignored reason=StateUnavailable error=TargetExpired");
                associated = true;
                f.Backend.Paused = false;
                f.Backend.Playing = true;
                runs.Controller(++graph, true, false, chart);
                f.Lifecycle = runs.LifecycleSnapshot();
                Frame();
                Check(log.Empty && f.Backend.Dispatches.Count == before + 2 &&
                    f.Backend.Dispatches.Last() == GameplayControlAction.Retry,
                    "The unassociated retry was missing, repeated or reported against the next run.");
                before = f.Backend.Dispatches.Count;
            }
            Press("F6",GameplayControlAction.Pause);
            // During a stock countdown Resume has returned but playback has not started.
            f.Backend.ResumeDeferred = i == 0;
            Press("F6", GameplayControlAction.Resume, f.Backend.ResumeDeferred ? "False" : "True");
            if (f.Backend.ResumeDeferred)
            {
                f.Backend.Playing = true;
                Frame();
                Check(log.Empty, "Playback starting later duplicated the resume receipt.");
            }
            Press("F6",GameplayControlAction.Pause);
            if (i == 6) runs.Controller(++graph, true, false, chart); // Control sample and lifecycle disagree.
            void NextRun(bool expect)
            {
                string nextChart = i switch
                {
                    2 => "chart.Sample.ez",
                    5 => privatePath,
                    11 => local,
                    12 => local.Replace("/easy", "/hard"),
                    13 => local.Replace("tide-signal", ".."),
                    _ => chart
                };
                if (i == 11)
                {
                    // Stock LOCAL retry ends the previous run and crosses two scenes before playback.
                    var token = runs.CaptureCancellationToken(graph);
                    Check(token is not null && runs.AbortFromVerifiedCallback(token, "LOCAL paused Retry"),
                        "The previous LOCAL run did not retire.");
                    runs.Scene("LocalTransition");
                    runs.Scene("NormalMode");
                    Check(log.Empty, "A retry was attributed to run retirement or scene activation.");
                }
                runs.ControllerUnavailable(); // A controller gap and loading snapshot are not starts.
                runs.Controller(++graph, false, false, nextChart);
                Check(log.Empty, "Retry was linked to loading.");
                Check(runs.Controller(graph, true, false, nextChart) is not null, "Missing test run start.");
                if (expect)
                {
                    string prefix = $"{retryPrefix} stage=observed session={runs.SessionId} revision={runs.Revision} " +
                        $"nextRun={runs.RunId} nextRunMs=";
                    string suffix = $" chart={(i is 5 or 13 ? "-" : nextChart)}";
                    string line = log.Take();
                    int ms = 0;
                    Check(line.StartsWith(prefix, StringComparison.Ordinal) && line.EndsWith(suffix, StringComparison.Ordinal)
                        && int.TryParse(line[prefix.Length..^suffix.Length], out ms) && ms is >= 0 and <= 60000,
                        $"Unexpected new run observation: {line}");
                    observedRetry = acceptedRetry;
                    string match = i switch { 2 or 12 => "异谱", 5 or 13 => "谱面未知", _ => "同谱" };
                    log.Expect($"F7 诊断 #{observedRetry} 请求后 {ms} 毫秒观察到新局（{match}）。画面和声音需另行确认。");
                }
                runs.Controller(++graph, true, false, chart);
                Check(log.Empty, "Unbound or repeated start was attributed to a retry.");
                f.Lifecycle = runs.LifecycleSnapshot();
            }
            Press("F7", GameplayControlAction.Retry, "-", () =>
            {
                if (i is 8 or 10 or 19) return; // Remain paused for a second accepted retry.
                f.Backend.Paused = false;
                f.Backend.Playing = true;
                switch (i)
                {
                    case 2: case 7: return; // Delay until the receipt or a subsequent command.
                    // The key arrived on the first frame after a long stall. The frame
                    // clock jumps, but this request is only milliseconds old.
                    case 3: time += 61; return;
                    case 4:
                        runs.SetAvailability(runs:false);
                        runs.SetAvailability(runs:true);
                        break;
                    case 9: case 14:
                        // Replaying another session or a future revision of this one
                        // cannot take the place of a start observed in the game.
                        var replay = runs.LifecycleSnapshot() with
                        {
                            SessionId = i == 9 ? Guid.NewGuid().ToString("N") : runs.SessionId,
                            Revision = runs.Revision + 1,
                            RunId = Guid.NewGuid().ToString("N")
                        };
                        events.Publish(new GameLifecycleChange(GameLifecycleChangeKind.RunStarted, RunLifecyclePhase.Loading,
                            replay, new(DateTimeOffset.UtcNow, LifecycleObservationSource.SampledGameState, 250, "test replay")));
                        Check(log.Empty, "A replayed event was reported as a live run.");
                        break;
                }
                NextRun(i is not (0 or 4 or 6));
            });
            if (i is 2 or 3) { NextRun(true); Frame(); } // Start after the receipt.
            if (i is 8 or 10 or 19)
            {
                string second = Accept("F7", GameplayControlAction.Retry);
                if (i == 10)
                {
                    f.Backend.ControllerIdentity++;
                    f.Service.PumpControlCommand();
                    Frame();
                    log.Expect($"{second} stage=completed state=Rejected dispatched=- immediate=- error=TargetExpired");
                    log.Expect($"F7 诊断 #{acceptedRetry} 执行被拒绝，尚未确认新局。");
                }
                if (i == 19)
                {
                    f.Service.Dispose(); // Cancel the queued command while the mod still receives lifecycle events.
                    events.Publish(new FrameUpdate(++time));
                    log.Expect($"{second} stage=completed state=Cancelled dispatched=- immediate=- error=Cancelled");
                    log.Expect($"F7 诊断 #{acceptedRetry} 请求已取消，尚未确认新局。");
                }
                NextRun(i == 8); // Only the most recent retry may be observed, until a non-success receipt.
                f.Backend.Paused = false;
                f.Backend.Playing = true;
            }
            else Accept("F6", GameplayControlAction.Pause);
            if (i == 7) NextRun(false); // A later accepted command superseded the watch.
            Check(host.Disable(id).Success,"Disable failed.");
            f.Service.PumpControlCommand();
            if (i == 19) events.Publish(new FrameUpdate(++time));
            else Frame();
            Check(log.Empty, "A disabled mod delivered a queued command receipt.");
            Check(f.Backend.Dispatches.Count==before+4 && broker.GetBindings().Count==0,"Unloaded mod left work behind.");
        }
        Check(f.Backend.Dispatches.Count == 82 && requests.Count == 103, "Unexpected PlayKeys request or dispatch count.");
        Console.WriteLine("PASS Creator PlayKeys: 20 scopes, 82 queued dispatches (81 succeeded, 1 unknown), request IDs, rejection, countdown, focus and shutdown.");
        return 0;
    }

    private sealed class KeyLog : ILogger
    {
        private const string Prefix = "[sample.play-keys] PlayKeys ";
        private const string RetryPrefix = "[sample.play-keys] PlayKeysRetry ";
        private const string Owner = "[sample.play-keys] ";
        private readonly Queue<string> _events = new();
        internal bool Empty => _events.Count == 0;
        public void Log(LogLevel level, string message, Exception? exception = null)
        {
            if (level == LogLevel.Info && message.StartsWith(Prefix, StringComparison.Ordinal))
                _events.Enqueue(message[Prefix.Length..]);
            if (level == LogLevel.Info && message.StartsWith(RetryPrefix, StringComparison.Ordinal))
                _events.Enqueue("retry " + message[RetryPrefix.Length..]);
            if (level == LogLevel.Info && message.StartsWith(Owner + "F7 诊断 ", StringComparison.Ordinal))
                _events.Enqueue(message[Owner.Length..]);
        }
        internal string Take() => _events.TryDequeue(out var line) ? line :
            throw new InvalidOperationException("Missing PlayKeys event.");
        internal void Expect(string expected)
        {
            string actual = Take();
            if (actual != expected) throw new InvalidOperationException($"Expected '{expected}', received '{actual}'.");
        }
    }

    private sealed class Keys : IInputActionService
    {
        private readonly InputActionBroker _broker;
        private readonly string _id;
        internal Keys(InputActionBroker broker,string id) => (_broker,_id)=(broker,id);
        public IReadOnlyList<InputDeviceInfo> GetDevices() =>
            new[] { new InputDeviceInfo(InputDeviceKind.Keyboard,InputSupport.RuntimeAvailable,"fixture",null) };
        public IReadOnlyList<InputBindingOwner> GetBindings() => _broker.GetBindings();
        public IReadOnlyList<InputFocusInfo> GetFocusStack() => _broker.GetFocusStack();
        public Result<IInputActionHandle> Register(InputActionDefinition definition, Action<InputActionEvent> callback)
            => _broker.Register(_id,_id,definition,callback,()=>true);
    }
}
