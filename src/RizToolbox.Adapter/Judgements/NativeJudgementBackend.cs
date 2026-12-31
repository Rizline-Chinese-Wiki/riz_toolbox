using RizToolbox.Adapter.Gameplay;
using RizToolbox.Runtime;
using RizToolbox.Runtime.Hooks;
using RizToolbox.Sdk;
using A = RizToolbox.Runtime.NativeRuntime.Arg;

namespace RizToolbox.Adapter.Judgements;

internal interface IJudgementBackend
{
    JudgementRunCapture? CaptureRun();
    ObservedJudgementRun? CurrentRun(JudgementRunCapture run);
    JudgementNoteCapture CaptureNote(JudgementRunCapture run, JudgementCallSite site, NativeJudgeFrame frame);
    IDisposable RetainNote(long note);
    JudgementInnerCapture CaptureInner(JudgementRunCapture run, IntPtr receiver);
}
internal abstract partial class JudgementRunCapture : IDisposable
{
    internal abstract ObservedJudgementRun Run { get; }
    internal abstract IReadOnlyList<ChartNoteReference> Graph { get; }
    public abstract void Dispose();
}
internal abstract class JudgementNoteCapture : IDisposable
{
    internal abstract long Note { get; }
    internal abstract long Data { get; }
    public abstract void Dispose();
}
internal abstract class JudgementInnerCapture : IDisposable
{
    internal abstract GameplayJudgementCounters ReadCounters();
    public abstract void Dispose();
}

