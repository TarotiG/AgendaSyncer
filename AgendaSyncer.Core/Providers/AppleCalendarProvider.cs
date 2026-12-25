using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using AgendaSyncer.Core.Configuration;
using AgendaSyncer.Core.Models;

namespace AgendaSyncer.Core.Providers;

public sealed class AppleCalendarProvider : ICalendarProvider
{
    private static readonly HttpMethod ReportMethod = new("REPORT");
    private static readonly HttpMethod PropFindMethod = new("PROPFIND");
    private readonly HttpClient _httpClient;
    private readonly AgendaSyncOptions _options;

    public AppleCalendarProvider(HttpClient httpClient, AgendaSyncOptions options)
    {
        _httpClient = httpClient;
        _options = options;
    }

    public CalendarOrigin Origin => CalendarOrigin.Apple;

    public async Task ValidateConnectionAsync(CancellationToken cancellationToken)
    {
        const string body = """
            <?xml version="1.0" encoding="UTF-8"?>
            <d:propfind xmlns:d="DAV:">
              <d:prop><d:displayname/><d:resourcetype/></d:prop>
            </d:propfind>
            """;

        using HttpRequestMessage request = CreateRequest(PropFindMethod, _options.Apple.CalDavUrl, body);
        request.Headers.TryAddWithoutValidation("Depth", "0");
        using HttpResponseMessage response = await _httpClient.SendAsync(request, cancellationToken);
        response.EnsureSuccessStatusCode();
    }

    public async Task<CalendarSnapshot> ListAsync(CalendarQuery query, CancellationToken cancellationToken)
    {
        string start = query.From.ToUniversalTime().ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture);
        string end = query.To.ToUniversalTime().ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture);
        string body = $"""
            <?xml version="1.0" encoding="UTF-8"?>
            <c:calendar-query xmlns:c="urn:ietf:params:xml:ns:caldav" xmlns:d="DAV:">
              <d:prop>
                <d:getetag/>
                <c:calendar-data/>
              </d:prop>
              <c:filter>
                <c:comp-filter name="VCALENDAR">
                  <c:comp-filter name="VEVENT">
                    <c:time-range start="{start}" end="{end}"/>
                  </c:comp-filter>
                </c:comp-filter>
              </c:filter>
            </c:calendar-query>
            """;

        using HttpRequestMessage request = CreateRequest(ReportMethod, _options.Apple.CalDavUrl, body);
        request.Headers.TryAddWithoutValidation("Depth", "1");
        using HttpResponseMessage response = await _httpClient.SendAsync(request, cancellationToken);
        response.EnsureSuccessStatusCode();

        string responseXml = await response.Content.ReadAsStringAsync(cancellationToken);
        return new CalendarSnapshot(
            true,
            AppleEventMapper.ParseReport(responseXml, _options.Apple));
    }

    public async Task UpsertAsync(SyncEvent source, SyncEvent? existing, CancellationToken cancellationToken)
    {
        source.ValidateWritable();
        Uri resourceUri = existing?.ResourceUri is not null
            ? ResolveUri(existing.ResourceUri)
            : CreateResourceUri(source.ICalUid!);

        using HttpRequestMessage request = CreateRequest(
            HttpMethod.Put,
            resourceUri,
            AppleEventMapper.Serialize(source),
            "text/calendar; charset=utf-8");

        if (existing?.ETag is not null)
            request.Headers.TryAddWithoutValidation("If-Match", existing.ETag);
        else
            request.Headers.TryAddWithoutValidation("If-None-Match", "*");

        using HttpResponseMessage response = await _httpClient.SendAsync(request, cancellationToken);
        if (response.StatusCode == HttpStatusCode.PreconditionFailed)
            throw new InvalidOperationException($"CalDAV event '{source.ICalUid}' changed concurrently.");

        response.EnsureSuccessStatusCode();
    }

    public async Task DeleteAsync(SyncEvent target, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(target.ResourceUri))
            throw new InvalidOperationException($"CalDAV event '{target.SyncId}' has no resource URI.");

        using HttpRequestMessage request = CreateRequest(
            HttpMethod.Delete,
            ResolveUri(target.ResourceUri),
            null);
        if (target.ETag is not null)
            request.Headers.TryAddWithoutValidation("If-Match", target.ETag);

        using HttpResponseMessage response = await _httpClient.SendAsync(request, cancellationToken);
        response.EnsureSuccessStatusCode();
    }

    private HttpRequestMessage CreateRequest(
        HttpMethod method,
        string uri,
        string? content,
        string? contentType = "application/xml; charset=utf-8")
        => CreateRequest(method, new Uri(uri, UriKind.Absolute), content, contentType);

    private HttpRequestMessage CreateRequest(
        HttpMethod method,
        Uri uri,
        string? content,
        string? contentType = "application/xml; charset=utf-8")
    {
        var request = new HttpRequestMessage(method, uri);
        string rawCredentials = $"{_options.Apple.Username}:{_options.Apple.AppSpecificPassword}";
        string credentials = Convert.ToBase64String(Encoding.UTF8.GetBytes(rawCredentials));
        request.Headers.Authorization = new AuthenticationHeaderValue("Basic", credentials);
        request.Headers.TryAddWithoutValidation("User-Agent", "AgendaSyncer/1.0");

        if (content is not null)
        {
            request.Content = new StringContent(content, Encoding.UTF8);
            request.Content.Headers.ContentType = MediaTypeHeaderValue.Parse(contentType!);
        }

        return request;
    }

    private Uri ResolveUri(string resourceUri)
    {
        Uri baseUri = new(_options.Apple.CalDavUrl.EndsWith('/')
            ? _options.Apple.CalDavUrl
            : _options.Apple.CalDavUrl + "/");
        return Uri.TryCreate(resourceUri, UriKind.Absolute, out Uri? absolute)
            ? absolute
            : new Uri(baseUri, resourceUri.TrimStart('/'));
    }

    private Uri CreateResourceUri(string iCalUid)
    {
        string escapedUid = Uri.EscapeDataString(iCalUid.Replace("/", "-", StringComparison.Ordinal));
        Uri baseUri = new(_options.Apple.CalDavUrl.TrimEnd('/') + "/");
        return new Uri(baseUri, escapedUid + ".ics");
    }
}
