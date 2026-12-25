using AgendaSyncer.Core.Models;

namespace AgendaSyncer.Core.Synchronization;

public static class SyncId
{
    public const string GooglePrefix = "google:";
    public const string ApplePrefix = "apple:";

    public static string Create(CalendarOrigin origin, string? providerId, string? iCalUid)
    {
        string prefix = origin == CalendarOrigin.Google ? GooglePrefix : ApplePrefix;
        string identity = providerId ?? iCalUid
            ?? throw new InvalidOperationException($"{origin} event requires a provider ID or iCalendar UID.");

        return prefix + identity;
    }

    public static bool OriginatesFrom(string syncId, CalendarOrigin origin)
        => origin == CalendarOrigin.Google
            ? syncId.StartsWith(GooglePrefix, StringComparison.Ordinal)
            : syncId.StartsWith(ApplePrefix, StringComparison.Ordinal);

    public static string Normalize(string? storedSyncId, CalendarOrigin origin, string? providerId, string? iCalUid)
        => string.IsNullOrWhiteSpace(storedSyncId)
            ? Create(origin, providerId, iCalUid)
            : storedSyncId;
}
