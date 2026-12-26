namespace Circus.Hosting;

// Single-threaded, like the venue it serves.
public sealed class Subscribers<T>
{
    // Replaced rather than changed, so a handler may subscribe or unsubscribe while being called.
    private Subscription[] _subscriptions = Array.Empty<Subscription>();

    public int Count => _subscriptions.Length;

    public IDisposable Add(Action<T> handler)
    {
        ArgumentNullException.ThrowIfNull(handler);

        var subscription = new Subscription(this, handler);
        _subscriptions = [.. _subscriptions, subscription];
        return subscription;
    }

    public void Notify(T item)
    {
        foreach (var subscription in _subscriptions)
        {
            if (subscription.Active)
                subscription.Handler(item);
        }
    }

    private sealed class Subscription(Subscribers<T> owner, Action<T> handler) : IDisposable
    {
        public Action<T> Handler { get; } = handler;

        public bool Active { get; private set; } = true;

        public void Dispose()
        {
            if (!Active) return;

            Active = false;
            owner._subscriptions = owner._subscriptions.Where(s => s != this).ToArray();
        }
    }
}