internal sealed partial class NativeJudgementBackend : IJudgementBackend, IDisposable
{
    private bool _backendDisposed;
    private readonly NativeRuntime _api;
    private readonly GameEventState _state;
    private readonly HoldCoroutineContext _holdContext = new(() => ExactHookBroker.BooleanInvocationDepth);
    private readonly IntPtr _controller, _info, _chart, _line, _note, _noteData, _owner, _outer, _coroutine, _resources, _object, _scene;
    internal NativeJudgementBackend(NativeRuntime api, GameEventState state)
    {
        _api = api; _state = state;
        IntPtr Type(string name, string ns = "InLevel") => api.Class("Assembly-CSharp.dll", ns, name);
        _controller = Type("NormalModeInLevelController", "");
        _info = Type("LevelInformation"); _chart = Type("Chart"); _line = Type("Line");
        _note = Type("NoteInformation"); _noteData = Type("Note"); _owner = Type("NoteJudgeControl"); _outer = Type("GetJudgeControl");
        _coroutine = api.NestedClass(_owner, "<CheckHold>d__32");
        _resources = api.Class("UnityEngine.CoreModule.dll", "UnityEngine", "Resources");
        _object = api.Class("UnityEngine.CoreModule.dll", "UnityEngine", "Object");
        _scene = api.Class("UnityEngine.CoreModule.dll", "UnityEngine.SceneManagement", "Scene");
        foreach (var cls in new[] { _owner, _outer }) api.RequireInstanceFieldLayout(cls,"levelInformation","InLevel.LevelInformation",0x20);
        api.RequireInstanceFieldLayout(_controller,"LevelInformation","InLevel.LevelInformation",0x28);
        api.RequireInstanceFieldLayout(_info,"chart","InLevel.Chart",0x88);
        api.RequireInstanceFieldLayout(_info,"noteJudgeControl","InLevel.NoteJudgeControl",0x58);
        api.RequireInstanceFieldLayout(_info,"getJudge","InLevel.GetJudgeControl",0x60);
        api.RequireInstanceFieldLayout(_note,"noteData","InLevel.Note",0x28);
        api.RequireInstanceFieldLayout(_coroutine,"<>4__this","InLevel.NoteJudgeControl",0x20);
        api.RequireInstanceFieldLayout(_coroutine,"holdNoteInformation","InLevel.NoteInformation",0x28);
        foreach (var field in new[] { "_bad","_miss","_perfect","_early","_late","_maxPerfect","_challengeTimeMiss" })
            if (api.DescribeFieldType(_controller,field) != "System.Int32") throw new UnsupportedSignatureException("Judgement counter type changed: " + field);
    }
    private bool Alive(IntPtr value) => value != IntPtr.Zero && _api.Unbox<bool>(_api.CallStatic(_object,"op_Implicit",A.Ref(value)));
    internal HoldCoroutineContext.Scope CaptureHold(IntPtr receiver)
    {
        var root = _api.RetainExactObject(receiver, _coroutine);
        return _holdContext.Enter(root.Target.ToInt64(), root);
    }
    partial void ReleaseRunObservers();
    public void Dispose()
    {
        _holdMain?.VerifyAccess();
        _backendDisposed = true;
        try { ReleaseRunObservers(); }
        finally { try { _holdLifecycle?.Dispose(); } finally { _holdContext.Dispose(); } }
    }
    public JudgementRunCapture? CaptureRun()
    {
        if (_state.RunId is null) return null;
        var roots = new Roots(); NativeRuntime.RootHandle? selected = null;
        try
        {
            var array = roots.Add(_api.Root(_api.CallStatic(_resources,"FindObjectsOfTypeAll",A.Ref(_api.Type(_controller)))));
            var count = 0;
            foreach (var candidate in _api.ArrayItems(array.Target))
            {
                if (++count > 1024) throw new InvalidOperationException("Judgement controller scan exceeded its bound.");
                if (candidate == IntPtr.Zero) continue;
                using var root = _api.RetainExactObject(candidate,_controller);
                if (!Alive(root.Target) || !_api.Unbox<bool>(_api.Call(root.Target,"get_isActiveAndEnabled"))) continue;
                using var go = _api.Root(_api.Call(root.Target,"get_gameObject"));
                var scene = _api.Unbox<int>(_api.Call(go.Target,"get_scene"));
                if (!_api.Unbox<bool>(_api.CallStatic(_scene,"IsValidInternal",A.Value(scene))) ||
                    !_api.Unbox<bool>(_api.CallStatic(_scene,"GetIsLoadedInternal",A.Value(scene)))) continue;
                if (selected is not null) throw new InvalidOperationException("Multiple live normal controllers matched judgement capture.");
                selected = roots.Add(_api.RetainExactObject(candidate,_controller));
            }
            if (selected is null) { roots.Dispose(); return null; }
            var info = roots.Add(_api.RetainExactObject(_api.Read<IntPtr>(selected.Target,"LevelInformation"),_info));
            var run = _state.CaptureJudgementRun(info.Target.ToInt64(),selected.Target.ToInt64());
            if (run is null) { roots.Dispose(); return null; }
            var chart = roots.Add(_api.RetainExactObject(_api.Read<IntPtr>(info.Target,"chart"),_chart));
            var graph = new List<ChartNoteReference>();
            using var lines = _api.Root(_api.Read<IntPtr>(chart.Target,"lines"));
            var lineCount = Count(lines.Target, NativeArrayScanCursor.MaximumArrayLength, "Chart.lines");
            using var expanded = lineCount > MaximumNoteBearingLines ? new ExpandedChartLineList(this, chart, lines, lineCount) : null;
            var noteBearingLines = 0;
            for (var lineIndex = 0; lineIndex < lineCount; ++lineIndex)
            {
                using var line = _api.RetainExactObject(Item(lines.Target,lineIndex),_line);
                using var notes = expanded is null ? _api.Root(_api.Read<IntPtr>(line.Target,"notes")) : expanded.ReadNotes(line);
                var noteCount = Count(notes.Target, RuntimeNoteRegistry.MaximumNotes, "Line.notes", lineIndex);
                if (noteCount == 0) continue;
                if (++noteBearingLines > MaximumNoteBearingLines)
                    throw new InvalidOperationException("Judgement chart exceeds its note-bearing line bound.");
                if (graph.Count + noteCount > RuntimeNoteRegistry.MaximumNotes) throw new InvalidOperationException("Judgement chart exceeds its retained reference bound.");
                for (var noteIndex = 0; noteIndex < noteCount; ++noteIndex)
                {
                    // Independent graph roots keep the initial ordinal association
                    // valid even if a third party edits the chart's lists later.
                    var note = roots.Add(_api.RetainExactObject(Item(notes.Target,noteIndex),_noteData));
                    graph.Add(new(note.Target.ToInt64(),lineIndex,noteIndex));
                }
            }
            if (expanded is not null)
            {
                expanded.VerifyCurrent();
                var current = _state.CaptureJudgementRun(info.Target.ToInt64(), selected.Target.ToInt64());
                if (current is null || !run.SameGeneration(current) || _api.Read<IntPtr>(selected.Target,"LevelInformation") != info.Target
                    || _api.Read<IntPtr>(info.Target,"chart") != chart.Target)
                    throw new InvalidOperationException("The current run changed during judgement chart observation.");
            }
            return new RunValue(this,run,graph.AsReadOnly(),roots,selected,info,chart);
        }
        catch { roots.Dispose(); throw; }
    }
    public ObservedJudgementRun? CurrentRun(JudgementRunCapture capture)
    {
        var run = (RunValue)capture;
        if (!Alive(run.Controller.Target) || !Alive(run.Information.Target) ||
            _api.Read<IntPtr>(run.Controller.Target,"LevelInformation") != run.Information.Target ||
            _api.Read<IntPtr>(run.Information.Target,"chart") != run.Chart.Target) return null;
        return _state.CaptureJudgementRun(run.Information.Target.ToInt64(),run.Controller.Target.ToInt64());
    }
    public JudgementNoteCapture CaptureNote(JudgementRunCapture run, JudgementCallSite site, NativeJudgeFrame frame)
        => new NoteValue(this,(RunValue)run,site,frame);
    public IDisposable RetainNote(long note) => _api.RetainExactObject(new(note),_note);
    public JudgementInnerCapture CaptureInner(JudgementRunCapture capture, IntPtr receiver)
    {
        var run = (RunValue)capture;
        if (receiver != run.Controller.Target || _api.Read<IntPtr>(receiver,"LevelInformation") != run.Information.Target)
            throw new InvalidOperationException("The inner judge receiver does not match the retained caller's observed run.");
        return new InnerValue(_api,_api.RetainExactObject(receiver,_controller));
    }
    private int Count(IntPtr list, int maximum, string? member = null, int? lineOrdinal = null)
    {
        var count = _api.Unbox<int>(_api.Call(list,"get_Count"));
        if (count < 0 || count > maximum)
        {
            if (member is null) throw new InvalidOperationException("Judgement list exceeds its validated traversal bound.");
            var location = lineOrdinal is { } ordinal ? $"{member} at line {ordinal}" : member;
            throw new InvalidOperationException($"Judgement {location} count {count} is outside its validated range 0–{maximum}.");
        }
        return count;
    }
    private IntPtr Item(IntPtr list,int index) => _api.CallTyped(list,"get_Item",new[]{"System.Int32"},A.Value(index));

