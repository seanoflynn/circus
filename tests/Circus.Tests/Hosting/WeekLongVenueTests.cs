using Circus.Agents;
using Circus.Api.Streaming;
using Circus.Hosting;
using Circus.MarketData;
using Circus.Sequencing;
using Circus.Sessions;
using Circus.Time;
using NUnit.Framework;

namespace Circus.Tests.Hosting;

[TestFixture]
public class WeekLongVenueTests
{
    [Test]
    public void AWeekOfTrading_LeavesMemoryWhereItWas()
    {
        var gold = new Instrument("GOLD", 10);
        var start = new DateTime(2026, 1, 5, 0, 0, 0, DateTimeKind.Utc);
        var clock = new ManualClock(start);
        var group = new InstrumentGroup(start);
        group.Add(gold, new MarketSchedule(new(0, 1, 0), new(0, 2, 0), new(23, 59, 0)));

        // everything the server keeps for as long as a venue is up
        var loop = new VenueLoop(group, clock);
        var market = new MarketFeed(gold.Symbol);
        var orders = new OrderFeed();
        loop.SubscribePublic(MarketDataChannel.DefaultName, market.Apply);
        loop.SubscribePrivate("A0", orders.Apply);

        var swarm = new AgentSwarm(loop);
        for (var i = 0; i < 2; i++)
            swarm.Add(new LiquidityAgent($"A{i}", new[] {gold},
                new LiquidityAgentOptions(Aggression: 0.1, Validity: new OrderValidity.Day()), seed: i));

        var messages = 0;
        var afterTwoDays = 0L;

        for (var day = 1; day <= 7; day++)
        {
            AgentSwarm.Run(swarm, clock, TimeSpan.FromSeconds(10), 24 * 360, _ => messages++);
            if (day == 2) afterTwoDays = GC.GetTotalMemory(forceFullCollection: true);
        }

        var grown = GC.GetTotalMemory(forceFullCollection: true) - afterTwoDays;
        GC.KeepAlive(swarm);
        GC.KeepAlive(market);

        Assert.Greater(messages, 50_000, "expected a busy week");
        Assert.Less(grown, 2_000_000, "bytes still held that were not held after two days");
    }
}
