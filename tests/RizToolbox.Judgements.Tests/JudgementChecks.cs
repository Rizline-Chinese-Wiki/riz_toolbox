using RizToolbox.Adapter.Judgements;
using RizToolbox.Core;
using RizToolbox.Sdk;
using RizToolbox.Runtime.Hooks;

internal static class JudgementChecks
{
    internal static (string Name, Action Run)[] Registry()
    {
        var tests = new (string Name, Action Run)[] {
            ("All twelve pinned callers select their exact register list or coroutine source", () => {
                var sources = new SourceReader();
                Check(JudgementSourceResolver.Sites.Count == 12 && JudgementSourceResolver.Sites.Select(x => x.ReturnRva).Distinct().Count() == 12);
                Check(JudgementSourceResolver.Sites.Count(x => x.DeltaKind == JudgementDeltaKind.MeasuredTimeDifference) == 4);
                foreach (var site in JudgementSourceResolver.Sites) {
                    var frame = Frame(site); var actual = JudgementSourceResolver.Resolve(site,frame,sources);
                    Check(JudgementSourceResolver.Find(frame.ReturnAddress,0x10000000) == site && actual == new JudgementNoteSourceValue(50,60));
                    Check(JudgementSourceResolver.Find(frame.ReturnAddress+1,0x10000000) is null);
                }
                Check(sources.TapReads == 2 && sources.DragReads == 3 && sources.HoldReads == 2 && sources.OwnerChecks == 12 && sources.NoteChecks == 12);

                var image = NativeFirstInstallImageProfile.FromHash(NativeFirstInstallImageProfile.Steam27110683);
                var sites = JudgementSourceResolver.ForImage(image);
                var expected = new uint[] { 0x3fd860, 0x3fd894, 0x3fe2bb, 0x3fe39a, 0x3fe4a8, 0x3feb3d,
                    0x3ff0bf, 0x3ff3d8, 0x3ff69e, 0x3ff871, 0x402e0c, 0x4034bd };
                Check(sites.Select(site => site.ReturnRva).SequenceEqual(expected));
                var source = new SourceReader();
                foreach (var site in sites)
                {
                    var frame = Frame(site);
                    var original = JudgementSourceResolver.Sites.Single(entry => entry.Id == site.Id);
                    Check(JudgementSourceResolver.Find(Frame(original).ReturnAddress, 0x10000000, sites) is null);
                    Check(JudgementSourceResolver.Find(frame.ReturnAddress, 0x10000000) is null);
                    Check(JudgementSourceResolver.Find(frame.ReturnAddress, 0x10000000, sites) == site
                        && JudgementSourceResolver.Resolve(site, frame, source) == new JudgementNoteSourceValue(50, 60));
                }
                Check(image.CoroutineStartRva(false) == 0x153d4b0 && image.CoroutineStartRva(true) == 0x153d5c0);
                Check(CoroutineStopProfile.All.Select(image.CoroutineStopRva).SequenceEqual(
                    new[] { 0x153da30, 0x153d920, 0x153d7f0, 0x153d880, 0x153d830, 0x153d8d0 }));
            }),
            ("Unknown caller invalid list index sentinel and nonfinite deltas do not synthesize a note", () => {
                var source = new SourceReader(); var site = JudgementSourceResolver.Sites[2]; var frame = Frame(site);
                Check(JudgementSourceResolver.Find(0x10000001,0x10000000) is null && JudgementSourceResolver.Find(1,0x10000000) is null);
                frame.Rdi = uint.MaxValue; MustThrow(() => JudgementSourceResolver.Resolve(site,frame,source));
                frame = Frame(site); frame.Xmm2.Low = 0; MustThrow(() => JudgementSourceResolver.Resolve(site,frame,source));
                frame = Frame(JudgementSourceResolver.Sites[0]); frame.Xmm2.Low = 0x7f800000;
                MustThrow(() => JudgementSourceResolver.Resolve(JudgementSourceResolver.Sites[0],frame,source));
            }),
            ("Actual inner return publishes distinct requests with one stable note and before-after counters", () => {
                using var f = new CoordinatorFixture(); var frame = Frame(JudgementSourceResolver.Sites[0]);
                using (var outer = f.Coordinator.CaptureOuter(frame)) {
                    Check(outer is not null);
                    using var one = f.Coordinator.CaptureInner(new(22),1,.0125f);
                    f.Backend.Perfect++; f.Coordinator.CompleteInner(one,10);
                    using var two = f.Coordinator.CaptureInner(new(22),4,.0125f);
                    f.Backend.MaxPerfect++; f.Coordinator.CompleteInner(two,11);
                    Check(f.Backend.RunReleases == 0 && f.Backend.SourceReleases == 0);
                }
                Check(f.Published.Count == 2 && f.Published[0].RuntimeNote == f.Published[1].RuntimeNote
                    && f.Published[0].ChartNote == new GameplayChartNoteLocation(2,3)
                    && f.Published[0].CountersBefore!.Perfect == 0 && f.Published[0].CountersAfter!.Perfect == 1
                    && f.Published[1].CountersBefore!.MaxPerfect == 0 && f.Published[1].CountersAfter!.MaxPerfect == 1);
                Check(f.Published.All(x => x.OriginalReturned && x.DeltaKind == JudgementDeltaKind.MeasuredTimeDifference
                    && x.DeltaUnit == GameplayClockUnit.RawGameUnits) && f.Backend.NoteRetains == 1 && f.Backend.InnerReleases == 2);
            }),
            ("Outer-only invocation and an abnormal inner original never publish a completed judgement", () => {
                using var f = new CoordinatorFixture();
                using (var outer = f.Coordinator.CaptureOuter(Frame(JudgementSourceResolver.Sites[0]))) { }
                using (var outer = f.Coordinator.CaptureOuter(Frame(JudgementSourceResolver.Sites[0])))
                using (var inner = f.Coordinator.CaptureInner(new(22),1,.1f)) { /* original throws: broker never calls CompleteInner */ }
                Check(f.Published.Count == 0 && f.Backend.SourceReleases == 2 && f.Backend.InnerReleases == 1 && f.Backend.NoteRetains == 1);
            }),
            ("Final judgement retains its origin through run completion and retires roots only after outer exit", () => {
                using var f = new CoordinatorFixture(); var outer = f.Coordinator.CaptureOuter(Frame(JudgementSourceResolver.Sites[11]));
                using (var inner = f.Coordinator.CaptureInner(new(22),1,-2)) {
                    f.Backend.Current = null; f.Coordinator.Tick(); Check(f.Backend.RunReleases == 0 && f.Backend.NoteReleases == 0);
                    f.Coordinator.CompleteInner(inner,99);
                }
                Check(f.Published.Single().RuntimeNote!.ObservedRunId == "run" && f.Published.Single().DeltaKind == JudgementDeltaKind.Sentinel
                    && f.Published.Single().RawDelta == -2 && f.Backend.RunReleases == 0);
                outer!.Dispose(); Check(f.Backend.RunReleases == 1 && f.Backend.NoteReleases == 1);
            }),
            ("Suppressed nested native call cannot inherit the outer note even when the receiver matches", () => {
                using var f = new CoordinatorFixture(); using var outer = f.Coordinator.CaptureOuter(Frame(JudgementSourceResolver.Sites[0]));
                f.Depth = 2; using (var nested = f.Coordinator.CaptureInner(new(22),1,.1f)) f.Coordinator.CompleteInner(nested,1);
                Check(f.Backend.InnerCaptures == 0 && f.Published.Count == 0);
                f.Depth = 1; using (var valid = f.Coordinator.CaptureInner(new(22),1,.1f)) f.Coordinator.CompleteInner(valid,2);
                Check(f.Published.Count == 1);
            }),
            ("Unknown source withdraws the same run without repeatedly rebuilding its note identity", () => {
                using var f = new CoordinatorFixture(); var frame = Frame(JudgementSourceResolver.Sites[0]); frame.ReturnAddress++;
                Check(f.Coordinator.CaptureOuter(frame) is null);
                Check(f.Coordinator.CaptureOuter(Frame(JudgementSourceResolver.Sites[0])) is null && f.Backend.RunCaptures == 1);
                Check(!f.Coordinator.Status().RunIdentityAvailable && f.Coordinator.Status().UnavailableReason!.Contains("twelve-source"));
                f.Backend.Current = Fixture.Origin with { RunId = "next" };
                using var next = f.Coordinator.CaptureOuter(Frame(JudgementSourceResolver.Sites[0]));
                Check(next is not null && next.Lease.Identity.RunId == "next" && f.Backend.RunCaptures == 2);
            }),
            ("Wrong inner owner withdraws coverage and never publishes borrowed note identity", () => {
                using var f = new CoordinatorFixture(); var outer = f.Coordinator.CaptureOuter(Frame(JudgementSourceResolver.Sites[0]));
                using (var wrong = f.Coordinator.CaptureInner(new(999),1,.1f)) f.Coordinator.CompleteInner(wrong,1);
                Check(f.Published.Count == 0 && !f.Coordinator.Status().RunIdentityAvailable && f.Backend.RunReleases == 0);
                outer!.Dispose(); Check(f.Backend.RunReleases == 1);
            }),
            ("Failed post-original counter read withdraws this run and defers roots until the caller exits", () => {
                using var f = new CoordinatorFixture(); var outer = f.Coordinator.CaptureOuter(Frame(JudgementSourceResolver.Sites[0]));
                using (var inner = f.Coordinator.CaptureInner(new(22),1,.1f)) {
                    f.Backend.FailCounters = true; f.Coordinator.CompleteInner(inner,1);
                    Check(f.Published.Count == 0 && f.Coordinator.Status().UnassociatedCalls == 1
                        && !f.Coordinator.Status().RunIdentityAvailable && f.Backend.RunReleases == 0);
                }
                outer!.Dispose(); Check(f.Backend.RunReleases == 1 && f.Backend.NoteReleases == 1 && f.Backend.InnerReleases == 1);
                f.Backend.FailCounters = false;
                Check(f.Coordinator.CaptureOuter(Frame(JudgementSourceResolver.Sites[0])) is null && f.Backend.RunCaptures == 1);
                f.Backend.Current = Fixture.Origin with { RunId = "next" };
                using var next = f.Coordinator.CaptureOuter(Frame(JudgementSourceResolver.Sites[0]));
                Check(next is not null && next.Lease.Identity.RunId == "next");
            }),
            ("Provider withdrawal skips later publication but releases already captured source and note roots", () => {
                using var f = new CoordinatorFixture(); var outer = f.Coordinator.CaptureOuter(Frame(JudgementSourceResolver.Sites[0]));
                using (var inner = f.Coordinator.CaptureInner(new(22),1,.1f)) {
                    f.Coordinator.Dispose(); f.Coordinator.CompleteInner(inner,1);
                    Check(f.Published.Count == 0 && f.Backend.RunReleases == 0);
                }
                outer!.Dispose(); Check(f.Backend.RunReleases == 1 && f.Backend.NoteReleases == 1 && f.Backend.SourceReleases == 1 && f.Backend.InnerReleases == 1);
            }),
            ("Hold head and tail retain one object identity without creating a second root", () => {
                using var f = new Fixture(new[] { new ChartNoteReference(100, 2, 3) });
                using var head = f.Get(10, 100); using var tail = f.Get(10, 100, f.Run with { Revision = 8 });
                Check(head.Identity == tail.Identity && f.Roots.Count == 1 && f.Registry.EntryCount == 1);
                Check(tail.ChartLocation == new ChartNoteLocation(2, 3) && tail.GraphAssociation == NoteGraphAssociation.Unique);
            }),
            ("Distinct runtime objects with identical chart references receive distinct runtime identities", () => {
                using var f = new Fixture(new[] { new ChartNoteReference(100, 0, 0) });
                using var one = f.Get(10, 100); using var two = f.Get(11, 100);
                Check(one.Identity != two.Identity && one.Identity.Sequence < two.Identity.Sequence && f.Roots.Count == 2);
            }),
            ("A graph alias is explicitly ambiguous while injected runtime notes have no chart ordinal", () => {
                using var f = new Fixture(new[] { new ChartNoteReference(100, 0, 0), new ChartNoteReference(100, 1, 0) });
                using var alias = f.Get(10, 100); using var injected = f.Get(11, 101);
                Check(alias.GraphAssociation == NoteGraphAssociation.Ambiguous && alias.ChartLocation is null);
                Check(injected.GraphAssociation == NoteGraphAssociation.Missing && injected.ChartLocation is null);
                Check(alias.Identity != injected.Identity);
            }),
            ("Stale session run scene information and controller are rejected before root acquisition", () => {
                using var f = new Fixture();
                var invalid = new[] { f.Run with { SessionId = "other" }, f.Run with { RunId = "other" },
                    f.Run with { SceneGeneration = 2 }, f.Run with { Information = 12 }, f.Run with { Controller = 13 },
                    f.Run with { Revision = 2 } };
                foreach (var run in invalid) Check(f.Registry.Acquire(run, 10, 100, () => throw new Exception("must not retain")).Error?.Code == ErrorCode.TargetExpired);
                Check(f.Registry.EntryCount == 0 && f.Registry.InFlight == 0);
            }),
            ("Ordinary revisions preserve identity while later stale observations cannot retarget", () => {
                using var f = new Fixture(); using var first = f.Get(10, 100); using var later = f.Get(10, 100, f.Run with { Revision = 100 });
                Check(first.Identity == later.Identity && later.CapturedRun.Revision == 100 && first.CapturedRun.Revision == 3);
                Check(f.Registry.Acquire(f.Run with { Revision = 99 }, 10, 100, () => throw new Exception()).Error?.Code == ErrorCode.TargetExpired);
            }),
            ("Retirement closes admission immediately and waits for the last original invocation", () => {
                using var f = new Fixture(); var first = f.Get(10, 100); var last = f.Get(11, 101);
                f.Registry.Retire("actual run ended inside the original judgement");
                Check(f.Registry.IsRetired && !f.Registry.ResourcesReleased && f.RunRoot.Disposals == 0);
                Check(f.Registry.Acquire(f.Run, 12, 102, () => throw new Exception()).Error?.Code == ErrorCode.ScopeExpired);
                first.Dispose(); Check(f.Roots.All(x => x.Disposals == 0));
                Check(last.CapturedRun.RunId == f.Run.RunId); last.Dispose(); last.Dispose();
                Check(f.Registry.InFlight == 0 && f.Registry.ResourcesReleased && f.Roots.All(x => x.Disposals == 1) && f.RunRoot.Disposals == 1);
                Check(f.Released.SequenceEqual(new[] { "note-11", "note-10", "run" }));
            }),
            ("Retirement during native retention releases the unadmitted root before the retained run", () => {
                using var f = new Fixture(); var root = new Root("capture", f.Released);
                var result = f.Registry.Acquire(f.Run, 10, 100, () => { f.Registry.Retire("withdraw during capture"); Check(!f.Registry.ResourcesReleased); return root; });
                Check(result.Error?.Code == ErrorCode.ScopeExpired && root.Disposals == 1 && f.Registry.ResourcesReleased);
                Check(f.Released.SequenceEqual(new[] { "capture", "run" }) && f.Registry.EntryCount == 0);
            }),
            ("Reentrant acquisition during retention is rejected without admitting a nested entry", () => {
                using var f = new Fixture(); var root = new Root("outer", f.Released); ErrorCode? nested = null;
                var result = f.Registry.Acquire(f.Run, 10, 100, () => {
                    nested = f.Registry.Acquire(f.Run, 11, 101, () => throw new Exception("must not retain")).Error?.Code;
                    return root;
                });
                Check(result.Success && nested == ErrorCode.Conflict && f.Registry.EntryCount == 1);
                result.Value!.Dispose(); f.Registry.Dispose(); Check(root.Disposals == 1);
            }),
            ("Failed and null native roots admit no identity and allow a later verified retry", () => {
                using var f = new Fixture();
                Check(f.Registry.Acquire(f.Run, 10, 100, () => throw new InvalidOperationException()).Error?.Code == ErrorCode.ObservationUnavailable);
                Check(f.Registry.Acquire(f.Run, 10, 100, () => null!).Error?.Code == ErrorCode.ObservationUnavailable);
                Check(f.Registry.EntryCount == 0 && f.Registry.InFlight == 0);
                using var retry = f.Get(10, 100); Check(retry.Identity.Sequence == 1 && f.Roots.Count == 1);
            }),
            ("A retained note changing its noteData withdraws coverage and keeps active roots until exit", () => {
                using var f = new Fixture(); var active = f.Get(10, 100);
                Check(f.Registry.Acquire(f.Run, 10, 101, () => throw new Exception()).Error?.Code == ErrorCode.ObservationUnavailable);
                Check(f.Registry.IsRetired && !f.Registry.ResourcesReleased && f.Roots.Single().Disposals == 0);
                active.Dispose(); Check(f.Registry.ResourcesReleased && f.Roots.Single().Disposals == 1);
            }),
            ("Capacity exhaustion withdraws the registry instead of producing partially identified observations", () => {
                using var f = new Fixture(capacity: 1); var active = f.Get(10, 100);
                Check(f.Registry.Acquire(f.Run, 11, 101, () => throw new Exception()).Error?.Code == ErrorCode.QuotaExceeded);
                Check(f.Registry.IsRetired && !f.Registry.ResourcesReleased && f.Registry.EntryCount == 1);
                active.Dispose(); Check(f.Registry.ResourcesReleased);
            }),
            ("Nested invocation capacity is bounded without losing already retained identities", () => {
                using var f = new Fixture(); var leases = new List<RuntimeNoteRegistry.InvocationLease>();
                try {
                    for (var i = 0; i < RuntimeNoteRegistry.MaximumInFlight; i++) leases.Add(f.Get(10, 100));
                    Check(f.Registry.Acquire(f.Run, 10, 100, () => throw new Exception()).Error?.Code == ErrorCode.QuotaExceeded);
                    Check(!f.Registry.IsRetired && f.Roots.Count == 1);
                } finally { for (var i = leases.Count - 1; i >= 0; i--) leases[i].Dispose(); }
                Check(f.Registry.InFlight == 0);
            }),
            ("Cleanup faults and callbacks cannot skip later roots or release a root twice", () => {
                using var main = new MainThreadDispatcher(); var released = new List<string>(); RuntimeNoteRegistry? registry = null;
                var runRoot = new Root("run", released, () => throw new Exception("run cleanup"));
                registry = new(main, Fixture.Origin, runRoot, Array.Empty<ChartNoteReference>(), cleanupFailure: _ => { registry!.Dispose(); throw new Exception("log failed"); });
                var first = new Root("first", released, () => { registry.Dispose(); throw new Exception("first cleanup"); });
                var second = new Root("second", released, () => { registry.Dispose(); throw new Exception("second cleanup"); });
                registry.Acquire(Fixture.Origin, 10, 100, () => first).Value!.Dispose(); registry.Acquire(Fixture.Origin, 11, 101, () => second).Value!.Dispose();
                registry.Dispose(); registry.Dispose();
                Check(registry.ResourcesReleased && registry.CleanupFailures == 3 && released.SequenceEqual(new[] { "second", "first", "run" }));
                Check(first.Disposals == 1 && second.Disposals == 1 && runRoot.Disposals == 1);
            }),
            ("Worker access cannot acquire retire or consume a main-thread invocation lease", () => {
                using var f = new Fixture(); var lease = f.Get(10, 100); var failures = 0;
                var worker = new Thread(() => {
                    foreach (Action action in new Action[] { () => f.Registry.Acquire(f.Run, 10, 100, () => throw new Exception()),
                        () => f.Registry.Dispose(), () => lease.Dispose() }) try { action(); } catch (InvalidOperationException) { failures++; }
                }); worker.Start(); worker.Join();
                Check(failures == 3 && !f.Registry.IsRetired && f.Registry.InFlight == 1);
                lease.Dispose(); f.Registry.Dispose(); Check(f.Registry.InFlight == 0 && f.Registry.ResourcesReleased);
            }),
            ("The same runtime address in a later run is never the previous run identity", () => {
                using var first = new Fixture(); using var second = new Fixture(run: Fixture.Origin with { RunId = "next" });
                using var one = first.Get(10, 100); using var two = second.Get(10, 100);
                Check(one.Identity != two.Identity && one.Identity.Sequence == two.Identity.Sequence);
            }),
            ("Constructor validation and graph traversal failures release the run retention exactly once", () => {
                using var main = new MainThreadDispatcher();
                foreach (var graph in new IEnumerable<ChartNoteReference>[] { new[] { new ChartNoteReference(0, 0, 0) },
                    new[] { new ChartNoteReference(100, -1, 0) }, ThrowsDuringGraph(), TooManyReferences() }) {
                    var root = new Root("run", new()); var threw = false;
                    try { using var registry = new RuntimeNoteRegistry(main, Fixture.Origin, root, graph); } catch { threw = true; }
                    Check(threw && root.Disposals == 1);
                }
                foreach (var run in new[] { Fixture.Origin with { RunId = "bad\nrun" }, Fixture.Origin with { Information = 0 }, Fixture.Origin with { Revision = -1 } }) {
                    var root = new Root("run", new()); var threw = false;
                    try { using var registry = new RuntimeNoteRegistry(main, run, root, Array.Empty<ChartNoteReference>()); } catch (ArgumentException) { threw = true; }
                    Check(threw && root.Disposals == 1);
                }
            }),
            ("Null or invalid live references fail before invoking a native retention callback", () => {
                using var f = new Fixture();
                Check(f.Registry.Acquire(f.Run, 0, 100, () => throw new Exception()).Error?.Code == ErrorCode.InvalidArgument);
                Check(f.Registry.Acquire(f.Run, 10, 0, () => throw new Exception()).Error?.Code == ErrorCode.InvalidArgument);
                Check(f.Registry.Acquire(f.Run, 10, 100, null!).Error?.Code == ErrorCode.InvalidArgument);
                Check(f.Registry.EntryCount == 0 && !f.Registry.IsRetired);
            })
        };
        return tests.Concat(HoldContextRegression.Cases).ToArray();
    }