    private sealed class Roots : IDisposable
    {
        private readonly List<IDisposable> _items = new();
        internal T Add<T>(T root) where T : IDisposable { try { _items.Add(root); return root; } catch { root.Dispose(); throw; } }
        public void Dispose()
        {
            Exception? failure = null;
            while (_items.Count != 0) { var index = _items.Count-1; var root = _items[index]; _items.RemoveAt(index); try { root.Dispose(); } catch (Exception error) { failure ??= error; } }
            if (failure is not null) throw failure;
        }
    }
    private sealed partial class RunValue : JudgementRunCapture
    {
        private readonly NativeJudgementBackend _owner;
        private readonly Roots _roots;
        private bool _disposed;
        internal NativeRuntime.RootHandle Controller { get; }
        internal NativeRuntime.RootHandle Information { get; }
        internal NativeRuntime.RootHandle Chart { get; }
        internal override ObservedJudgementRun Run { get; }
        internal override IReadOnlyList<ChartNoteReference> Graph { get; }
        internal RunValue(NativeJudgementBackend owner,ObservedJudgementRun run,IReadOnlyList<ChartNoteReference> graph,Roots roots,
            NativeRuntime.RootHandle controller,NativeRuntime.RootHandle info,NativeRuntime.RootHandle chart)
            => (_owner,Run,Graph,_roots,Controller,Information,Chart) = (owner,run,graph,roots,controller,info,chart);
        public override void Dispose()
        {
            Controller.VerifyOwnerThread();
            if (_disposed) return;
            _disposed = true; _roots.Dispose();
        }
    }
    private sealed class NoteValue : JudgementNoteCapture, IJudgementNoteSourceReader
    {
        private readonly NativeJudgementBackend _owner; private readonly RunValue _run; private readonly Roots _roots = new();
        internal override long Note { get; }
        internal override long Data { get; }
        internal NoteValue(NativeJudgementBackend owner,RunValue run,JudgementCallSite site,NativeJudgeFrame frame)
        {
            _owner = owner; _run = run;
            try
            {
                var outer = _roots.Add(owner._api.RetainExactObject(frame.Receiver,owner._outer));
                if (owner._api.Read<IntPtr>(outer.Target,"levelInformation") != run.Information.Target ||
                    owner._api.Read<IntPtr>(run.Information.Target,"getJudge") != outer.Target)
                    throw new InvalidOperationException("Outer judgement owner differs from the retained run.");
                var source = JudgementSourceResolver.Resolve(site,frame,this); Note = source.Note;
                Data = _roots.Add(owner._api.RetainExactObject(owner._api.Read<IntPtr>(new(Note),"noteData"),owner._noteData)).Target.ToInt64();
            }
            catch { _roots.Dispose(); throw; }
        }
        public void RequireOwner(long value)
        {
            var root = _roots.Add(_owner._api.RetainExactObject(new(value),_owner._owner));
            if (_owner._api.Read<IntPtr>(root.Target,"levelInformation") != _run.Information.Target ||
                _owner._api.Read<IntPtr>(_run.Information.Target,"noteJudgeControl") != root.Target)
                throw new InvalidOperationException("Caller note-judge owner differs from the retained run.");
        }
        public void RequireNote(long value) => _roots.Add(_owner._api.RetainExactObject(new(value),_owner._note));
        public long ReadWaitingNote(long owner,bool drag,int index)
        {
            var list = _roots.Add(_owner._api.Root(_owner._api.Read<IntPtr>(new(owner),drag ? "dragNotesWaitingForJudge" : "tapNotesWaitingForJudge")));
            var count = _owner.Count(list.Target,RuntimeNoteRegistry.MaximumNotes);
            if (index < 0 || index >= count) throw new InvalidOperationException("Caller waiting-note index is outside the actual list.");
            return _owner.Item(list.Target,index).ToInt64();
        }
        public long ReadHoldNote(long expectedOwner)
        {
            var coroutine = _owner._holdContext.Current();
            var root = _roots.Add(_owner._api.RetainExactObject(new(coroutine),_owner._coroutine));
            if (_owner._api.Read<IntPtr>(root.Target,"<>4__this").ToInt64() != expectedOwner)
                throw new InvalidOperationException("Hold coroutine belongs to another caller.");
            return _owner._api.Read<IntPtr>(root.Target,"holdNoteInformation").ToInt64();
        }
        public override void Dispose() => _roots.Dispose();
    }
    private sealed class InnerValue : JudgementInnerCapture
    {
        private readonly NativeRuntime _api; private readonly NativeRuntime.RootHandle _controller;
        internal InnerValue(NativeRuntime api,NativeRuntime.RootHandle controller) => (_api,_controller) = (api,controller);
        internal override GameplayJudgementCounters ReadCounters() => new(
            _api.Read<int>(_controller.Target,"_bad"),_api.Read<int>(_controller.Target,"_miss"),_api.Read<int>(_controller.Target,"_perfect"),
            _api.Read<int>(_controller.Target,"_early"),_api.Read<int>(_controller.Target,"_late"),_api.Read<int>(_controller.Target,"_maxPerfect"),
            _api.Read<int>(_controller.Target,"_challengeTimeMiss"));
        public override void Dispose() => _controller.Dispose();
    }
}
