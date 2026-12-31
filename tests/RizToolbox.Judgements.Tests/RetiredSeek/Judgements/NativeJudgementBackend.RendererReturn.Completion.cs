using RizToolbox.Adapter.Gameplay;
using RizToolbox.Runtime;
using RizToolbox.Runtime.Hooks;
using A = RizToolbox.Runtime.NativeRuntime.Arg;

namespace RizToolbox.Adapter.Judgements;

internal sealed partial class NativeJudgementBackend
{
    private void AttachEarlyRendererCompletion(NativeSeekRendererBorrowWindow window, IntPtr module, ExactHookBroker broker,
        NativeFirstInstall producer)
    {
        var source = producer.RequireTweenSourceReady();
        var callers = source.ReadRendererCompletionCallers(module);
        var metadata = _api.InspectTweenSourcesMetadata(module);
        var invoke = _api.ResolveObservedInstanceVoid0(module, metadata.OnComplete.FieldClass, "Invoke", producer.ImageProfile.UnityRva, producer.ImageProfile);
        var component = _api.Class("UnityEngine.CoreModule.dll", "UnityEngine", "Component");
        var gameObject = _api.Class("UnityEngine.CoreModule.dll", "UnityEngine", "GameObject");
        var getGameObject = _api.InspectDeclaredMethod(component, "get_gameObject", Array.Empty<string>(), "UnityEngine.GameObject", module);
        var children = _api.InspectDeclaredMethod(gameObject, "GetComponentsInternal", new[] { "System.Type", "System.Boolean",
            "System.Boolean", "System.Boolean", "System.Boolean", "System.Object" }, "System.Array", module);
        var enabled = _api.InspectExactDeclaredReadField(metadata.TweenClass, "useOnComplete", "System.Boolean", false, 0x46);
        window.AttachCompletionObservation(metadata, callers, () => source.ReadRendererCompletionCallers(module), Resolve,
            (enter, exit, fault) => broker.BindNativeVoidObservationWithActivity(invoke, enter, exit, fault));
        try
        {
            window.AttachRequestedExecuteObservation(metadata, (enter, exit, fault) =>
            {
                var execute = _api.ResolveTweenOperation(module, NativeTweenOperation.ExecuteTween);
                return broker.BindNativeOperationObservation(execute, NativeOperationKind.Reference1, enter, exit, fault);
            });
        }
        catch (Exception error) { window.ExecuteUnavailable = error.Message; }
        if (NativeSeekRendererBorrowWindow.IsTriggerProbeRequested())
            try { AttachRendererStartEvents(window, module, _api.Class("Assembly-CSharp.dll", "InLevel", "EasyPoolChild"), invoke, broker, producer); }
            catch (Exception error) { window.StartEventsUnavailable = error.Message; }

        NativeSeekRendererBorrowWindow.CompletionOwner? Resolve(NativeRuntime.RootHandle child)
        {
            using var temporary = new Roots();
            NativeRuntime.RootHandle? gameObjectRoot = null, array = null;
            _api.InvokeReferenceWithPublication(getGameObject.MethodInfo, child.Target, value =>
            {
                if (value != IntPtr.Zero) gameObjectRoot = temporary.Add(_api.RetainExactObject(value, gameObject));
            });
            if (gameObjectRoot is null) return null;
            var type = temporary.Add(_api.Root(_api.Type(metadata.TweenClass)));
            using var typed = A.Value(true);
            using var recurse = A.Value(false);
            using var inactive = A.Value(true);
            using var reverse = A.Value(false);
            _api.InvokeReferenceWithPublication(children.MethodInfo, gameObjectRoot.Target, value =>
            {
                if (value != IntPtr.Zero) array = temporary.Add(_api.RetainExactObject(value, metadata.Playing.FieldClass));
            }, A.Ref(type.Target), typed, recurse, inactive, reverse, A.Ref(IntPtr.Zero));
            if (array is null) return null;
            var tweens = new Dictionary<IntPtr, NativeRuntime.RootHandle>();
            var rows = _api.ReadRootedReferenceArrayWithPublication(array, metadata.Playing.FieldClass, metadata.TweenClass, 4,
                (_, value) =>
                {
                    if (value != IntPtr.Zero && !tweens.ContainsKey(value))
                        tweens.Add(value, temporary.Add(_api.RetainExactObject(value, metadata.TweenClass)));
                });
            if (rows.Length is not (2 or 4) || tweens.Count != rows.Length) return null;
            var enabledTweens = tweens.Where(tween => _api.ReadExactField<bool>(tween.Value, enabled)).Take(2).ToArray();
            if (enabledTweens.Length != 1) return null;
            var owner = enabledTweens[0];
            NativeRuntime.RootHandle? eventRoot = null;
            _api.PublishExactReferenceField(owner.Value, metadata.OnComplete, pointer =>
            {
                if (pointer != IntPtr.Zero) eventRoot = temporary.Add(_api.RetainExactObject(pointer, metadata.OnComplete.FieldClass));
            });
            if (eventRoot is null) return null;
            var eventAddress = eventRoot.Target;
            var retained = new List<NativeRuntime.RootHandle>(tweens.Count + 1);
            try
            {
                retained.Add(_api.RetainExactObject(owner.Key, metadata.TweenClass));
                retained.Add(_api.RetainExactObject(eventAddress, metadata.OnComplete.FieldClass));
                foreach (var address in tweens.Keys.Where(address => address != owner.Key))
                    retained.Add(_api.RetainExactObject(address, metadata.TweenClass));
                var result = new NativeSeekRendererBorrowWindow.CompletionOwner(owner.Key, eventAddress,
                    retained[0], retained[1], retained.Skip(2).ToArray());
                // Transfer the persistent roots only after all temporary handles have released successfully.
                temporary.Dispose();
                return result;
            }
            catch
            {
                foreach (var root in retained)
                    try { root.Dispose(); } catch { }
                throw;
            }
        }
    }
}
