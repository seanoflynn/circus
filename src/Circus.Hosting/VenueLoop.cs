using Circus.Actions;
using Circus.MarketData;
using Circus.Sequencing;
using Circus.Time;

namespace Circus.Hosting;

// Single-threaded, like everything it drives. Whatever hosts it decides which thread that is.
public sealed class VenueLoop
{
    private readonly InstrumentGroup _group;
    private readonly LiveDriver _driver;
    private readonly IReadOnlyList<MarketDataChannel> _channels;

    // The group must be complete: a channel added afterwards is not published.
    public VenueLoop(InstrumentGroup group, IClock clock)
    {
        _group = group ?? throw new ArgumentNullException(nameof(group));
        _driver = new LiveDriver(group.Sequencer, clock ?? throw new ArgumentNullException(nameof(clock)));
        _channels = group.ChannelNames.Select(group.ChannelNamed).ToList();
    }

    public IReadOnlyList<string> Symbols => _group.Symbols;

    public IReadOnlyList<string> Channels => _group.ChannelNames;

    public void Submit(OrderBookAction action) => _driver.Submit(action);

    public PumpResult Pump()
    {
        var dispatched = _driver.Tick();
        if (dispatched.Count == 0)
            return PumpResult.Nothing;

        var published = new List<Published>();

        foreach (var item in dispatched)
        {
            foreach (var channel in _channels)
            {
                foreach (var message in channel.Publish(item.Events))
                    published.Add(new Published(channel.Name, message));
            }
        }

        return new PumpResult(dispatched, published);
    }
}
