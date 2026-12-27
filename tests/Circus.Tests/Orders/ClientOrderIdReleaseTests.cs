using Circus.Actions;
using Circus.Events;
using NUnit.Framework;

namespace Circus.Tests.Orders;

[TestFixture]
public class ClientOrderIdReleaseTests
{
    private static readonly Instrument Gold = new("GCZ6", 10);
    private static readonly DateTime Day = new(2026, 1, 5, 0, 0, 0, DateTimeKind.Utc);

    private OrderBook _book;
    private DateTime _time;

    [SetUp]
    public void SetUp()
    {
        _book = new OrderBook(Gold);
        _time = Day.AddHours(9);
        Open();
    }

    [Test]
    public void EndOfDay_FinishedOrder_IdCanBeUsedAgain()
    {
        Send(Limit("Buy1", new OrderValidity.Day()));
        Close();
        Open();

        Assert.IsInstanceOf<CreateOrderConfirmed>(Send(Limit("Buy1", new OrderValidity.Day()))[0]);
    }

    [Test]
    public void IntradayClose_FinishedOrder_IdStaysReserved()
    {
        Send(Limit("Buy1", new OrderValidity.Day()));
        Send(Cancel("Cancel1", "Buy1"));
        Close(endsTradingDay: false);
        Open();

        var rejected = Send(Limit("Buy1", new OrderValidity.Day()))[0] as CreateOrderRejected;
        Assert.IsNotNull(rejected);
        Assert.AreEqual(OrderRejectedReason.OrderIdAlreadyUsed, rejected.Reason);
    }

    [Test]
    public void EndOfDay_LiveGtcOrder_CanStillBeCancelledByItsId()
    {
        Send(Limit("Buy1", new OrderValidity.GoodTilCanceled()));
        Close();
        Open();

        Assert.IsInstanceOf<CancelOrderConfirmed>(Send(Cancel("Cancel1", "Buy1"))[0]);
    }

    [Test]
    public void EndOfDay_LiveOrderThatWasRenamed_KeepsItsOldIdReserved()
    {
        Send(Limit("Buy1", new OrderValidity.GoodTilCanceled()));
        Send(new UpdateOrder
        {
            Symbol = Gold.Symbol, CompanyId = "Company1", ClientOrderId = "Buy2",
            PreviousClientOrderId = "Buy1", Price = 90
        });
        Close();
        Open();

        var rejected = Send(Limit("Buy1", new OrderValidity.Day()))[0] as CreateOrderRejected;
        Assert.IsNotNull(rejected);
        Assert.AreEqual(OrderRejectedReason.OrderInBook, rejected.Reason);
        Assert.IsInstanceOf<CancelOrderConfirmed>(Send(Cancel("Cancel1", "Buy2"))[0]);
    }

    [Test]
    public void EndOfDay_GtdOrder_KeepsItsIdUntilTheDayItExpires()
    {
        var tomorrow = DateOnly.FromDateTime(Day).AddDays(1);
        Send(Limit("Buy1", new OrderValidity.GoodTilDate {Date = tomorrow}));

        Close();
        Open();
        var rejected = Send(Limit("Buy1", new OrderValidity.Day()))[0] as CreateOrderRejected;
        Assert.IsNotNull(rejected);
        Assert.AreEqual(OrderRejectedReason.OrderInBook, rejected.Reason);

        _time = Day.AddDays(1).AddHours(12);
        Close();
        Open();
        Assert.IsInstanceOf<CreateOrderConfirmed>(Send(Limit("Buy1", new OrderValidity.Day()))[0]);
    }

    private static CreateLimitOrder Limit(string id, OrderValidity validity) => new()
    {
        Symbol = Gold.Symbol, CompanyId = "Company1", ClientOrderId = id,
        OrderValidity = validity, Side = Side.Buy, Quantity = 5, Price = 100
    };

    private static CancelOrder Cancel(string id, string previous) => new()
    {
        Symbol = Gold.Symbol, CompanyId = "Company1", ClientOrderId = id, PreviousClientOrderId = previous
    };

    private void Open() => Send(new OpenTrading
        {Symbol = Gold.Symbol, TradeDate = DateOnly.FromDateTime(_time)});

    private void Close(bool endsTradingDay = true) => Send(new CloseTrading
        {Symbol = Gold.Symbol, EndsTradingDay = endsTradingDay, TradeDate = DateOnly.FromDateTime(_time)});

    private IReadOnlyList<OrderBookEvent> Send(OrderBookAction action)
    {
        _time = _time.AddSeconds(1);
        return _book.Process(action with {Time = _time});
    }
}
