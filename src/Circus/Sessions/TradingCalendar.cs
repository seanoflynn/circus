namespace Circus.Sessions;

public sealed class TradingCalendar
{
    private static readonly DayOfWeek[] EveryDay = Enum.GetValues<DayOfWeek>();

    private static readonly DayOfWeek[] MondayToFriday =
    {
        DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday
    };

    private readonly TimeZoneInfo _zone;
    private readonly HashSet<DayOfWeek> _tradingDays;
    private readonly HashSet<DateOnly> _holidays;

    // Trading days and holidays are trade dates, not the dates sessions open on: a Monday session that
    // pre-opens on Sunday evening runs, and a Saturday one that pre-opens on Friday evening does not.
    public TradingCalendar(TimeZoneInfo? zone = null, IEnumerable<DayOfWeek>? tradingDays = null,
        IEnumerable<DateOnly>? holidays = null)
    {
        _zone = zone ?? TimeZoneInfo.Utc;
        _tradingDays = (tradingDays ?? EveryDay).ToHashSet();
        _holidays = (holidays ?? Array.Empty<DateOnly>()).ToHashSet();

        if (_tradingDays.Count == 0)
            throw new ArgumentException("at least one trading day is required", nameof(tradingDays));
    }

    public static TradingCalendar Always { get; } = new();

    public static TradingCalendar Weekdays(TimeZoneInfo? zone = null, IEnumerable<DateOnly>? holidays = null) =>
        new(zone, MondayToFriday, holidays);

    public bool IsTradingDay(DateOnly tradeDate) =>
        _tradingDays.Contains(tradeDate.DayOfWeek) && !_holidays.Contains(tradeDate);

    internal DateTime ToLocal(DateTime utc) =>
        DateTime.SpecifyKind(utc + _zone.GetUtcOffset(DateTime.SpecifyKind(utc, DateTimeKind.Utc)),
            DateTimeKind.Unspecified);

    // A local time the clocks skip becomes the instant they skip to. One they repeat becomes its
    // second occurrence, which keeps every boundary of a day in order.
    internal DateTime ToUtc(DateTime local)
    {
        local = DateTime.SpecifyKind(local, DateTimeKind.Unspecified);

        while (_zone.IsInvalidTime(local))
            local = new DateTime(local.Ticks - (local.Ticks % TimeSpan.TicksPerMinute)).AddMinutes(1);

        return local - _zone.GetUtcOffset(local);
    }
}
