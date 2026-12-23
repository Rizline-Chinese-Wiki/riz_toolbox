using RizToolbox.Adapter.Visual;
using RizToolbox.Core.Mutation;
using RizToolbox.Core.Targets;
using RizToolbox.Runtime;
using RizToolbox.Sdk;
using A = RizToolbox.Runtime.NativeRuntime.Arg;
using Root = RizToolbox.Runtime.NativeRuntime.RootHandle;

namespace RizToolbox.Adapter.UiInput;

internal sealed partial class NativeUiInputBackend
{
    // DiscSelector grows from the left. Sort/KeyHint/Text is anchored to the right
    // and can extend beyond Sort's own bounds. All measurements use TopBar units.
    internal static float FitDiscSelector(float content, float start, float right, float preferred)
    {
        if (!float.IsFinite(content) || !float.IsFinite(start) || !float.IsFinite(right)
            || !float.IsFinite(preferred) || start < 0 || right <= 0 || preferred <= 0)
            throw new ArgumentOutOfRangeException(nameof(content));
        const float gap = 18f; // original Discs layout spacing
        var available = content - start - right - gap;
        if (available <= 0) throw new InvalidOperationException("No room for the original disc selector.");
        return Math.Min(1f, available / preferred);
    }

    private DiscLayout? _discLayout;

    private DiscLayout AttachDiscTab(Root tab)
    {
        var parent = _api.Call(Transform(tab.Target), "get_parent");
        var selector = _api.Call(parent, "get_parent");
        if (_discLayout is null)
            _discLayout = new DiscLayout(this, selector);
        return _discLayout.Attach(selector);
    }

    // One reversible scale for all extension tabs, including tabs from different
    // windows. Reflow only when tab contents change, never on every input tick.
    private sealed class DiscLayout : IDisposable
    {
        private readonly NativeUiInputBackend _owner;
        private readonly Root _selector;
        private readonly SemanticTargetRegistry _targets;
        private readonly MutationCoordinator _changes;
        private readonly int _scene;
        private readonly string _identity;
        private IMutationLease<NativeVector3>? _scale;
        private bool _dirty, _disposed;
        private int _tabs;
        private NativeRuntime Api => _owner._api;

        internal DiscLayout(NativeUiInputBackend owner, IntPtr selector)
        {
            _owner = owner;
            _scene = owner.RequireOfficialScene();
            _identity = owner.SceneIdentity;
            var logger = owner._log ?? throw new NotSupportedException("No scoped UI logger.");
            _targets = new(owner._main, logger);
            _changes = new(_targets, owner._main, logger);
            _selector = owner.HoldOfficialObject(selector, "disc selector layout", unity: true);
        }

        internal DiscLayout Attach(IntPtr selector)
        {
            if (_disposed || selector != _selector.Target || _owner.RequireOfficialScene() != _scene)
                throw new TargetExpiredException("The original disc selector has changed.");
            _tabs++;
            Invalidate();
            return this;
        }

        internal void Invalidate() => _dirty = true;

        internal void Detach()
        {
            if (_disposed) return;
            if (--_tabs == 0) Dispose();
            else Invalidate();
        }

        internal void Refresh()
        {
            if (!_dirty || _disposed) return;
            _dirty = false;
            var selector = _selector.Target;
            bool Live() => _owner.Alive(selector) && _owner.SceneIdentity == _identity;
            float Width(IntPtr target) => Api.Unbox<NativeRect>(Api.Call(target, "get_rect")).Width;
            float Left(IntPtr target) => Api.Unbox<Vec2>(Api.Call(target, "get_anchoredPosition")).X;
            NativeVector3 Read() => Api.Unbox<NativeVector3>(Api.Call(selector, "get_localScale"));
            if (!Live()) return;
            using var bar = _owner.HoldOfficialObject(Api.Call(selector, "get_parent"), "top bar", unity: true);
            using var expected = _owner.StockChild(bar, "DiscSelector");
            if (expected.Target != selector) throw new TargetExpiredException("Unexpected disc selector owner.");
            using var sort = _owner.StockChild(bar, "Sort");
            using var key = _owner.StockChild(sort, "KeyHint");
            using var label = _owner.StockChild(key, "Text");
            var rebuild = _owner.C("UnityEngine.UI.dll", "UnityEngine.UI", "LayoutRebuilder");
            Api.CallStatic(rebuild, "ForceRebuildLayoutImmediate", A.Ref(selector));
            Api.CallStatic(rebuild, "ForceRebuildLayoutImmediate", A.Ref(sort.Target));
            var sortWidth = Math.Max(Width(sort.Target), Width(key.Target) - Left(key.Target) +
                Width(label.Target) - Left(label.Target)) - Left(sort.Target);
            var fit = FitDiscSelector(Width(bar.Target), Left(selector), sortWidth, Width(selector));
            var value = new NativeVector3(fit, fit, 1f);
            if (_scale is not null)
            {
                if (!_scale.IsActive) return;
                var update = _scale.SetValue(value);
                if (!update.Success) throw new InvalidOperationException(update.Error!.Message);
                return;
            }
            if (fit >= 1f || Read() != new NativeVector3(1f, 1f, 1f)) return;
            var target = _targets.Register($"level-list/{_scene}/disc-selector", Read, Live);
            if (!target.Success) throw new InvalidOperationException(target.Error!.Message);
            var channel = _changes.Register(target.Value!, "localScale",
                next => Api.CallTyped(selector, "set_localScale", new[] { "UnityEngine.Vector3" }, A.Value(next)),
                MutationStrategy.Exclusive, ExternalWritePolicy.PreserveExternalAndInvalidate);
            if (!channel.Success) throw new InvalidOperationException(channel.Error!.Message);
            var lease = channel.Value!.AcquireExclusive("rizline.game.disc-tabs", value);
            if (!lease.Success) throw new InvalidOperationException(lease.Error!.Message);
            _scale = lease.Value!;
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            if (_owner._discLayout == this) _owner._discLayout = null;
            try { _scale?.Dispose(); }
            finally
            {
                try { _changes.Dispose(); }
                finally { try { _targets.Dispose(); } finally { _selector.Dispose(); } }
            }
        }
    }
}
