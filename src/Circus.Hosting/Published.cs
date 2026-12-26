using Circus.MarketData;

namespace Circus.Hosting;

public readonly record struct Published(string Channel, ChannelMessage Message);
