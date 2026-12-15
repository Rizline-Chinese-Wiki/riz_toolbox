using RizToolbox.Sdk;
using RizToolbox.Core.Diagnostics;

namespace RizToolbox.Core;

/// <summary>Events run synchronously on the thread that constructed the hub.</summary>
public sealed class EventHub : IEventBus
{
    private readonly int _threadId = Environment.CurrentManagedThreadId;
    private readonly ILogger _log;
    private readonly Dictionary<Type, Subscription[]> _subscriptions = new();
    public CallbackPerformanceMonitor? Performance { get; set; }

    private sealed class Subscription : IDisposable
    {
        public Type Type = null!;
        public Action<object?> Handler = null!;
        public Action<Exception>? Fault;
        public int Priority;
        public bool Active = true;
        public bool IsBoundary;
        public Action<Subscription> Remove = null!;
        public void Dispose() => Remove(this);
    }

    public EventHub(ILogger log) => _log = log ?? throw new ArgumentNullException(nameof(log));

    public IDisposable Subscribe<T>(Action<T> handler, int priority = 0) => SubscribeOwned(handler, priority, null);

    internal IDisposable SubscribeOwned<T>(Action<T> handler, int priority, Action<Exception>? fault)
        => SubscribeCore(handler, priority, fault, false);

    internal IDisposable SubscribeBoundary<T>(Action<T> handler) => SubscribeCore(handler, 0, null, true);

    private IDisposable SubscribeCore<T>(Action<T> handler, int priority, Action<Exception>? fault, bool boundary)
    {
        VerifyAccess();
        if (handler is null) throw new ArgumentNullException(nameof(handler));
        var subscription = new Subscription
        {
            Type = typeof(T), Handler = message => handler((T)message!), Priority = priority,
            Fault = fault, Remove = Remove, IsBoundary = boundary
        };
        // Publish reads a stable array. Copy only when membership changes so a
        // callback can subscribe, remove itself, or publish a nested event.
        if (!_subscriptions.TryGetValue(typeof(T), out var entries)) entries = Array.Empty<Subscription>();
        var index = 0;
        while (index < entries.Length)
        {
            var prior = entries[index];
            if (prior.IsBoundary != boundary ? boundary : priority > prior.Priority) break;
            index++;
        }
        var next = new Subscription[entries.Length + 1];
        Array.Copy(entries, next, index);
        next[index] = subscription;
        Array.Copy(entries, index, next, index + 1, entries.Length - index);
        _subscriptions[typeof(T)] = next;
        return subscription;
    }

    public void Publish<T>(T message)
    {
        VerifyAccess();
        if (!_subscriptions.TryGetValue(typeof(T), out var entries)) return;
        // Snapshot permits subscribe/dispose/disable while an event is being delivered.
        foreach (var entry in entries)
        {
            if (!entry.Active) continue;
            try { entry.Handler(message); }
            catch (Exception ex)
            {
                _log.TryLog(LogLevel.Error, $"Event subscriber failed for '{typeof(T).FullName}'.", ex);
                entry.Dispose();
                try { entry.Fault?.Invoke(ex); }
                catch (Exception cleanupError) { _log.TryLog(LogLevel.Error, "Event fault cleanup failed.", cleanupError); }
            }
        }
    }

    private void Remove(Subscription subscription)
    {
        VerifyAccess();
        if (!subscription.Active) return;
        subscription.Active = false;
        if (_subscriptions.TryGetValue(subscription.Type, out var entries))
        {
            int index = Array.IndexOf(entries, subscription);
            if (index < 0) return;
            if (entries.Length == 1) { _subscriptions.Remove(subscription.Type); return; }
            var next = new Subscription[entries.Length - 1];
            Array.Copy(entries, next, index);
            Array.Copy(entries, index + 1, next, index, next.Length - index);
            _subscriptions[subscription.Type] = next;
        }
    }

    private void VerifyAccess()
    {
        if (Environment.CurrentManagedThreadId != _threadId)
            throw new InvalidOperationException("Event subscriptions and publication must run on the game main thread.");
    }
}
