using System.Runtime.CompilerServices;
using RizToolbox.Runtime;
using RizToolbox.Sdk;

namespace RizToolbox.Adapter.UiInput;

// No native reference is kept between calls. An object is always re-resolved
// from the live root before following one of its child indices.
internal interface IUiHierarchyBackend
{
    IUiHierarchyItem OpenUiHierarchy();
}

internal interface IUiHierarchyItem : IDisposable
{
    int Identity { get; }
    int ChildCount { get; }
    DeveloperUiNode Describe();
    IUiHierarchyItem Child(int index);
}

internal sealed partial class UiInputService
{
    internal sealed partial class View
    {
        private readonly record struct Step(int Index, int Identity);
        private sealed record Location(string Scene, long Epoch, Step[] Steps);
        private ConditionalWeakTable<DeveloperUiNode, Location>? _locations;
        private bool _inspecting;

        public OperationResult<DeveloperUiPage> ReadUiChildren(DeveloperUiNode? parent = null, int offset = 0)
        {
            if (Check() is { } error) return OperationResult<DeveloperUiPage>.Fail(error);
            if (_inspecting) return Fail(ErrorCode.Conflict, "UI inspection is already in progress.");
            if (offset < 0) return Fail(ErrorCode.InvalidArgument, "Expected a nonnegative child offset.");
            if (!_context.GetCapability(DeveloperCapabilityIds.Inspect).Available)
                return Fail(ErrorCode.CapabilityUnavailable, "UI inspection requires a Developer session.");
            if (_owner._backend is not IUiHierarchyBackend backend)
                return Fail(ErrorCode.OperationUnsupported, "No supported stock UI hierarchy.");
            _inspecting = true;
            try
            {
                var scene = _owner._backend.SceneIdentity;
                var epoch = _owner._uiSceneEpoch;
                var path = Array.Empty<Step>();
                _locations ??= new();
                if (parent is not null)
                {
                    if (!_locations.TryGetValue(parent, out var at) || at.Scene != scene || at.Epoch != epoch)
                        return Expired();
                    path = at.Steps;
                    if (path.Length > 16) return Fail(ErrorCode.QuotaExceeded, "UI inspection stops at depth 16.");
                }
                using var root = backend.OpenUiHierarchy();
                return Visit(root, 0);

                OperationResult<DeveloperUiPage> Visit(IUiHierarchyItem node, int depth)
                {
                    if (depth < path.Length)
                    {
                        var step = path[depth];
                        if (step.Index >= node.ChildCount) return Expired();
                        using var selected = node.Child(step.Index);
                        if (step.Identity != selected.Identity) return Expired();
                        return Visit(selected, depth + 1);
                    }

                    var row = node.Describe();
                    int total = row.ChildCount;
                    if (total < 0 || total != node.ChildCount) return Expired();
                    if (offset > 0 && offset >= total)
                        return Fail(ErrorCode.InvalidArgument, "The requested page has no children.");
                    var rows = new DeveloperUiNode[Math.Min(8, total - offset)];
                    for (int i = 0; i < rows.Length; i++)
                    {
                        using var child = node.Child(offset + i);
                        rows[i] = child.Describe();
                        var steps = new Step[depth + 1];
                        path.CopyTo(steps, 0);
                        steps[depth] = new(offset + i, child.Identity);
                        _locations.Add(rows[i], new(scene, epoch, steps));
                    }
                    if (!Active || scene != _owner._backend.SceneIdentity || epoch != _owner._uiSceneEpoch ||
                        total != node.ChildCount || !_context.GetCapability(DeveloperCapabilityIds.Inspect).Available)
                        return Expired();
                    _locations.Add(row, new(scene, epoch, path));
                    return OperationResult<DeveloperUiPage>.Ok(new(root.Describe().Name, row, offset, Array.AsReadOnly(rows)));
                }
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            { return Fail(FailureCode(ex), ex.Message); }
            finally { _inspecting = false; }

            static OperationResult<DeveloperUiPage> Expired() =>
                Fail(ErrorCode.TargetExpired, "Scene or UI path changed. Start again at the scene root.");
            static OperationResult<DeveloperUiPage> Fail(ErrorCode code, string message) =>
                OperationResult<DeveloperUiPage>.Fail(code, message);
        }
    }
}