    internal static int Run((string Name, Action Run)[] tests)
    {
        var failed = 0;
        foreach (var (name, run) in tests)
        {
            try
            {
                Console.WriteLine("RUN " + name);
                run();
                Console.WriteLine("PASS " + name);
            }
            catch (Exception error)
            {
                failed++;
                Console.Error.WriteLine($"FAIL {name}: {error}");
            }
        }
        Console.WriteLine($"Judgement registry checks: {tests.Length - failed}/{tests.Length} passed.");
        return failed == 0 ? 0 : 1;
    }

    private static void Check(bool value) { if (!value) throw new InvalidOperationException("Judgement identity invariant failed."); }
    private static void MustThrow(Action action) { var failed = false; try { action(); } catch (InvalidOperationException) { failed = true; } Check(failed); }
    private static NativeJudgeFrame Frame(JudgementCallSite site)
    {
        var frame = new NativeJudgeFrame { AbiVersion=1,ByteSize=0x1a0,EntryStackPointer=0x1238,Rsp=0x1238,ReturnAddress=0x10000000+site.ReturnRva,
            Rcx=70,Rbx=50,Rdi=3,R14=60,Rsi=80,Xmm2=new(){Low=unchecked((uint)BitConverter.SingleToInt32Bits(site.Sentinel ?? .0125f))} };
        if (site.NoteSource == JudgementNoteSource.RbxRdi) { frame.Rbx=60; frame.Rdi=50; }
        if (site.NoteSource == JudgementNoteSource.HoldCoroutine) frame.Rdi=50;
        return frame;
    }
    private static IEnumerable<ChartNoteReference> ThrowsDuringGraph() { yield return new(100, 0, 0); throw new InvalidOperationException("traversal failed"); }
    private static IEnumerable<ChartNoteReference> TooManyReferences() { for (var i = 0; i <= RuntimeNoteRegistry.MaximumNotes; i++) yield return new(i + 1, 0, i); }

