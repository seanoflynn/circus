using Circus.Actions;
using Circus.Agents;
using Circus.Events;
using Circus.Hosting;
using Circus.Sequencing;
using Circus.Sessions;
using Circus.Time;
using NUnit.Framework;

namespace Circus.Tests.Orders;

// A client order id is reserved for the trading day it was used in, and for longer only while the
// order it names is still live. Holding every id for the life of the book is a leak in any venue
// that stays up.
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
        Assert.AreEqual(1, _book.ReservedClientOrderIds);

        _time = Day.AddDays(1).AddHours(9);
        Open();
        Close();
        Assert.AreEqual(0, _book.ReservedClientOrderIds);
    }

    [Test]
    public void AWeekOfAgentFlow_ReservesNoMoreIdsThanItStartedWith()
    {
        var clock = new ManualClock(Day);
        var group = new InstrumentGroup(Day);
        var book = new OrderBook(Gold);
        group.Add(book, new MarketSchedule(new(0, 1, 0), new(0, 2, 0), new(23, 59, 0)));

        var swarm = new AgentSwarm(new VenueLoop(group, clock));
        for (var i = 0; i < 2; i++)
            swarm.Add(new LiquidityAgent($"A{i}", new[] {Gold},
                new LiquidityAgentOptions(ReferencePrice: 10000, Aggression: 0.1,
                    Validity: new OrderValidity.Day()), seed: i));

        for (var day = 0; day < 7; day++)
        {
            AgentSwarm.Run(swarm, clock, TimeSpan.FromMinutes(1), 24 * 60 - 1);
            Assert.AreEqual(0, book.ReservedClientOrderIds, $"day {day} left ids behind");
            AgentSwarm.Run(swarm, clock, TimeSpan.FromMinutes(1), 1);
        }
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
