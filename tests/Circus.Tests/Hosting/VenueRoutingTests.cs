using System.Text.Json;
using Circus.Events;
using Circus.MarketData;
using NUnit.Framework;
using static Circus.Tests.Hosting.HostedVenue;

namespace Circus.Tests.Hosting;

[TestFixture]
public class VenueRoutingTests
{
    [Test]
    public void ATrade_TellsEachSideAboutItsOwnFillOnly()
    {
        var venue = new HostedVenue();
        var buyer = new List<OrderEvent>();
        var seller = new List<OrderEvent>();
        venue.Loop.SubscribePrivate("Buyer", buyer.Add);
        venue.Loop.SubscribePrivate("Seller", seller.Add);
        venue.PumpAt(Trading);

        venue.Loop.Submit(Limit("Buyer", "B1", Side.Buy, 3, 100));
        venue.Loop.Submit(Limit("Seller", "S1", Side.Sell, 3, 100));
        venue.Loop.Pump();

        Assert.AreEqual(new[] {typeof(CreateOrderConfirmed), typeof(FillOrderConfirmed)},
            buyer.Select(e => e.GetType()).ToArray());
        Assert.IsTrue(buyer.All(e => e.CompanyId == "Buyer"));
        Assert.IsTrue(seller.All(e => e.CompanyId == "Seller"));

        // not only addressed to the right company, but holding nothing about the other one
        Assert.IsFalse(JsonSerializer.Serialize<object>(buyer.Last()).Contains("Seller"));
        Assert.IsFalse(JsonSerializer.Serialize<object>(seller.Last()).Contains("Buyer"));
    }

    [Test]
    public void PublicMessages_NameNoCompany()
    {
        var venue = new HostedVenue();
        var messages = new List<ChannelMessage>();
        venue.Loop.SubscribePublic(MarketDataChannel.DefaultName, messages.Add);
        venue.PumpAt(Trading);

        venue.Loop.Submit(Limit("Buyer", "OrderB", Side.Buy, 3, 100));
        venue.Loop.Submit(Limit("Seller", "OrderS", Side.Sell, 2, 100));
        venue.Loop.Pump();

        Assert.IsTrue(messages.Any(m => m.Data is TradeDataEvent));
        foreach (var message in messages)
        {
            var text = JsonSerializer.Serialize<object>(message.Data);
            foreach (var secret in new[] {"Buyer", "Seller", "OrderB", "OrderS"})
                Assert.IsFalse(text.Contains(secret), text);
        }
    }

    [Test]
    public void EveryChannel_ReachesItsOwnSubscribers()
    {
        var venue = new HostedVenue(("depth", FeedProducts.ByPrice), ("trades", FeedProducts.Trades));
        var depth = new List<ChannelMessage>();
        var trades = new List<ChannelMessage>();
        venue.Loop.SubscribePublic("depth", depth.Add);
        venue.Loop.SubscribePublic("trades", trades.Add);
        venue.PumpAt(Trading);

        venue.Loop.Submit(Limit("Buyer", "B1", Side.Buy, 3, 100));
        venue.Loop.Submit(Limit("Seller", "S1", Side.Sell, 3, 100));
        venue.Loop.Pump();

        Assert.IsTrue(depth.All(m => m.Data is MarketByPriceDeltaEvent));
        Assert.IsInstanceOf<TradeDataEvent>(trades.Single().Data);
    }

    [Test]
    public void AnUnknownChannel_Refused()
    {
        Assert.Throws<ArgumentException>(() => new HostedVenue().Loop.SubscribePublic("nope", _ => { }));
    }

    [Test]
    public void Unsubscribing_WhileBeingNotified_StopsAtOnceAndLeavesTheOthers()
    {
        var venue = new HostedVenue();
        var first = 0;
        var second = 0;
        IDisposable subscription = null;
        subscription = venue.Loop.SubscribePrivate("Buyer", _ =>
        {
            first++;
            subscription.Dispose();
        });
        venue.Loop.SubscribePrivate("Buyer", _ => second++);
        venue.PumpAt(Trading);

        venue.Loop.Submit(Limit("Buyer", "B1", Side.Buy, 3, 100));
        venue.Loop.Submit(Limit("Buyer", "B2", Side.Buy, 3, 100));
        venue.Loop.Pump();

        Assert.AreEqual(1, first);
        Assert.AreEqual(2, second);
    }
}