    private sealed class Root : IDisposable {
        private readonly string _name; private readonly List<string> _released; private readonly Action? _cleanup;
        internal int Disposals;
        internal Root(string name, List<string> released, Action? cleanup = null) => (_name, _released, _cleanup) = (name, released, cleanup);
        public void Dispose() { Disposals++; _released.Add(_name); _cleanup?.Invoke(); }
    }
    private sealed class Fixture : IDisposable {
        internal static readonly ObservedJudgementRun Origin = new("session", "run", 1, 3, 21, 22);
        internal readonly MainThreadDispatcher Main = new(); internal readonly List<string> Released = new();
        internal readonly List<Root> Roots = new(); internal readonly Root RunRoot; internal readonly RuntimeNoteRegistry Registry;
        internal readonly ObservedJudgementRun Run;
        internal Fixture(IEnumerable<ChartNoteReference>? graph = null, int capacity = 16384, ObservedJudgementRun? run = null) {
            Run = run ?? Origin; RunRoot = new("run", Released); Registry = new(Main, Run, RunRoot, graph ?? Array.Empty<ChartNoteReference>(), capacity);
        }
        internal RuntimeNoteRegistry.InvocationLease Get(long note, long data, ObservedJudgementRun? run = null) {
            var result = Registry.Acquire(run ?? Run, note, data, () => { var root = new Root("note-" + note, Released); Roots.Add(root); return root; });
            if (!result.Success) throw new InvalidOperationException(result.Error?.ToString()); return result.Value!;
        }
        public void Dispose() { Registry.Dispose(); Main.Dispose(); }
    }
    private sealed class SourceReader : IJudgementNoteSourceReader
    {
        internal int TapReads,DragReads,HoldReads,OwnerChecks,NoteChecks;
        public void RequireOwner(long owner) { if (owner != 50) throw new InvalidOperationException(); OwnerChecks++; }
        public void RequireNote(long note) { if (note != 60) throw new InvalidOperationException(); NoteChecks++; }
        public long ReadWaitingNote(long owner,bool drag,int index) { if (owner!=50 || index!=3) throw new InvalidOperationException(); if (drag) DragReads++; else TapReads++; return 60; }
        public long ReadHoldNote(long owner) { if (owner!=50) throw new InvalidOperationException(); HoldReads++; return 60; }
    }
    private sealed class CoordinatorFixture : IDisposable
    {
        internal readonly MainThreadDispatcher Main = new();
        internal readonly CoordinatorBackend Backend = new();
        internal readonly List<GameplayJudgementObservation> Published = new();
        internal readonly JudgementCoordinator Coordinator; internal int Depth = 1;
        internal CoordinatorFixture() => Coordinator = new(Backend,Main,new QuietLog(),0x10000000,() => Depth,() => Backend.Current?.RunId,Published.Add);
        public void Dispose() { Coordinator.Dispose(); Main.Dispose(); }
    }
    private sealed class CoordinatorBackend : IJudgementBackend
    {
        internal ObservedJudgementRun? Current = Fixture.Origin;
        internal int RunCaptures,RunReleases,SourceReleases,NoteRetains,NoteReleases,InnerCaptures,InnerReleases,Perfect,MaxPerfect;
        internal bool FailCounters;
        public JudgementRunCapture? CaptureRun() { if(Current is null)return null; RunCaptures++; return new RunValue(this,Current); }
        public ObservedJudgementRun? CurrentRun(JudgementRunCapture run) => Current;
        public JudgementNoteCapture CaptureNote(JudgementRunCapture run,JudgementCallSite site,NativeJudgeFrame frame) => new NoteValue(this);
        public IDisposable RetainNote(long note) { NoteRetains++; return new Root("note",new(),() => NoteReleases++); }
        public JudgementInnerCapture CaptureInner(JudgementRunCapture run,IntPtr receiver) {
            if(receiver.ToInt64()!=run.Run.Controller)throw new InvalidOperationException("wrong controller");
            InnerCaptures++; return new Inner(this);
        }
        private sealed class RunValue : JudgementRunCapture {
            private readonly CoordinatorBackend _owner; internal override ObservedJudgementRun Run { get; }
            internal override IReadOnlyList<ChartNoteReference> Graph => new[] { new ChartNoteReference(100,2,3) };
            internal RunValue(CoordinatorBackend owner,ObservedJudgementRun run) => (_owner,Run)=(owner,run);
            public override void Dispose() => _owner.RunReleases++;
        }
        private sealed class NoteValue : JudgementNoteCapture {
            private readonly CoordinatorBackend _owner; internal NoteValue(CoordinatorBackend owner) => _owner=owner;
            internal override long Note => 60; internal override long Data => 100;
            public override void Dispose() => _owner.SourceReleases++;
        }
        private sealed class Inner : JudgementInnerCapture {
            private readonly CoordinatorBackend _owner; internal Inner(CoordinatorBackend owner) => _owner=owner;
            internal override GameplayJudgementCounters ReadCounters() => _owner.FailCounters
                ? throw new InvalidOperationException("counter read failed") : new(0,0,_owner.Perfect,0,0,_owner.MaxPerfect,0);
            public override void Dispose() => _owner.InnerReleases++;
        }
    }
}

internal sealed class QuietLog : ILogger { public void Log(LogLevel level,string message,Exception? exception = null) { } }
