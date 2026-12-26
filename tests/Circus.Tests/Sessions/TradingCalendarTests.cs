using Circus.Sessions;
using NUnit.Framework;

namespace Circus.Tests.Sessions;

// Which days a schedule runs on, and where its local times fall in UTC. The clock-change cases are
// the ones worth reading: a day that is 23 or 25 hours long still has to visit every boundary once.
[TestFixture]
public class TradingCalendarTests
{
    private static readonly TimeZoneInfo Berlin = TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin");
    private static readonly TimeZoneInfo Chicago = TimeZoneInfo.FindSystemTimeZoneById("America/Chicago");

    private static readonly TimeSpan PreOpen = new(8, 0, 0);
    private static readonly TimeSpan Open = new(9, 0, 0);
    private static readonly TimeSpan Close = new(17, 0, 0);

    private static readonly TradingSession Globex =
        new(new TimeSpan(16, 45, 0), new TimeSpan(17, 0, 0), new TimeSpan(40, 0, 0), TradeDateOffset: 1);

    [Test]
    public void Weekdays_AfterFridaysClose_PreOpensOnMonday()
    {
        var schedule = new MarketSchedule(PreOpen, Open, Close, TradingCalendar.Weekdays());

        // 9 January 2026 is a Friday
        var next = schedule.NextAfter(Utc(2026, 1, 9, 17, 0));

        Assert.AreEqual(Utc(2026, 1, 12, 8, 0), next.Value.Time);
        Assert.AreEqual(OrderBookStatus.PreOpen, next.Value.Status);
    }

    [Test]
    public void Holidays_AreSkipped_AlongWithTheWeekendBesideThem()
    {
        var schedule = new MarketSchedule(PreOpen, Open, Close,
            TradingCalendar.Weekdays(holidays: new[] {new DateOnly(2026, 4, 3), new DateOnly(2026, 4, 6)}));

        // Easter 2026: Good Friday to Easter Monday
        Assert.AreEqual(Utc(2026, 4, 7, 8, 0), schedule.NextAfter(Utc(2026, 4, 2, 18, 0)).Value.Time);
    }

    [Test]
    public void OvernightSession_RunsByTradeDate_NotByTheDayItOpensOn()
    {
        var schedule = new MarketSchedule(new[] {Globex}, TradingCalendar.Weekdays(Chicago));

        // Friday 16:00 in Chicago closes the week. Friday evening would trade for Saturday, so the
        // next session is Sunday evening's, which trades for Monday.
        var next = schedule.NextAfter(Utc(2026, 1, 9, 22, 0)).Value;

        Assert.AreEqual(Utc(2026, 1, 11, 22, 45), next.Time);
        Assert.AreEqual(new DateOnly(2026, 1, 12), next.TradeDate);
    }

    [Test]
    public void ADayLosingItsLastSession_EndsTheTradingDayAtTheOneBefore()
    {
        var cash = new TradingSession(PreOpen, Open, Close);
        var evening = new TradingSession(new TimeSpan(18, 0, 0), new TimeSpan(18, 30, 0),
            new TimeSpan(21, 0, 0), TradeDateOffset: 1);
        var schedule = new MarketSchedule(new[] {cash, evening}, TradingCalendar.Weekdays());

        Assert.IsFalse(schedule.NextAfter(Utc(2026, 1, 8, 12, 0)).Value.EndsTradingDay);

        // Friday's evening session would trade for Saturday and does not run
        Assert.IsTrue(schedule.NextAfter(Utc(2026, 1, 9, 12, 0)).Value.EndsTradingDay);
    }

    [Test]
    public void LocalTimes_MoveInUtcWhenTheClocksChange()
    {
        var schedule = new MarketSchedule(PreOpen, Open, Close, TradingCalendar.Weekdays(Berlin));

        // the clocks go forward on Sunday 29 March 2026
        Assert.AreEqual(Utc(2026, 3, 27, 7, 0), schedule.NextAfter(Utc(2026, 3, 27, 0, 0)).Value.Time);
        Assert.AreEqual(Utc(2026, 3, 30, 6, 0), schedule.NextAfter(Utc(2026, 3, 30, 0, 0)).Value.Time);

        // and back on Sunday 25 October
        Assert.AreEqual(Utc(2026, 10, 23, 6, 0), schedule.NextAfter(Utc(2026, 10, 23, 0, 0)).Value.Time);
        Assert.AreEqual(Utc(2026, 10, 26, 7, 0), schedule.NextAfter(Utc(2026, 10, 26, 0, 0)).Value.Time);
    }

