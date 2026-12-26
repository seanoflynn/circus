using Circus.Events;

namespace Circus.Api.Orders;

// One company's live orders, kept from its own events. Touched only on the venue's turn.
public sealed class OpenOrders
{
    private readonly Dictionary<(string Symbol, string ClientOrderId), Order> _orders = new();

    public IReadOnlyList<Order> All =>
        _orders.Values.OrderBy(o => o.CreatedTime).ThenBy(o => o.ClientOrderId, StringComparer.Ordinal).ToList();

    public void Apply(OrderEvent ev)
    {
        if (ev is not OrderConfirmedEvent confirmed) return;

        if (ev is UpdateOrderConfirmed updated)
            _orders.Remove((ev.Symbol, updated.PreviousClientOrderId));
        if (ev is CancelOrderConfirmed cancelled)
            _orders.Remove((ev.Symbol, cancelled.PreviousClientOrderId));

        var key = (ev.Symbol, confirmed.Order.ClientOrderId);

        if (confirmed.Order.Status is OrderStatus.Working or OrderStatus.Hidden)
            _orders[key] = confirmed.Order;
        else
            _orders.Remove(key);
    }
}
