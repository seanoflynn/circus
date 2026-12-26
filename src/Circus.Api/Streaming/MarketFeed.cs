using Circus.Api.Contracts;
using Circus.Hosting;
using Circus.MarketData;

namespace Circus.Api.Streaming;

// One instrument as a subscriber sees it: a picture kept up to date, and a number for every change.
// Touched only on the venue's turn, which is what makes a snapshot and the updates after it meet.
public sealed class MarketFeed(string symbol)
{
    private readonly LevelBook _levels = new();
    private readonly Subscribers<MarketMessage> _subscribers = new();

    private long _sequence;
    private MarketStatusChanged? _status;
    private IndicativePrice? _indicative;
    private Traded? _lastTrade;

    public int Subscribers => _subscribers.Count;

    public IDisposable Subscribe(Action<ServerMessage> send)
    {
        send(new MarketSnapshot(symbol, _sequence, _levels.Bids.Select(l => l.ToView()).ToList(),
            _levels.Offers.Select(l => l.ToView()).ToList(), _status, _indicative, _lastTrade));

        return _subscribers.Add(send);
    }

    public void Apply(ChannelMessage message)
    {
        if (message.Stream != ChannelStream.Incremental || message.Data.ToUpdate() is not { } update) return;

        switch (update)
        {
            case DepthChanged:
                _levels.Apply((MarketByPriceDeltaEvent) message.Data);
                break;
            case MarketStatusChanged status:
                _status = status;
                break;
            case IndicativePrice indicative:
                _indicative = indicative;
                break;
            case Traded trade:
                _lastTrade = trade;
                break;
        }

        _subscribers.Notify(new MarketMessage(symbol, ++_sequence, update));
    }
}
