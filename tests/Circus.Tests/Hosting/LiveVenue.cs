using Circus.Actions;
using Circus.Events;
using Circus.Hosting;
using Circus.Sequencing;
using Circus.Sessions;
using Circus.Time;

namespace Circus.Tests.Hosting;

// A hosted venue on the real clock, whose schedule stays out of the way.
internal static class LiveVenue
{
    public static VenueHost Create(string id = "venue", int capacity = 1024, IOrderBook book = null)
    {
        var clock = new MonotonicClock();
        var now = clock.GetCurrentTime();
        var group = new InstrumentGroup(now);

        group.Add(book ?? new OrderBook(HostedVenue.Gold), Quiet(now));

        var loop = new VenueLoop(group, clock);
        loop.Submit(new OpenTrading {Symbol = HostedVenue.Gold.Symbol});
        return new VenueHost(id, loop, clock, capacity);
    }

    // Its first boundary is hours away whatever time the test runs at.
    private static MarketSchedule Quiet(DateTime now)
    {
        var hour = (now.Hour + 6) % 24;
        return new MarketSchedule(new(hour, 0, 0), new(hour, 10, 0), new(hour, 20, 0));
    }

    // Fails instead of hanging when a venue has stopped answering.
    public static Task<T> Soon<T>(this Task<T> task) => task.WaitAsync(TimeSpan.FromSeconds(10));

    public static Task Soon(this Task task) => task.WaitAsync(TimeSpan.FromSeconds(10));

    public sealed class ExplodingBook : IOrderBook
    {
        public string Symbol => HostedVenue.Gold.Symbol;

        public OrderBookStatus Status => OrderBookStatus.Open;

        public IReadOnlyList<OrderBookEvent> Process(OrderBookAction action) =>
            action is HaltTrading ? throw new InvalidOperationException("boom") : Array.Empty<OrderBookEvent>();
    }
}
