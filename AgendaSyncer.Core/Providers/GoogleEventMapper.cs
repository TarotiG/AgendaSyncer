using System.Globalization;
using AgendaSyncer.Core.Models;
using AgendaSyncer.Core.Synchronization;
using Google.Apis.Calendar.v3.Data;

namespace AgendaSyncer.Core.Providers;

public static class GoogleEventMapper
{
    public static SyncEvent ToSyncEvent(Event googleEvent)
    {
        string? storedSyncId = googleEvent.ExtendedProperties?.Private__
            ?.GetValueOrDefault("syncId");
        string syncId = SyncId.Normalize(storedSyncId, CalendarOrigin.Google, googleEvent.Id, googleEvent.ICalUID);

        return new SyncEvent
        {
            SyncId = syncId,
            ProviderId = googleEvent.Id,
            ICalUid = string.IsNullOrWhiteSpace(googleEvent.ICalUID)
                ? googleEvent.Id
                : googleEvent.ICalUID,
            Origin = CalendarOrigin.Google,
            Title = googleEvent.Summary,
            Description = googleEvent.Description,
            Location = googleEvent.Location,
            Start = MapTime(googleEvent.Start),
            End = MapTime(googleEvent.End),
            Created = googleEvent.CreatedDateTimeOffset,
            Updated = googleEvent.UpdatedDateTimeOffset,
            IsDeleted = string.Equals(googleEvent.Status, "cancelled", StringComparison.OrdinalIgnoreCase)
        };
    }

    public static Event ToGoogleEvent(SyncEvent source)
    {
        source.ValidateWritable();

        return new Event
        {
            Summary = source.Title,
            Description = source.Description,
            Location = source.Location,
            ICalUID = source.ICalUid,
            Start = MapTime(source.Start),
            End = MapTime(source.End),
            ExtendedProperties = new Event.ExtendedPropertiesData
            {
                Private__ = new Dictionary<string, string>
                {
                    ["syncId"] = source.SyncId
                }
            }
        };
    }

    private static CalendarEventTime? MapTime(EventDateTime? eventTime)
    {
        if (eventTime is null)
            return null;

        if (DateOnly.TryParseExact(eventTime.Date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
            return CalendarEventTime.AllDay(date);

        DateTimeOffset? instant = eventTime.DateTimeDateTimeOffset;
        if (!instant.HasValue && DateTimeOffset.TryParse(
                eventTime.DateTimeRaw,
                CultureInfo.InvariantCulture,
                DateTimeStyles.RoundtripKind,
                out var parsed))
        {
            instant = parsed;
        }

        return instant.HasValue
            ? CalendarEventTime.Timed(instant.Value, eventTime.TimeZone)
            : null;
    }

    private static EventDateTime MapTime(CalendarEventTime? eventTime)
    {
        if (eventTime is null)
            throw new ArgumentNullException(nameof(eventTime));

        return eventTime.IsAllDay
            ? new EventDateTime { Date = eventTime.Date!.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) }
            : new EventDateTime
            {
                DateTimeDateTimeOffset = eventTime.Instant,
                TimeZone = eventTime.TimeZoneId
            };
    }
}
