using Circus.Hosting;
using Circus.MarketData;
using Circus.Time;

namespace Circus.Agents;

// Agents at a venue, each subscribed as any other participant would be. The venue is not theirs:
// clients submit to the same loop and see their own events from it.
public sealed class AgentSwarm
{
    private readonly VenueLoop _venue;
    private readonly string _channel;

    private readonly List<IAgent> _agents = new();

    // The channel may be left out only when the venue has just one.
    public AgentSwarm(VenueLoop venue, string? channel = null)
    {
        _venue = venue ?? throw new ArgumentNullException(nameof(venue));

        if (channel == null && venue.Channels.Count != 1)
            throw new ArgumentException(
                $"this venue has {venue.Channels.Count} channels ({string.Join(", ", venue.Channels)}), " +
                "so name the one the agents should follow", nameof(channel));

        _channel = channel ?? venue.Channels[0];
    }

    public IReadOnlyList<IAgent> Agents => _agents;

    public void Add(IAgent agent)
    {
        ArgumentNullException.ThrowIfNull(agent);

        var symbols = agent.Symbols.ToHashSet();

        _venue.SubscribePrivate(agent.CompanyId, agent.OnOwnEvent);
        _venue.SubscribePublic(_channel, message =>
        {
            if (symbols.Contains(message.Data.Symbol))
                agent.OnMarketData(message.Data);
        });

        _agents.Add(agent);
    }

    public void Act(DateTime now)
    {
        foreach (var agent in _agents)
        {
            foreach (var action in agent.Act(now))
                _venue.Submit(action);
        }
    }

    // For a venue nothing else is pumping. A hosted one is pumped by its host, which calls Act alone.
    public IReadOnlyList<ChannelMessage> Tick(DateTime now)
    {
        var published = _venue.Pump().On(_channel);
        Act(now);
        return published;
    }

    // The clock must be the one the swarm's venue holds: this steps it and the venue reads it.
    public static void Run(AgentSwarm swarm, ManualClock clock, TimeSpan step, int ticks,
        Action<ChannelMessage>? onPublished = null)
    {
        ArgumentNullException.ThrowIfNull(swarm);
        ArgumentNullException.ThrowIfNull(clock);

        if (step <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(step), step,
                "a step moves the clock forward; time runs one way");

        ArgumentOutOfRangeException.ThrowIfNegative(ticks);

        for (var i = 0; i < ticks; i++)
        {
            var now = clock.GetCurrentTime() + step;
            clock.SetCurrentTime(now);

            foreach (var message in swarm.Tick(now))
                onPublished?.Invoke(message);
        }
    }
}
