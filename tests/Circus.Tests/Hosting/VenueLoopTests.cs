using Circus.Actions;
using Circus.Events;
using Circus.MarketData;
using NUnit.Framework;
using static Circus.Tests.Hosting.HostedVenue;

namespace Circus.Tests.Hosting;

[TestFixture]
public class VenueLoopTests
{
    [Test]
    public void NothingDue_PumpsNothing()
    {
        var venue = new HostedVenue();

        var result = venue.Loop.Pump();

        Assert.IsEmpty(result.Dispatched);
        Assert.IsEmpty(result.Published);
    }

    [Test]
    public void ASubmittedCommand_IsDispatchedByTheNextPump()
    {
        var venue = new HostedVenue();
        venue.PumpAt(Trading);

        venue.Loop.Submit(Limit("Buyer", "B1", Side.Buy, 3, 100));
        var result = venue.Loop.Pump();

        Assert.IsInstanceOf<CreateLimitOrder>(result.Dispatched.Single().Action);
        Assert.IsInstanceOf<CreateOrderConfirmed>(result.Dispatched.Single().Events[0]);
        Assert.IsNotEmpty(result.Published);
    }

    [Test]
    public void AGroupWithSeveralChannels_PublishesEachWithItsOwnNumbers()
    {
        var venue = new HostedVenue(("depth", FeedProducts.ByPrice), ("orders", FeedProducts.ByOrder));
        venue.PumpAt(Trading);

        venue.Loop.Submit(Limit("Buyer", "B1", Side.Buy, 3, 100));
        var result = venue.Loop.Pump();

        Assert.IsInstanceOf<MarketByPriceDeltaEvent>(result.On("depth").Single().Data);
        Assert.IsInstanceOf<MarketByOrderDeltaEvent>(result.On("orders").Single().Data);
        Assert.AreEqual(1, result.On("depth").Single().Sequence);
        Assert.AreEqual(1, result.On("orders").Single().Sequence);
    }

    [Test]
    public void TheEndOfTheTradingDay_IsAnnouncedAfterTheOrdersItExpires()
    {
        var venue = new HostedVenue();
        var seen = new List<string>();
        venue.Loop.SubscribePrivate("Buyer", ev => seen.Add(ev.GetType().Name));
        venue.Loop.SubscribeTradingDayEnd(symbol => seen.Add(symbol));
        venue.PumpAt(Trading);
        venue.Loop.Submit(Limit("Buyer", "B1", Side.Buy, 3, 100));
        venue.Loop.Pump();

        venue.Loop.Submit(new CloseTrading {Symbol = Gold.Symbol, EndsTradingDay = false});
        venue.Loop.Pump();
        Assert.IsFalse(seen.Contains(Gold.Symbol));

        venue.PumpAt(Trading.Date.AddHours(17));

        Assert.AreEqual(new[] {nameof(CreateOrderConfirmed), nameof(ExpireOrderConfirmed), Gold.Symbol},
            seen.ToArray());
    }
}
