using AgendaSyncer.Core.Models;

namespace AgendaSyncer.Core.Providers;

public sealed record CalendarQuery(
    DateTimeOffset From,
    DateTimeOffset To,
    string? SyncToken = null);

public interface ICalendarProvider
{
    CalendarOrigin Origin { get; }

    Task ValidateConnectionAsync(CancellationToken cancellationToken);
    Task<CalendarSnapshot> ListAsync(CalendarQuery query, CancellationToken cancellationToken);
    Task UpsertAsync(SyncEvent source, SyncEvent? existing, CancellationToken cancellationToken);
    Task DeleteAsync(SyncEvent target, CancellationToken cancellationToken);
}
