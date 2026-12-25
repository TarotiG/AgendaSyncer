using System.Text.Json;
using AgendaSyncer.Core.Configuration;

namespace AgendaSyncer.Core.Synchronization;

public sealed class SyncState
{
    public string? GoogleSyncToken { get; set; }
    public DateTimeOffset? LastGoogleToAppleSync { get; set; }
    public DateTimeOffset? LastAppleToGoogleSync { get; set; }
}

public interface ISyncStateStore
{
    Task<SyncState> ReadAsync(CancellationToken cancellationToken);
    Task SaveAsync(SyncState state, CancellationToken cancellationToken);
}

public sealed class FileSyncStateStore : ISyncStateStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };

    private readonly string _path;
    private readonly SemaphoreSlim _gate = new(1, 1);

    public FileSyncStateStore(AgendaSyncOptions options)
    {
        _path = Path.GetFullPath(options.Sync.StateFile);
    }

    public async Task<SyncState> ReadAsync(CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            return await ReadCoreAsync(cancellationToken);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task SaveAsync(SyncState state, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            string? directory = Path.GetDirectoryName(_path);
            if (directory is not null)
                Directory.CreateDirectory(directory);

            string temporaryPath = _path + ".tmp";
            await using (FileStream stream = File.Create(temporaryPath))
            {
                await JsonSerializer.SerializeAsync(stream, state, JsonOptions, cancellationToken);
                await stream.FlushAsync(cancellationToken);
            }

            File.Move(temporaryPath, _path, true);
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<SyncState> ReadCoreAsync(CancellationToken cancellationToken)
    {
        if (!File.Exists(_path))
            return new SyncState();

        await using FileStream stream = File.OpenRead(_path);
        return await JsonSerializer.DeserializeAsync<SyncState>(stream, JsonOptions, cancellationToken)
               ?? new SyncState();
    }
}
