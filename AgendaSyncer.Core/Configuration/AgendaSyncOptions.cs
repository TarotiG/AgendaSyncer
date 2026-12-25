namespace AgendaSyncer.Core.Configuration;

public sealed class AgendaSyncOptions
{
    public const string SectionName = "AgendaSync";

    public GoogleCalendarOptions Google { get; set; } = new();
    public AppleCalendarOptions Apple { get; set; } = new();
    public SyncOptions Sync { get; set; } = new();
    public WebhookOptions Webhook { get; set; } = new();

    public void ApplyEnvironmentFallbacks()
    {
        Google.ServiceAccountFile = FirstNonEmpty(
            Google.ServiceAccountFile,
            Environment.GetEnvironmentVariable("GOOGLE_SERVICE_ACCOUNT"),
            Environment.GetEnvironmentVariable("AGENDA_SYNC_GOOGLE_SERVICE_ACCOUNT"));

        Apple.CalDavUrl = FirstNonEmpty(
            Apple.CalDavUrl,
            Environment.GetEnvironmentVariable("APPLE_CALDAV_URL"));
        Apple.Username = FirstNonEmpty(
            Apple.Username,
            Environment.GetEnvironmentVariable("APPLE_USER"),
            Environment.GetEnvironmentVariable("APPLE_USR"));
        Apple.AppSpecificPassword = FirstNonEmpty(
            Apple.AppSpecificPassword,
            Environment.GetEnvironmentVariable("APPLE_SPEC_PW"),
            Environment.GetEnvironmentVariable("APPLE_APP_SPECIFIC_PASSWORD"));

        Webhook.ChannelId = FirstNonEmpty(
            Webhook.ChannelId,
            Environment.GetEnvironmentVariable("WEBHOOK_GOOGLE_CHANNEL_ID"));
        Webhook.ChannelToken = FirstNonEmpty(
            Webhook.ChannelToken,
            Environment.GetEnvironmentVariable("WEBHOOK_GOOGLE_CHANNEL_TOKEN"));
    }

    public void Validate()
    {
        if (string.IsNullOrWhiteSpace(Google.ServiceAccountFile))
            throw new InvalidOperationException("AgendaSync:Google:ServiceAccountFile or GOOGLE_SERVICE_ACCOUNT is required.");

        if (!File.Exists(Google.ServiceAccountFile))
            throw new InvalidOperationException($"Google service-account file was not found: '{Google.ServiceAccountFile}'.");

        if (string.IsNullOrWhiteSpace(Apple.CalDavUrl) ||
            !Uri.TryCreate(Apple.CalDavUrl, UriKind.Absolute, out _))
            throw new InvalidOperationException("AgendaSync:Apple:CalDavUrl or APPLE_CALDAV_URL must be an absolute URL.");

        if (string.IsNullOrWhiteSpace(Apple.Username))
            throw new InvalidOperationException("AgendaSync:Apple:Username, APPLE_USER, or APPLE_USR is required.");

        if (string.IsNullOrWhiteSpace(Apple.AppSpecificPassword))
            throw new InvalidOperationException("AgendaSync:Apple:AppSpecificPassword or APPLE_SPEC_PW is required.");

        if (Sync.PollInterval <= TimeSpan.Zero)
            throw new InvalidOperationException("AgendaSync:Sync:PollInterval must be greater than zero.");

        if (Sync.LookbackDays < 0 || Sync.FutureYears < 0)
            throw new InvalidOperationException("AgendaSync sync windows cannot be negative.");

        if (string.IsNullOrWhiteSpace(Webhook.ChannelId) ||
            string.IsNullOrWhiteSpace(Webhook.ChannelToken))
            throw new InvalidOperationException("Google webhook channel ID and token are required.");
    }

    private static string? FirstNonEmpty(params string?[] values)
        => values.FirstOrDefault(value => !string.IsNullOrWhiteSpace(value));
}

public sealed class GoogleCalendarOptions
{
    public string CalendarId { get; set; } = "primary";
    public string ServiceAccountFile { get; set; } = string.Empty;
}

public sealed class AppleCalendarOptions
{
    public string CalDavUrl { get; set; } = string.Empty;
    public string Username { get; set; } = string.Empty;
    public string AppSpecificPassword { get; set; } = string.Empty;
    public string DefaultTimeZone { get; set; } = "Europe/Amsterdam";
}

public sealed class SyncOptions
{
    public TimeSpan PollInterval { get; set; } = TimeSpan.FromMinutes(15);
    public int LookbackDays { get; set; } = 30;
    public int FutureYears { get; set; } = 1;
    public string StateFile { get; set; } = "sync-state.json";
    public bool PollOnStartup { get; set; } = true;
}

public sealed class WebhookOptions
{
    public string ChannelId { get; set; } = string.Empty;
    public string ChannelToken { get; set; } = string.Empty;
}
