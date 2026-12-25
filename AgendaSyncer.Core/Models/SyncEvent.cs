using System.Diagnostics.CodeAnalysis;

namespace AgendaSyncer.Core.Models;

public enum CalendarOrigin
{
    Google,
    Apple
}

public sealed record SyncEvent
{
    public required string SyncId { get; init; }
    public string? ProviderId { get; init; }
    public string? ICalUid { get; init; }
    public required CalendarOrigin Origin { get; init; }
    public string? Title { get; init; }
    public string? Description { get; init; }
    public string? Location { get; init; }
    public CalendarEventTime? Start { get; init; }
    public CalendarEventTime? End { get; init; }
    public DateTimeOffset? Created { get; init; }
    public DateTimeOffset? Updated { get; init; }
    public bool IsDeleted { get; init; }
    public string? ResourceUri { get; init; }
    public string? ETag { get; init; }

    [MemberNotNull(nameof(Start), nameof(End))]
    public void ValidateWritable()
    {
        if (IsDeleted)
            throw new InvalidOperationException("A deleted event cannot be written.");

        if (Start is null || End is null)
            throw new InvalidOperationException($"Event '{SyncId}' requires a start and end.");

        if (string.IsNullOrWhiteSpace(ICalUid))
            throw new InvalidOperationException($"Event '{SyncId}' requires an iCalendar UID.");
    }

    public bool EquivalentTo(SyncEvent other)
        => SyncId == other.SyncId
           && string.Equals(Title, other.Title, StringComparison.Ordinal)
           && string.Equals(Description, other.Description, StringComparison.Ordinal)
           && string.Equals(Location, other.Location, StringComparison.Ordinal)
           && Start is not null
           && Start.EquivalentTo(other.Start)
           && End is not null
           && End.EquivalentTo(other.End);
}

public sealed record CalendarSnapshot(
    bool IsFullSnapshot,
    IReadOnlyList<SyncEvent> Events,
    string? SyncToken = null);

public enum SyncDirection
{
    GoogleToApple,
    AppleToGoogle
}

public sealed record SyncResult(int Created, int Updated, int Deleted, int Skipped)
{
    public int Changed => Created + Updated + Deleted;
}
