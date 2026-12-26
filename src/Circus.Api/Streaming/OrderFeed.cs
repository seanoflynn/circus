using Circus.Api.Contracts;
using Circus.Api.Orders;
using Circus.Events;
using Circus.Hosting;

namespace Circus.Api.Streaming;

// One company's own events, numbered. Touched only on the venue's turn.
public sealed class OrderFeed
{
    private readonly Subscribers<OrdersMessage> _subscribers = new();

    private long _sequence;

    public OpenOrders OpenOrders { get; } = new();

    public IDisposable Subscribe(Action<ServerMessage> send)
    {
        send(new OrdersSnapshot(_sequence, OpenOrders.All.Select(o => o.ToView()).ToList()));

        return _subscribers.Add(send);
    }

    public void Apply(OrderEvent ev)
    {
        OpenOrders.Apply(ev);
        _subscribers.Notify(new OrdersMessage(++_sequence, ev.ToUpdate()));
    }
}
