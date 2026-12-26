using Circus.Api.Contracts;

namespace Circus.Api.Venues;

public sealed class VenueOptions
{
    public List<InstrumentOptions> Instruments { get; set; } = new();

    public ScheduleOptions Schedule { get; set; } = new();

    public List<ParticipantOptions> Participants { get; set; } = new();

    public BotOptions? Bots { get; set; }

    // Commands waiting for the venue before it refuses more.
    public int QueueCapacity { get; set; } = 1024;
}

public sealed class InstrumentOptions
{
    public string Symbol { get; set; } = "";

    public decimal TickSize { get; set; } = 1;

    public ApiMatchingAlgorithm MatchingAlgorithm { get; set; } = ApiMatchingAlgorithm.PriceTime;

    // Where the bots start quoting until something trades.
    public decimal ReferencePrice { get; set; } = 1000;
}

// Times are local to TimeZone.
public sealed class ScheduleOptions
{
    public TimeSpan PreOpen { get; set; } = new(0, 1, 0);

    public TimeSpan Open { get; set; } = new(0, 2, 0);

    public TimeSpan Close { get; set; } = new(23, 59, 0);

    public string TimeZone { get; set; } = "UTC";

    public bool WeekdaysOnly { get; set; }

    public List<DateOnly> Holidays { get; set; } = new();
}

public sealed class ParticipantOptions
{
    public string CompanyId { get; set; } = "";

    // SHA-256 of the key in hex, so that configuration never holds a key that works.
    public string ApiKeyHash { get; set; } = "";
}

public sealed class BotOptions
{
    public int Count { get; set; } = 2;

    public TimeSpan Interval { get; set; } = TimeSpan.FromMilliseconds(250);

    public double Aggression { get; set; } = 0.05;
}
