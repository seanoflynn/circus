using Circus.Actions;
using Circus.Hosting;
using Circus.MarketData;
using Circus.Sequencing;
using Circus.Sessions;
using Circus.Time;

namespace Circus.Tests.Hosting;

// One instrument, open from 08:30, on a clock the test holds.
internal sealed class HostedVenue
{
    public static readonly Instrument Gold = new("GCZ6", 10);

    public static readonly DateTime Trading = new(2026, 1, 5, 9, 0, 0, DateTimeKind.Utc);

    public HostedVenue(params (string Name, FeedProducts Products)[] channels)
    {
        Clock = new ManualClock(Trading.AddHours(-2));
        Group = new InstrumentGroup(Clock.GetCurrentTime());

        foreach (var (name, products) in channels)
            Group.AddChannel(name, products);

        Group.Add(Gold, Schedule());
        Loop = new VenueLoop(Group, Clock);
    }

    public ManualClock Clock { get; }

    public InstrumentGroup Group { get; }

    public VenueLoop Loop { get; }

    public static MarketSchedule Schedule() => new(new(8, 0, 0), new(8, 30, 0), new(17, 0, 0));

    public PumpResult PumpAt(DateTime time)
    {
        Clock.SetCurrentTime(time);
        return Loop.Pump();
    }

    public static CreateLimitOrder Limit(string company, string id, Side side, int quantity, decimal price) =>
        new()
        {
            Symbol = Gold.Symbol, CompanyId = company, ClientOrderId = id, Side = side,
            Quantity = quantity, Price = price, OrderValidity = new OrderValidity.Day()
        };
}
