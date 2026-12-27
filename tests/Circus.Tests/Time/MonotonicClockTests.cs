using Circus.Actions;
using Circus.Sequencing;
using Circus.Sessions;
using Circus.Time;
using NUnit.Framework;

namespace Circus.Tests.Time;

[TestFixture]
public class MonotonicClockTests
{
    private static readonly DateTime Noon = new(2026, 1, 5, 12, 0, 0, DateTimeKind.Utc);

    [Test]
    public void FollowsTheInnerClockForwards()
    {
        var wall = new ManualClock(Noon);
        var clock = new MonotonicClock(wall);

        wall.SetCurrentTime(Noon.AddSeconds(5));

        Assert.AreEqual(Noon.AddSeconds(5), clock.GetCurrentTime());
        Assert.AreEqual(DateTimeKind.Utc, clock.GetCurrentTime().Kind);
    }

    [Test]
    public void HoldsStillUntilTheInnerClockCatchesUp()
    {
        var wall = new ManualClock(Noon);
        var clock = new MonotonicClock(wall);

        wall.SetCurrentTime(Noon.AddSeconds(-5));
        Assert.AreEqual(Noon, clock.GetCurrentTime());

        wall.SetCurrentTime(Noon.AddSeconds(1));
        Assert.AreEqual(Noon.AddSeconds(1), clock.GetCurrentTime());
    }

    [Test]
    public void ADriverOverIt_SurvivesTheWallClockGoingBackwards()
    {
        var gold = new Instrument("GCZ6", 10);
        var wall = new ManualClock(Noon);
        var group = new InstrumentGroup(Noon);
        group.Add(gold, new MarketSchedule(new(23, 0, 0), new(23, 15, 0), new(23, 45, 0)));
        var driver = new LiveDriver(group.Sequencer, new MonotonicClock(wall));

        driver.Submit(new OpenTrading {Symbol = gold.Symbol});
        driver.Tick();
        wall.SetCurrentTime(Noon.AddMilliseconds(-5));

        Assert.DoesNotThrow(() => driver.Submit(new HaltTrading {Symbol = gold.Symbol}));
        Assert.AreEqual(Noon, driver.Tick().Single().Action.Time);
    }

    [Test]
    public void ReadFromManyThreads_NoThreadSeesTimeGoBackwards()
    {
        var clock = new MonotonicClock(new JumpyClock(Noon));

        Parallel.For(0, 8, _ =>
        {
            var last = DateTime.MinValue;
            for (var i = 0; i < 20_000; i++)
            {
                var now = clock.GetCurrentTime();
                if (now < last) throw new InvalidOperationException("time went backwards");
                last = now;
            }
        });
    }

    private sealed class JumpyClock : IClock
    {
        private readonly DateTime _start;
        private int _reads;

        public JumpyClock(DateTime start) => _start = start;

        public DateTime GetCurrentTime()
        {
            var read = Interlocked.Increment(ref _reads);
            return _start.AddTicks(read - (read % 7 * 50));
        }
    }
}