    [Test]
    public void BoundariesTheClocksSkip_AreAllVisitedInOrder()
    {
        // pre-open and open both fall between 02:00 and 03:00, which does not exist on 29 March
        var schedule = new MarketSchedule(new TimeSpan(2, 10, 0), new TimeSpan(2, 40, 0),
            new TimeSpan(17, 0, 0), new TradingCalendar(Berlin));

        var walk = Walk(schedule, Utc(2026, 3, 29, 0, 0), 3);

        Assert.AreEqual(new[] {OrderBookStatus.PreOpen, OrderBookStatus.Open, OrderBookStatus.Closed},
            walk.Select(t => t.Status).ToArray());
        Assert.AreEqual(Utc(2026, 3, 29, 1, 0), walk[0].Time);
        Assert.AreEqual(Utc(2026, 3, 29, 1, 0).AddTicks(1), walk[1].Time);
        Assert.AreEqual(Utc(2026, 3, 29, 15, 0), walk[2].Time);
    }

    [Test]
    public void ACloseAndTheNextPreOpenBothSkipped_StillPreOpens()
    {
        // a venue that is shut for ten minutes a day, all of them inside the skipped hour
        var schedule = new MarketSchedule(new TimeSpan(2, 20, 0), new TimeSpan(3, 30, 0),
            new TimeSpan(26, 10, 0), new TradingCalendar(Berlin));

        var walk = Walk(schedule, Utc(2026, 3, 28, 12, 0), 3);

        Assert.AreEqual(new[] {OrderBookStatus.Closed, OrderBookStatus.PreOpen, OrderBookStatus.Open},
            walk.Select(t => t.Status).ToArray());
    }

    [Test]
    public void BoundariesTheClocksRepeat_AreVisitedOnce()
    {
        // 02:00 to 03:00 happens twice on 25 October
        var schedule = new MarketSchedule(new TimeSpan(1, 30, 0), new TimeSpan(2, 30, 0),
            new TimeSpan(17, 0, 0), new TradingCalendar(Berlin));

        var walk = Walk(schedule, Utc(2026, 10, 24, 20, 0), 4);

        Assert.AreEqual(new[]
        {
            Utc(2026, 10, 24, 23, 30), Utc(2026, 10, 25, 1, 30), Utc(2026, 10, 25, 16, 0),
            Utc(2026, 10, 26, 0, 30)
        }, walk.Select(t => t.Time).ToArray());
    }

    [Test]
    public void AYearOfWeekdays_IsStrictlyOrderedAndNeverMissesABoundary()
    {
        var schedule = new MarketSchedule(new[] {Globex}, TradingCalendar.Weekdays(Chicago));
        var walk = Walk(schedule, Utc(2026, 1, 3, 0, 0), 3 * 5 * 52);

        for (var i = 1; i < walk.Count; i++)
            Assert.Greater(walk[i].Time, walk[i - 1].Time);

        Assert.AreEqual(walk.Count / 3, walk.Count(t => t.Status == OrderBookStatus.PreOpen));
        Assert.AreEqual(walk.Count / 3, walk.Select(t => t.TradeDate).Distinct().Count());
        Assert.IsFalse(walk.Any(t => t.TradeDate.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday));
    }

    [Test]
    public void ACalendarWithNoTradingDays_Refused()
    {
        Assert.Throws<ArgumentException>(() => new TradingCalendar(tradingDays: Array.Empty<DayOfWeek>()));
    }

    [Test]
    public void AYearWithNothingButHolidays_HasNothingNext()
    {
        var closed = Enumerable.Range(0, 800).Select(i => new DateOnly(2026, 1, 1).AddDays(i));
        var schedule = new MarketSchedule(PreOpen, Open, Close, new TradingCalendar(holidays: closed));

        Assert.IsNull(schedule.NextAfter(Utc(2026, 1, 2, 0, 0)));
    }

    private static List<ScheduledTransition> Walk(MarketSchedule schedule, DateTime from, int count)
    {
        var walk = new List<ScheduledTransition>();
        for (var i = 0; i < count; i++)
        {
            var next = schedule.NextAfter(from).Value;
            walk.Add(next);
            from = next.Time;
        }

        return walk;
    }

    private static DateTime Utc(int year, int month, int day, int hour, int minute) =>
        new(year, month, day, hour, minute, 0, DateTimeKind.Utc);
}
