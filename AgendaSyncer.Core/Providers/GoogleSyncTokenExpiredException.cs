namespace AgendaSyncer.Core.Providers;

public sealed class GoogleSyncTokenExpiredException : Exception
{
    public GoogleSyncTokenExpiredException(Exception innerException)
        : base("The stored Google Calendar sync token has expired; a full sync is required.", innerException)
    {
    }
}
