using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using AgendaSyncer.Core.Configuration;
using AgendaSyncer.Core.Models;
using AgendaSyncer.Core.Synchronization;
using Ical.Net;

namespace AgendaSyncer.Core.Providers;

public static class AppleEventMapper
{
    private static readonly XNamespace Dav = "DAV:";
    private static readonly XNamespace CalDav = "urn:ietf:params:xml:ns:caldav";
    private static readonly Regex EventBlockRegex = new(
        @"BEGIN:VEVENT(?<block>.*?)END:VEVENT",
        RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.Singleline);

    public static IReadOnlyList<SyncEvent> ParseReport(
        string responseXml,
        AppleCalendarOptions options)
    {
        XDocument document = XDocument.Parse(responseXml);
        var events = new List<SyncEvent>();

        foreach (XElement response in document.Descendants(Dav + "response"))
        {
            string? href = response.Element(Dav + "href")?.Value;
            string? etag = response.Descendants(Dav + "getetag").FirstOrDefault()?.Value;
            string? calendarData = response.Descendants(CalDav + "calendar-data").FirstOrDefault()?.Value;
            if (string.IsNullOrWhiteSpace(calendarData))
                continue;

            events.AddRange(ParseCalendarData(calendarData, href, etag, options.DefaultTimeZone));
        }

        return events;
    }

    public static IReadOnlyList<SyncEvent> ParseCalendarData(
        string calendarData,
        string? resourceUri,
        string? etag,
        string defaultTimeZone)
    {
        string unfolded = Unfold(calendarData);
        var metadata = ParseEventBlocks(unfolded);
        CalendarCollection calendars = CalendarCollection.Load(unfolded);
        var events = new List<SyncEvent>();

        foreach (Calendar calendar in calendars)
        {
            foreach (var calendarEvent in calendar.Events)
            {
                EventMetadata eventMetadata = metadata.GetValueOrDefault(calendarEvent.Uid) ?? new EventMetadata();
                string syncId = SyncId.Normalize(
                    eventMetadata.SyncId,
                    CalendarOrigin.Apple,
                    null,
                    calendarEvent.Uid);

                events.Add(new SyncEvent
                {
                    SyncId = syncId,
                    ICalUid = calendarEvent.Uid,
                    Origin = CalendarOrigin.Apple,
                    Title = calendarEvent.Summary,
                    Description = calendarEvent.Description,
                    Location = calendarEvent.Location,
                    Start = ParseEventTime(eventMetadata.StartLine, defaultTimeZone)
                        ?? ToEventTime(calendarEvent.DtStart, defaultTimeZone),
                    End = ParseEventTime(eventMetadata.EndLine, defaultTimeZone)
                        ?? ToEventTime(calendarEvent.DtEnd, defaultTimeZone),
                    Created = ToDateTimeOffset(calendarEvent.Created),
                    Updated = ToDateTimeOffset(calendarEvent.LastModified),
                    ResourceUri = resourceUri,
                    ETag = etag
                });
            }
        }

        return events;
    }

    public static string Serialize(SyncEvent source)
    {
        source.ValidateWritable();
        string syncIdProperty = Escape(source.SyncId);

        return string.Join(
            "\r\n",
            "BEGIN:VCALENDAR",
            "VERSION:2.0",
            "PRODID:-//AgendaSyncer//Calendar Sync//EN",
            "CALSCALE:GREGORIAN",
            "BEGIN:VEVENT",
            $"UID:{Escape(source.ICalUid!)}",
            $"DTSTAMP:{DateTimeOffset.UtcNow:yyyyMMdd'T'HHmmss'Z'}",
            $"DTSTART{FormatTime(source.Start!)}",
            $"DTEND{FormatTime(source.End!)}",
            $"SUMMARY:{Escape(source.Title)}",
            $"DESCRIPTION:{Escape(source.Description)}",
            $"LOCATION:{Escape(source.Location)}",
            $"X-AGENDASYNC-SYNCID:{syncIdProperty}",
            "END:VEVENT",
            "END:VCALENDAR",
            string.Empty);
    }

    private static Dictionary<string, EventMetadata> ParseEventBlocks(string calendarData)
    {
        var result = new Dictionary<string, EventMetadata>(StringComparer.Ordinal);

        foreach (Match match in EventBlockRegex.Matches(calendarData))
        {
            string block = match.Value;
            string? uid = GetPropertyValue(block, "UID");
            if (string.IsNullOrWhiteSpace(uid))
                continue;

            result[uid] = new EventMetadata(
                GetPropertyLine(block, "DTSTART"),
                GetPropertyLine(block, "DTEND"),
                GetPropertyValue(block, "X-AGENDASYNC-SYNCID")
                    ?? GetPropertyValue(block, "X-AGENDASYC-SYNCID"));
        }

        return result;
    }

