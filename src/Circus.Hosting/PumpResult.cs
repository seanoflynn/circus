using Circus.MarketData;
using Circus.Sequencing;

namespace Circus.Hosting;

public sealed record PumpResult(IReadOnlyList<Dispatched> Dispatched, IReadOnlyList<Published> Published)
{
    public static PumpResult Nothing { get; } = new(Array.Empty<Dispatched>(), Array.Empty<Published>());

    public IReadOnlyList<ChannelMessage> On(string channel) =>
        Published.Where(p => p.Channel == channel).Select(p => p.Message).ToList();
}
