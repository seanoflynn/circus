using Circus.Actions;
using Circus.Events;
using Circus.MarketData;
using Circus.Sequencing;
using Circus.Time;

namespace Circus.Hosting;

public sealed class VenueLoop
{
    private readonly InstrumentGroup _group;
    private readonly LiveDriver _driver;
    private readonly IReadOnlyList<MarketDataChannel> _channels;

    private readonly Dictionary<string, Subscribers<OrderEvent>> _private = new();
    private readonly Dictionary<string, Subscribers<ChannelMessage>> _public = new();
    private readonly Subscribers<string> _dayEnds = new();

    public VenueLoop(InstrumentGroup group, IClock clock)
    {
        _group = group ?? throw new ArgumentNullException(nameof(group));
        _driver = new LiveDriver(group.Sequencer, clock ?? throw new ArgumentNullException(nameof(clock)));
        _channels = group.ChannelNames.Select(group.ChannelNamed).ToList();

        foreach (var channel in _channels)
            _public[channel.Name] = new Subscribers<ChannelMessage>();
    }

    public IReadOnlyList<string> Symbols => _group.Symbols;

    public IReadOnlyList<string> Channels => _group.ChannelNames;

    public IDisposable SubscribePrivate(string companyId, Action<OrderEvent> handler)
    {
        ArgumentException.ThrowIfNullOrEmpty(companyId);

        if (!_private.TryGetValue(companyId, out var subscribers))
            _private[companyId] = subscribers = new Subscribers<OrderEvent>();

        return subscribers.Add(handler);
    }

    public IDisposable SubscribePublic(string channel, Action<ChannelMessage> handler) =>
        _public.TryGetValue(channel, out var subscribers)
            ? subscribers.Add(handler)
            : throw new ArgumentException($"no channel named {channel} in this venue", nameof(channel));

    public IDisposable SubscribeTradingDayEnd(Action<string> handler) => _dayEnds.Add(handler);

    public DateTime? NextDue => _group.Sequencer.NextDue;

    public Exception? Fault { get; private set; }

    public void Submit(OrderBookAction action) => _driver.Submit(action);

    public PumpResult Pump()
    {
        if (Fault != null)
            throw new InvalidOperationException("this venue has faulted and cannot be pumped", Fault);

        try
        {
            return Dispatch();
        }
        catch (Exception ex)
        {
            Fault = ex;
            throw;
        }
    }

    private PumpResult Dispatch()
    {
        var dispatched = _driver.Tick();
        if (dispatched.Count == 0)
            return PumpResult.Nothing;

        var published = new List<Published>();

        foreach (var item in dispatched)
        {
            foreach (var ev in item.Events)
            {
                if (ev is OrderEvent own && _private.TryGetValue(own.CompanyId, out var owners))
                    owners.Notify(own);
            }

            foreach (var channel in _channels)
            {
                foreach (var message in channel.Publish(item.Events))
                {
                    published.Add(new Published(channel.Name, message));
                    _public[channel.Name].Notify(message);
                }
            }

            if (item.Action is CloseTrading {EndsTradingDay: true} close)
                _dayEnds.Notify(close.Symbol);
        }

        return new PumpResult(dispatched, published);
    }
}
