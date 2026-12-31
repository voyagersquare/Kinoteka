using System.IO;
using System.Text.Json;
using Kinoteka.Models;

namespace Kinoteka.Services;

public interface IHistoryService
{
    IReadOnlyList<MediaHistoryEntry> RecentEntries { get; }
    Task LoadAsync();
    Task RecordPlaybackAsync(string filePath, long positionMs, long durationMs);
    long GetResumePositionMs(string filePath);
    Task ClearRecentAsync();
}

public sealed class HistoryService : IHistoryService
{
    private const int MaxEntries = 30;
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    private readonly SemaphoreSlim _ioLock = new(1, 1);
    private readonly string _historyPath;
    private List<MediaHistoryEntry> _entries = [];

    public IReadOnlyList<MediaHistoryEntry> RecentEntries
    {
        get
        {
            lock (_entries)
            {
                return _entries.ToList();
            }
        }
    }

    public HistoryService(ISettingsService settingsService)
    {
        _historyPath = Path.Combine(settingsService.AppDataDirectory, "history.json");
    }

    public async Task LoadAsync()
    {
        await _ioLock.WaitAsync().ConfigureAwait(false);
        try
        {
            if (!File.Exists(_historyPath))
                return;

            await using var stream = File.OpenRead(_historyPath);
            var loaded = await JsonSerializer.DeserializeAsync<List<MediaHistoryEntry>>(stream, JsonOptions)
                .ConfigureAwait(false);
            if (loaded is not null)
            {
                lock (_entries)
                {
                    _entries = loaded
                        .Where(e => !string.IsNullOrWhiteSpace(e.FilePath))
                        .OrderByDescending(e => e.LastPlayedUtc)
                        .Take(MaxEntries)
                        .ToList();
                }
            }
        }
        catch
        {
            lock (_entries)
            {
                _entries = [];
            }
        }
        finally
        {
            _ioLock.Release();
        }
    }

    public long GetResumePositionMs(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath))
            return 0;

        lock (_entries)
        {
            var entry = _entries.FirstOrDefault(
                e => string.Equals(e.FilePath, filePath, StringComparison.OrdinalIgnoreCase));
            return entry is { HasResumablePosition: true } ? entry.LastPositionMs : 0;
        }
    }

    public async Task RecordPlaybackAsync(string filePath, long positionMs, long durationMs)
    {
        if (string.IsNullOrWhiteSpace(filePath))
            return;

        // If the user reached >= 95% of the video, reset resume point to start
        var effectivePos = positionMs;
        if (durationMs > 0 && (double)positionMs / durationMs >= 0.95)
            effectivePos = 0;

        List<MediaHistoryEntry> snapshot;
        lock (_entries)
        {
            _entries.RemoveAll(e => string.Equals(e.FilePath, filePath, StringComparison.OrdinalIgnoreCase));
            _entries.Insert(0, new MediaHistoryEntry
            {
                FilePath = filePath,
                DisplayName = Path.GetFileName(filePath),
                LastPositionMs = Math.Max(0, effectivePos),
                DurationMs = Math.Max(0, durationMs),
                LastPlayedUtc = DateTime.UtcNow
            });

            if (_entries.Count > MaxEntries)
                _entries.RemoveRange(MaxEntries, _entries.Count - MaxEntries);

            snapshot = _entries.ToList();
        }

        await PersistSnapshotAsync(snapshot).ConfigureAwait(false);
    }

    public async Task ClearRecentAsync()
    {
        lock (_entries)
        {
            _entries.Clear();
        }

        await PersistSnapshotAsync([]).ConfigureAwait(false);
    }

    private async Task PersistSnapshotAsync(List<MediaHistoryEntry> snapshot)
    {
        await _ioLock.WaitAsync().ConfigureAwait(false);
        try
        {
            var dir = Path.GetDirectoryName(_historyPath);
            if (!string.IsNullOrWhiteSpace(dir))
                Directory.CreateDirectory(dir);

            var tempPath = _historyPath + ".tmp";
            await using (var stream = File.Create(tempPath))
            {
                await JsonSerializer.SerializeAsync(stream, snapshot, JsonOptions).ConfigureAwait(false);
            }

            File.Move(tempPath, _historyPath, overwrite: true);
        }
        catch
        {
            // Ignore transient IO contention on shutdown.
        }
        finally
        {
            _ioLock.Release();
        }
    }
}
