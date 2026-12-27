using Circus.Actions;
using Circus.Events;
using NUnit.Framework;

namespace Circus.Tests.Orders;

[TestFixture]
public class CorrelationIdTests
{
    private static readonly Instrument Gold = new("GCZ6", 10);

    private OrderBook _book;
    private DateTime _time;

    [SetUp]
    public void SetUp()
    {
        _book = new OrderBook(Gold);
        _time = new DateTime(2026, 1, 5, 9, 0, 0, DateTimeKind.Utc);
        Send(new OpenTrading {Symbol = Gold.Symbol});
    }

    [Test]
    public void StaysTheSame_WhileTheClientOrderIdChanges()
    {
        var created = Order(Send(Limit("C1", correlationId: "Mine")));
        var updated = Order(Send(Update("C2", "C1", 90)));
        var cancelled = Order(Send(Cancel("C3", "C2")));

        Assert.AreEqual(new[] {"C1", "C2", "C3"},
            new[] {created.ClientOrderId, updated.ClientOrderId, cancelled.ClientOrderId});
        Assert.AreEqual(new[] {"Mine", "Mine", "Mine"},
            new[] {created.CorrelationId, updated.CorrelationId, cancelled.CorrelationId});
    }

    [TestCase(null)]
    [TestCase("")]
    public void LeftOut_IsTheFirstClientOrderId(string correlationId)
    {
        Send(Limit("C1", correlationId));

        Assert.AreEqual("C1", Order(Send(Update("C2", "C1", 90))).CorrelationId);
    }

    [Test]
    public void IsOnBothSidesOfATrade_EachWithItsOwn()
    {
        Send(Limit("B1", "Buyer's"));

        var fills = Send(Limit("S1", "Seller's") with {CompanyId = "Company2", Side = Side.Sell})
            .OfType<FillOrderConfirmed>().ToDictionary(f => f.CompanyId, f => f.Order.CorrelationId);

        Assert.AreEqual("Buyer's", fills["Company1"]);
        Assert.AreEqual("Seller's", fills["Company2"]);
    }

    [Test]
    public void IsOnARejectedAmendAndCancel()
    {
        Send(Limit("C1", "Mine"));

        Assert.AreEqual("Mine", Rejected(Send(Update("C2", "C1", 95))).CorrelationId);
        Send(Cancel("C3", "C1"));
        Assert.AreEqual("Mine", Rejected(Send(Cancel("C4", "C3"))).CorrelationId);
        Assert.IsNull(Rejected(Send(Cancel("C5", "Unknown"))).CorrelationId);
    }

    [Test]
    public void IsOnARejectedCreate()
    {
        Assert.AreEqual("Mine", Rejected(Send(Limit("C1", "Mine") with {Quantity = 0})).CorrelationId);
    }

    [Test]
    public void TooLong_Rejected()
    {
        Assert.AreEqual(OrderRejectedReason.CorrelationIdTooLong,
            Rejected(Send(Limit("C1", new string('x', 65)))).Reason);
        Assert.IsInstanceOf<CreateOrderConfirmed>(Send(Limit("C1", new string('x', 64)))[0]);
    }

    [Test]
    public void NamingAnIdTheOrderNoLongerCarries_Rejected()
    {
        Send(Limit("C1", "Mine"));
        Send(Update("C2", "C1", 90));

        var update = Rejected(Send(Update("C3", "C1", 80)));
        var cancel = Rejected(Send(Cancel("C4", "C1")));

        Assert.AreEqual(OrderRejectedReason.OrderNotInBook, update.Reason);
        Assert.AreEqual(OrderRejectedReason.OrderNotInBook, cancel.Reason);
        Assert.AreEqual("Mine", update.CorrelationId);
        Assert.IsInstanceOf<UpdateOrderConfirmed>(Send(Update("C5", "C2", 80))[0]);
    }

    private static CreateLimitOrder Limit(string id, string correlationId) => new()
    {
        Symbol = Gold.Symbol, CompanyId = "Company1", ClientOrderId = id, CorrelationId = correlationId,
        OrderValidity = new OrderValidity.Day(), Side = Side.Buy, Quantity = 5, Price = 100
    };

    private static UpdateOrder Update(string id, string previous, decimal price) => new()
    {
        Symbol = Gold.Symbol, CompanyId = "Company1", ClientOrderId = id, PreviousClientOrderId = previous,
        Price = price
    };

    private static CancelOrder Cancel(string id, string previous) => new()
    {
        Symbol = Gold.Symbol, CompanyId = "Company1", ClientOrderId = id, PreviousClientOrderId = previous
    };

    private static Order Order(IReadOnlyList<OrderBookEvent> events) => ((OrderConfirmedEvent) events[0]).Order;

    private static OrderRejectedEvent Rejected(IReadOnlyList<OrderBookEvent> events) =>
        (OrderRejectedEvent) events[0];

    private IReadOnlyList<OrderBookEvent> Send(OrderBookAction action)
    {
        _time = _time.AddSeconds(1);
        return _book.Process(action with {Time = _time});
    }
}
