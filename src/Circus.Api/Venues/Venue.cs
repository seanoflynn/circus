using Circus.Agents;
using Circus.Api.Contracts;
using Circus.Hosting;
using Circus.MarketData;
using Circus.Sequencing;
using Circus.Sessions;
using Circus.Time;

namespace Circus.Api.Venues;

public sealed class Venue
{
    public const string BotPrefix = "BOT";

    private Venue(VenueHost host, IReadOnlyList<Instrument> instruments)
    {
        Host = host;
        Instruments = instruments.ToDictionary(i => i.Symbol);
    }

    public string Id => Host.Id;

    public VenueHost Host { get; }

    public IReadOnlyDictionary<string, Instrument> Instruments { get; }

    public static Venue Create(string id, VenueOptions options, IClock clock)
    {
        if (options.Instruments.Count == 0)
            throw new ArgumentException($"venue {id} has no instruments");

        var instruments = options.Instruments.Select(i => ToInstrument(id, i)).ToList();
        var schedule = ToSchedule(options.Schedule);

        // Started a day back, so that a session already under way is entered by its own boundaries.
        var group = new InstrumentGroup(clock.GetCurrentTime().AddDays(-1));
        group.AddChannel(MarketDataChannel.DefaultName, FeedProducts.All & ~FeedProducts.ByOrder);

        foreach (var instrument in instruments)
            group.Add(instrument, schedule);

        var loop = new VenueLoop(group, clock);
        var host = new VenueHost(id, loop, clock, options.QueueCapacity);
        var venue = new Venue(host, instruments);

        if (options.Bots is { Count: > 0 } bots)
            venue.AddBots(loop, options, bots);

        return venue;
    }

    private void AddBots(VenueLoop loop, VenueOptions options, BotOptions bots)
    {
        var swarm = new AgentSwarm(loop);
        var number = 0;

        // An agent has one reference price for all it quotes, so each instrument gets its own. Each is
        // also its own company, or agents would mistake one another's order ids for theirs.
        foreach (var instrument in options.Instruments)
        {
            for (var i = 0; i < bots.Count; i++)
            {
                swarm.Add(new LiquidityAgent($"{BotPrefix}{++number}", new[] {Instruments[instrument.Symbol]},
                    new LiquidityAgentOptions(ReferencePrice: instrument.ReferencePrice,
                        Aggression: bots.Aggression, Validity: new OrderValidity.Day())));
            }
        }

        Host.AddTicker(bots.Interval, swarm.Act);
    }

    private static Instrument ToInstrument(string venueId, InstrumentOptions options)
    {
        if (string.IsNullOrWhiteSpace(options.Symbol))
            throw new ArgumentException($"venue {venueId} has an instrument with no symbol");
        if (options.TickSize <= 0)
            throw new ArgumentException($"{options.Symbol} in venue {venueId} needs a tick size above zero");

        return new Instrument(options.Symbol, options.TickSize,
            MatchingAlgorithm: options.MatchingAlgorithm == ApiMatchingAlgorithm.ProRata
                ? MatchingAlgorithm.ProRata
                : MatchingAlgorithm.PriceTime);
    }

    private static MarketSchedule ToSchedule(ScheduleOptions options)
    {
        var zone = TimeZoneInfo.FindSystemTimeZoneById(options.TimeZone);

        return new MarketSchedule(options.PreOpen, options.Open, options.Close,
            options.WeekdaysOnly
                ? TradingCalendar.Weekdays(zone, options.Holidays)
                : new TradingCalendar(zone, holidays: options.Holidays));
    }
}