    private static string? GetPropertyLine(string block, string property)
        => block.Split(["\r\n", "\n"], StringSplitOptions.RemoveEmptyEntries)
            .FirstOrDefault(line => line.StartsWith(property + ":", StringComparison.OrdinalIgnoreCase)
                                    || line.StartsWith(property + ";", StringComparison.OrdinalIgnoreCase));

    private static string? GetPropertyValue(string block, string property)
    {
        string? line = GetPropertyLine(block, property);
        if (line is null)
            return null;

        int separator = line.IndexOf(':');
        return separator >= 0 ? Unescape(line[(separator + 1)..]) : null;
    }

    private static CalendarEventTime? ParseEventTime(string? line, string defaultTimeZone)
    {
        if (string.IsNullOrWhiteSpace(line))
            return null;

        int separator = line.IndexOf(':');
        if (separator < 0)
            return null;

        string parameters = line[..separator].ToUpperInvariant();
        string value = line[(separator + 1)..].Trim();
        if (parameters.Contains("VALUE=DATE", StringComparison.Ordinal))
        {
            return DateOnly.TryParseExact(
                value,
                "yyyyMMdd",
                CultureInfo.InvariantCulture,
                DateTimeStyles.None,
                out var date)
                ? CalendarEventTime.AllDay(date)
                : null;
        }

        string? timeZoneId = GetParameter(line[..separator], "TZID") ?? defaultTimeZone;
        DateTimeStyles kind = value.EndsWith('Z') ? DateTimeStyles.AssumeUniversal : DateTimeStyles.None;
        if (!DateTime.TryParseExact(
                value.TrimEnd('Z'),
                "yyyyMMdd'T'HHmmss",
                CultureInfo.InvariantCulture,
                kind,
                out DateTime parsed))
        {
            return null;
        }

        if (value.EndsWith('Z'))
            return CalendarEventTime.Timed(new DateTimeOffset(DateTime.SpecifyKind(parsed, DateTimeKind.Utc)), "UTC");

        TimeZoneInfo zone = FindTimeZone(timeZoneId);
        DateTimeOffset local = new(
            DateTime.SpecifyKind(parsed, DateTimeKind.Unspecified),
            zone.GetUtcOffset(parsed));
        return CalendarEventTime.Timed(local, zone.Id);
    }

    private static CalendarEventTime? ToEventTime(
        Ical.Net.DataTypes.CalDateTime? value,
        string defaultTimeZone)
    {
        if (value is null)
            return null;

        DateTimeOffset? instant = ToDateTimeOffset(value);
        return instant.HasValue
            ? CalendarEventTime.Timed(instant.Value, value.TzId ?? defaultTimeZone)
            : null;
    }

    private static DateTimeOffset? ToDateTimeOffset(Ical.Net.DataTypes.CalDateTime? value)
    {
        if (value is null)
            return null;

        DateTime dateTime = value.Value;
        if (dateTime.Kind == DateTimeKind.Utc)
            return new DateTimeOffset(dateTime);

        TimeZoneInfo zone = FindTimeZone(value.TzId ?? "UTC");
        return new DateTimeOffset(
            DateTime.SpecifyKind(dateTime, DateTimeKind.Unspecified),
            zone.GetUtcOffset(dateTime));
    }

    private static string FormatTime(CalendarEventTime value)
        => value.IsAllDay
            ? $";VALUE=DATE:{value.Date:yyyyMMdd}"
            : $":{value.Instant:yyyyMMdd'T'HHmmss'Z'}";

    private static TimeZoneInfo FindTimeZone(string timeZoneId)
    {
        try
        {
            return TimeZoneInfo.FindSystemTimeZoneById(timeZoneId);
        }
        catch (TimeZoneNotFoundException)
        {
            return TimeZoneInfo.Utc;
        }
    }

    private static string? GetParameter(string property, string parameter)
    {
        string prefix = parameter + "=";
        return property.Split(';', StringSplitOptions.RemoveEmptyEntries)
            .FirstOrDefault(part => part.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))?
            .Split('=', 2)[1]
            .Trim('"');
    }

    private static string Unfold(string value)
        => value.Replace("\r\n ", string.Empty, StringComparison.Ordinal)
            .Replace("\r\n\t", string.Empty, StringComparison.Ordinal)
            .Replace("\n ", string.Empty, StringComparison.Ordinal);

    private static string Escape(string? value)
        => (value ?? string.Empty)
            .Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("\r\n", "\\n", StringComparison.Ordinal)
            .Replace("\n", "\\n", StringComparison.Ordinal)
            .Replace(",", "\\,", StringComparison.Ordinal)
            .Replace(";", "\\;", StringComparison.Ordinal);

    private static string Unescape(string value)
        => Regex.Replace(
            value,
            @"\\([nN,;\\])",
            match => match.Groups[1].Value is "n" or "N"
                ? "\n"
                : match.Groups[1].Value);

    private sealed record EventMetadata(
        string? StartLine = null,
        string? EndLine = null,
        string? SyncId = null);
}
