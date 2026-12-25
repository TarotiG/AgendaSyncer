using System.Net;
using AgendaSyncer.Core.Configuration;
using AgendaSyncer.Core.Models;
using Google;
using Google.Apis.Auth.OAuth2;
using Google.Apis.Calendar.v3;
using Google.Apis.Calendar.v3.Data;
using Google.Apis.Services;

namespace AgendaSyncer.Core.Providers;

public sealed class GoogleCalendarProvider : ICalendarProvider, IDisposable
{
    private readonly AgendaSyncOptions _options;
    private readonly SemaphoreSlim _serviceGate = new(1, 1);
    private CalendarService? _service;

    public GoogleCalendarProvider(AgendaSyncOptions options)
    {
        _options = options;
    }

    public CalendarOrigin Origin => CalendarOrigin.Google;

    public async Task ValidateConnectionAsync(CancellationToken cancellationToken)
    {
        CalendarService service = await GetServiceAsync(cancellationToken);
        await service.CalendarList.Get(_options.Google.CalendarId).ExecuteAsync(cancellationToken);
    }

    public async Task<CalendarSnapshot> ListAsync(CalendarQuery query, CancellationToken cancellationToken)
    {
        CalendarService service = await GetServiceAsync(cancellationToken);
        bool incremental = !string.IsNullOrWhiteSpace(query.SyncToken);
        var events = new List<SyncEvent>();
        string? pageToken = null;
        string? nextSyncToken = null;

        try
        {
            do
            {
                EventsResource.ListRequest request = service.Events.List(_options.Google.CalendarId);
                request.PageToken = pageToken;
                request.ShowDeleted = incremental;
                request.SingleEvents = true;

                if (incremental)
                {
                    request.SyncToken = query.SyncToken;
                }
                else
                {
                    request.TimeMinDateTimeOffset = query.From;
                    request.TimeMaxDateTimeOffset = query.To;
                    request.OrderBy = EventsResource.ListRequest.OrderByEnum.StartTime;
                }

                Events response = await request.ExecuteAsync(cancellationToken);
                events.AddRange((response.Items ?? []).Select(GoogleEventMapper.ToSyncEvent));
                pageToken = response.NextPageToken;
                nextSyncToken = response.NextSyncToken ?? nextSyncToken;
            } while (pageToken is not null);
        }
        catch (GoogleApiException exception) when (exception.HttpStatusCode == HttpStatusCode.Gone)
        {
            throw new GoogleSyncTokenExpiredException(exception);
        }

        return new CalendarSnapshot(!incremental, events, nextSyncToken);
    }

    public async Task UpsertAsync(SyncEvent source, SyncEvent? existing, CancellationToken cancellationToken)
    {
        source.ValidateWritable();
        CalendarService service = await GetServiceAsync(cancellationToken);
        Event googleEvent = GoogleEventMapper.ToGoogleEvent(source);

        if (string.IsNullOrWhiteSpace(existing?.ProviderId))
        {
            await service.Events.Insert(googleEvent, _options.Google.CalendarId)
                .ExecuteAsync(cancellationToken);
            return;
        }

        await service.Events.Update(googleEvent, _options.Google.CalendarId, existing.ProviderId)
            .ExecuteAsync(cancellationToken);
    }

    public async Task DeleteAsync(SyncEvent target, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(target.ProviderId))
            throw new InvalidOperationException($"Google event '{target.SyncId}' has no provider ID.");

        CalendarService service = await GetServiceAsync(cancellationToken);
        await service.Events.Delete(_options.Google.CalendarId, target.ProviderId)
            .ExecuteAsync(cancellationToken);
    }

    public void Dispose()
    {
        _service?.Dispose();
        _serviceGate.Dispose();
    }

    private async Task<CalendarService> GetServiceAsync(CancellationToken cancellationToken)
    {
        await _serviceGate.WaitAsync(cancellationToken);
        try
        {
            if (_service is not null)
                return _service;

            await using FileStream stream = File.OpenRead(_options.Google.ServiceAccountFile);
            GoogleCredential credential = await GoogleCredential.FromStreamAsync(stream, cancellationToken);
            _service = new CalendarService(new BaseClientService.Initializer
            {
                HttpClientInitializer = credential.CreateScoped(CalendarService.Scope.Calendar),
                ApplicationName = "AgendaSyncer"
            });

            return _service;
        }
        finally
        {
            _serviceGate.Release();
        }
    }
}
