using Circus.Actions;
using Circus.Agents;
using Circus.Events;
using Circus.Hosting;
using Circus.MarketData;
using NUnit.Framework;
using static Circus.Tests.Hosting.HostedVenue;

namespace Circus.Tests.Hosting;

[TestFixture]
public class VenueHostTests
{
    [Test]
    public async Task Work_RunsAgainstTheVenueAndReturnsItsAnswer()
    {
        await using var host = LiveVenue.Create();
        host.Start();

        var result = await host.InvokeAsync(venue =>
        {
            venue.Submit(Limit("Buyer", "B1", Side.Buy, 3, 100));
            return venue.Pump();
        }).Soon();

        Assert.IsInstanceOf<CreateOrderConfirmed>(result.Dispatched.Last().Events[0]);
    }

    [Test]
    public async Task WorkFromManyThreads_NeverOverlaps()
    {
        await using var host = LiveVenue.Create(capacity: 10_000);
        host.Start();
        var inside = 0;
        var overlapped = false;
        var ran = 0;

        await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Task.Run(async () =>
        {
            for (var i = 0; i < 500; i++)
            {
                await host.InvokeAsync(_ =>
                {
                    if (Interlocked.Increment(ref inside) != 1) overlapped = true;
                    ran++;
                    Interlocked.Decrement(ref inside);
                });
            }
        }))).Soon();

        Assert.IsFalse(overlapped);
        Assert.AreEqual(4000, ran);
    }

    [Test]
    public async Task SubmittedWithoutAPump_IsPumpedByTheHost()
    {
        await using var host = LiveVenue.Create();
        host.Start();
        var confirmed = new TaskCompletionSource<OrderEvent>();

        await host.InvokeAsync(venue =>
        {
            venue.SubscribePrivate("Buyer", ev => confirmed.TrySetResult(ev));
            venue.Submit(Limit("Buyer", "B1", Side.Buy, 3, 100));
        }).Soon();

        Assert.IsInstanceOf<CreateOrderConfirmed>(await confirmed.Task.Soon());
    }

    [Test]
    public async Task AnIdleVenue_WakesForATicker()
    {
        await using var host = LiveVenue.Create();
        var third = new TaskCompletionSource();
        var ticks = 0;
        host.AddTicker(TimeSpan.FromMilliseconds(5), _ =>
        {
            if (++ticks == 3) third.TrySetResult();
        });
        host.Start();

        await third.Task.Soon();
    }

    [Test]
    public async Task AnIdleVenue_WakesForItsOwnDeadline()
    {
        var pausing = new Instrument(Gold.Symbol, 10,
            PriceRestrictions: new PriceRestriction[] {new VolatilityBand(5, TimeSpan.FromMilliseconds(100))});
        await using var host = LiveVenue.Create(book: new OrderBook(pausing));
        var statuses = new List<OrderBookStatus>();
        var resumed = new TaskCompletionSource();
        host.Start();

        await host.InvokeAsync(venue =>
        {
            venue.SubscribePublic(venue.Channels[0], message =>
            {
                if (message.Data is not InstrumentStatusDataEvent status) return;

                statuses.Add(status.Status);
                if (status.Reason == OrderBookStatusChangeReason.InterruptionElapsed) resumed.TrySetResult();
            });
            venue.Submit(new OpenTrading {Symbol = Gold.Symbol, ReferencePrice = 100});
            venue.Submit(Limit("Seller", "S1", Side.Sell, 1, 200));
            venue.Submit(Limit("Buyer", "B1", Side.Buy, 1, 200));
        }).Soon();

        await resumed.Task.Soon();
        Assert.Contains(OrderBookStatus.Paused, statuses);
    }

    [Test]
    public async Task AFullQueue_RefusesRatherThanWaiting()
    {
        await using var host = LiveVenue.Create(capacity: 2);
        host.Start();
        using var release = new ManualResetEventSlim();
        var entered = new TaskCompletionSource();

        var blocking = host.InvokeAsync(_ =>
        {
            entered.SetResult();
            release.Wait();
        });
        await entered.Task.Soon();

        var queued = new[] {host.InvokeAsync(_ => { }), host.InvokeAsync(_ => { })};
        Assert.Throws<VenueBusyException>(() => host.InvokeAsync(_ => { }));

        release.Set();
        await Task.WhenAll(queued.Append(blocking)).Soon();
    }

    [Test]
    public async Task WorkThatThrows_FailsItsCallerAndNotTheVenue()
    {
        await using var host = LiveVenue.Create();
        host.Start();

        Assert.ThrowsAsync<ArgumentException>(() => host.InvokeAsync(venue =>
            venue.Submit(Limit("Buyer", "B1", Side.Buy, 3, 100) with {Symbol = "NOPE"})).Soon());

        Assert.AreEqual(1, await host.InvokeAsync(_ => 1).Soon());
        Assert.AreEqual(VenueHostStatus.Running, host.Status);
    }

    [Test]
    public async Task Stopping_AbandonsWhatIsQueued_AndRefusesWhatComesAfter()
    {
        var host = LiveVenue.Create();
        var neverRun = host.InvokeAsync(_ => 1);

        await host.StopAsync().Soon();

        Assert.ThrowsAsync<VenueStoppedException>(() => neverRun.Soon());
        Assert.Throws<VenueStoppedException>(() => host.InvokeAsync(_ => 1));
        Assert.AreEqual(VenueHostStatus.Stopped, host.Status);
    }

    [Test]
    public async Task HostedAgents_TradeWithAClient()
    {
        await using var host = LiveVenue.Create();
        var filled = new TaskCompletionSource();

        host.Start();
        var swarm = await host.InvokeAsync(venue =>
        {
            var agents = new AgentSwarm(venue);
            agents.Add(new LiquidityAgent("MM", new[] {Gold}, new LiquidityAgentOptions(ActProbability: 1), seed: 1));
            venue.SubscribePrivate("Human", ev =>
            {
                if (ev is FillOrderConfirmed) filled.TrySetResult();
            });
            venue.Submit(new OpenTrading {Symbol = Gold.Symbol});
            return agents;
        }).Soon();

        await host.InvokeAsync(venue =>
        {
            venue.Pump();
            swarm.Act(DateTime.UtcNow);
        }).Soon();
        await host.InvokeAsync(venue => venue.Submit(Limit("Human", "H1", Side.Sell, 1, 100))).Soon();

        await filled.Task.Soon();
    }
}
