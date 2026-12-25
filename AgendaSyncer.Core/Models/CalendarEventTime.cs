namespace AgendaSyncer.Core.Models;

public sealed record CalendarEventTime
{
    private CalendarEventTime(DateOnly? date, DateTimeOffset? instant, string? timeZoneId)
    {
        Date = date;
        Instant = instant;
        TimeZoneId = timeZoneId;
    }

    public DateOnly? Date { get; }
    public DateTimeOffset? Instant { get; }
    public string? TimeZoneId { get; }
    public bool IsAllDay => Date.HasValue;

    public static CalendarEventTime AllDay(DateOnly date)
        => new(date, null, null);

    public static CalendarEventTime Timed(DateTimeOffset instant, string? timeZoneId = null)
        => new(null, instant.ToUniversalTime(), timeZoneId);

    public bool EquivalentTo(CalendarEventTime? other)
    {
        if (other is null)
            return false;

        return IsAllDay
            ? Date == other.Date
            : !other.IsAllDay && Instant == other.Instant;
    }
}
