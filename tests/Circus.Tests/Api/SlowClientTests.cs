using System.Diagnostics;
using Circus.Actions;
using Circus.Api.Venues;
using NUnit.Framework;

namespace Circus.Tests.Api;

[TestFixture]
public class SlowClientTests
{
    [Test]
    public async Task AClientThatStopsReading_IsDropped_AndNobodyElseNotices()
    {
        await using var server = await ApiServer.StartAsync(("Stream:QueueCapacity", "2000"));
        await using var stuck = await StreamClient.ConnectAsync(server, ApiServer.Alice);
        await using var healthy = await StreamClient.ConnectAsync(server, ApiServer.Bob);

        foreach (var client in new[] {stuck, healthy})
        {
            await client.SendAsync(new {type = "subscribe", channel = "marketData", symbol = "GOLD"});
            await client.ExpectAsync("marketSnapshot");
        }

        var received = 0L;
        var reading = Task.Run(async () =>
        {
            while (await healthy.ReceiveAsync() is { } update)
            {
                var sequence = update["sequence"].GetValue<long>();
                if (received != 0 && sequence != received + 1)
                    throw new InvalidOperationException($"{sequence} came after {received}");
                received = sequence;
            }

            throw new InvalidOperationException($"dropped the wrong client: {healthy.CloseReason}");
        });

        // Enough to fill the buffers in between, however large the machine makes them. The healthy
        // client is given time to keep up, which the stuck one has no use for.
        var market = server.Venues.Venues.Single(v => v.Id == "main");
        var running = Stopwatch.StartNew();
        var next = 0;

        while (await Subscribers(market) == 2 && running.Elapsed < TimeSpan.FromSeconds(60))
        {
            var target = received + 500;
            await market.Host.InvokeAsync(venue =>
            {
                for (var i = 0; i < 250; i++)
                {
                    next++;
                    venue.Submit(Buy($"L{next}"));
                    venue.Submit(new CancelOrder
                    {
                        Symbol = "GOLD", CompanyId = "Load", ClientOrderId = $"C{next}",
                        PreviousClientOrderId = $"L{next}"
                    });
                }
            });

            while (received < target && !reading.IsCompleted) await Task.Delay(1);
            if (reading.IsCompleted) await reading;
        }

        Assert.AreEqual(1, await Subscribers(market), $"after {next} orders");
        Assert.IsFalse(reading.IsCompleted);
    }

    private static Task<int> Subscribers(Venue venue) =>
        venue.Host.InvokeAsync(_ => venue.MarketOf("GOLD").Subscribers);

    private static CreateLimitOrder Buy(string id) => new()
    {
        Symbol = "GOLD", CompanyId = "Load", ClientOrderId = id, Side = Side.Buy, Quantity = 1, Price = 100,
        OrderValidity = new OrderValidity.Day()
    };
}
