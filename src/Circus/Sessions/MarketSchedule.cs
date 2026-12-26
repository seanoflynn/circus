namespace Circus.Sessions;

public sealed class MarketSchedule
{
    private static readonly TimeSpan Day = TimeSpan.FromDays(1);

    // Long enough to look past any run of holidays a real calendar holds.
    private const int MaxDaysAhead = 366;

    private readonly IReadOnlyList<TradingSession> _sessions;
    private readonly TradingCalendar _calendar;

    public MarketSchedule(TimeSpan preOpen, TimeSpan open, TimeSpan close, TradingCalendar? calendar = null)
        : this(new[] {new TradingSession(preOpen, open, close)}, calendar)
    {
    }

    // Session times are local to the calendar's zone. With no calendar they are UTC, every day.
    public MarketSchedule(IReadOnlyList<TradingSession> sessions, TradingCalendar? calendar = null)
    {
        if (sessions.Count == 0) throw new ArgumentException("at least one session is required");

        for (var i = 0; i < sessions.Count; i++)
        {
            var session = sessions[i];

            // Strictly ordered, between neighbouring sessions as well as within one. Two boundaries on a
            // single instant cannot both be reached by a query keyed on time - the first is returned, and
            // asking on from it steps over the second.
            if (session.PreOpen >= session.Open) throw new ArgumentException("pre-open must be before open");
            if (session.Open >= session.Close) throw new ArgumentException("open must be before close");

            if (i > 0 && session.PreOpen <= sessions[i - 1].Close)
                throw new ArgumentException("sessions must be ordered and must not overlap or touch");
        }

        if (sessions[0].PreOpen < TimeSpan.Zero || sessions[0].PreOpen >= Day)
            throw new ArgumentException("the first session must pre-open within its own day");

        if (sessions[sessions.Count - 1].Close - sessions[0].PreOpen >= Day)
            throw new ArgumentException("a day's sessions must span less than 24 hours");

        _sessions = sessions;
        _calendar = calendar ?? TradingCalendar.Always;
    }

    public ScheduledTransition? NextAfter(DateTime time)
    {
        var today = DateOnly.FromDateTime(_calendar.ToLocal(time));
        var previous = DateTime.MinValue;

        // From two days back: one for a session still running since yesterday, and one more for the
        // boundary before it, which is what keeps the order right across a clock change.
        for (var dayOffset = -2; dayOffset <= MaxDaysAhead; dayOffset++)
        {
            foreach (var transition in TransitionsOn(today.AddDays(dayOffset)))
            {
                // Two boundaries inside the hour the clocks skip land on one instant. They are kept
                // apart, because a query keyed on time can only step from one to the next.
                var at = transition.Time > previous ? transition.Time : previous.AddTicks(1);
                previous = at;

                if (at > time)
                    return transition with {Time = DateTime.SpecifyKind(at, time.Kind)};
            }
        }

        return null;
    }

    private IEnumerable<ScheduledTransition> TransitionsOn(DateOnly anchor)
    {
        var last = -1;
        for (var i = 0; i < _sessions.Count; i++)
        {
            if (Runs(anchor, i)) last = i;
        }

        var midnight = anchor.ToDateTime(TimeOnly.MinValue);

        for (var i = 0; i <= last; i++)
        {
            if (!Runs(anchor, i)) continue;

            var session = _sessions[i];
            var tradeDate = TradeDateOn(anchor, i);

            yield return new ScheduledTransition(_calendar.ToUtc(midnight + session.PreOpen),
                OrderBookStatus.PreOpen, tradeDate);
            yield return new ScheduledTransition(_calendar.ToUtc(midnight + session.Open),
                OrderBookStatus.Open, tradeDate);
            yield return new ScheduledTransition(_calendar.ToUtc(midnight + session.Close),
                OrderBookStatus.Closed, tradeDate, EndsTradingDay: i == last);
        }
    }

    private bool Runs(DateOnly anchor, int sessionIndex) =>
        _calendar.IsTradingDay(TradeDateOn(anchor, sessionIndex));

    private DateOnly TradeDateOn(DateOnly anchor, int sessionIndex) =>
        anchor.AddDays(_sessions[sessionIndex].TradeDateOffset);
}
