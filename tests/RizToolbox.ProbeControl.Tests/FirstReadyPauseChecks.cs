using LiveN2;
using RizToolbox.Sdk;

internal static class FirstReadyPauseChecks
{
    internal static void Run()
    {
        const string chart = "chart.PastelLines.RekuMochizuki.0.EZ";
        var arg = FirstReadyPause.Argument + chart;
        var start = new RunStarted("run-A", chart) { SessionId = "stock", SceneGeneration = 4 };
        var now = DateTimeOffset.UnixEpoch;
        FirstReadyPause Arm() => FirstReadyPause.FromArguments(new[] { arg }, (_, _) => { })!;
        void Require(bool ok) { if (!ok) throw new InvalidOperationException("Unexpected first-Pause dispatch."); }

        var action = new GameplayControlAvailability(GameplayControlAction.Pause, true, "stock") { StateReadiness = Result.Ok() };
        var state = new GameplayControlSnapshot(7, "run-A", true, true, true, true, false, false, false, false,
            new[] { action }, Array.Empty<GameplayModification>());
        var observed = new GameplayControlObservationSnapshot(2, state, state.Operations) { HostTickSequence = 8 };
        var controls = new ControlService();
        var intent = Arm();
        void Observe(GameplayControlObservationSnapshot snapshot) => intent.Observe(snapshot, controls, default, () => now);
        Require(FirstReadyPause.FromArguments(Array.Empty<string>(), (_, _) => { }) is null);
        Require(FirstReadyPause.FromArguments(new[] { arg, arg }, (_, _) => { }) is null);
        Observe(observed);
        intent.OnStart(start, now);
        Observe(observed with { State = state with { ObservedRunId = "older" } });
        var waiting = new[] { action with { StateReadiness = null } };
        Observe(observed with { Operations = waiting, State = state with { Operations = waiting } });
        Require(controls.Acquires == 0);
        controls.OnAcquire = () => Observe(observed);
        Observe(observed);
        Observe(observed);
        Require(controls.Acquires == 1 && controls.Lease.Disposes == 1 && controls.Lease.Requests.Single()
            == new GameplayControlRequest(GameplayControlAction.Pause, 7, "run-A"));

        foreach (var reason in new[] { "wrong-chart", "ended", "expired", "withdrawn-during-acquire", "replaced-generation", "already-paused" })
        {
            intent = Arm(); controls = new ControlService();
            if (reason == "wrong-chart") intent.OnStart(start with { ChartId = "another-chart" }, now);
            intent.OnStart(start, now);
            if (reason == "ended") intent.Stop("finished");
            if (reason == "expired") now = now.AddMinutes(2);
            if (reason == "withdrawn-during-acquire") controls.OnAcquire = () => intent.Stop("scene changed");
            if (reason == "replaced-generation") controls.Lease.Generation = 8;
            if (reason == "already-paused") Observe(observed with { State = state with { Paused = true } });
            Observe(observed); Observe(observed);
            Require(controls.Lease.Requests.Count == 0 && controls.Lease.Disposes == controls.Acquires);
        }
    }
}
