using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using Kinoteka.Models;

namespace Kinoteka.Services;

public interface ISettingsService
{
    string AppDataDirectory { get; }
    AppSettings Current { get; }
    Task<AppSettings> LoadAsync();
    Task SaveAsync(AppSettings settings);
    string GetEffectiveSnapshotDirectory();
}

public sealed class SettingsService : ISettingsService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly SemaphoreSlim _ioLock = new(1, 1);
    private readonly string _settingsPath;

    public string AppDataDirectory { get; }
    public AppSettings Current { get; private set; } = new();

    public SettingsService()
    {
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        AppDataDirectory = Path.Combine(appData, "Kinoteka");
        Directory.CreateDirectory(AppDataDirectory);
        _settingsPath = Path.Combine(AppDataDirectory, "settings.json");
    }

    public async Task<AppSettings> LoadAsync()
    {
        await _ioLock.WaitAsync().ConfigureAwait(false);
        try
        {
            if (!File.Exists(_settingsPath))
            {
                Current = new AppSettings();
                return Current;
            }

            await using var stream = File.OpenRead(_settingsPath);
            var loaded = await JsonSerializer.DeserializeAsync<AppSettings>(stream, JsonOptions)
                .ConfigureAwait(false);
            Current = Sanitize(loaded ?? new AppSettings());
            return Current;
        }
        catch
        {
            Current = new AppSettings();
            return Current;
        }
        finally
        {
            _ioLock.Release();
        }
    }

    public async Task SaveAsync(AppSettings settings)
    {
        Current = Sanitize(settings);
        await _ioLock.WaitAsync().ConfigureAwait(false);
        try
        {
            Directory.CreateDirectory(AppDataDirectory);
            var tempPath = _settingsPath + ".tmp";
            await using (var stream = File.Create(tempPath))
            {
                await JsonSerializer.SerializeAsync(stream, Current, JsonOptions).ConfigureAwait(false);
            }

            File.Move(tempPath, _settingsPath, overwrite: true);
        }
        catch
        {
            // Ignore transient file system locks when closing rapidly.
        }
        finally
        {
            _ioLock.Release();
        }
    }

    public string GetEffectiveSnapshotDirectory()
    {
        if (!string.IsNullOrWhiteSpace(Current.SnapshotDirectory))
        {
            Directory.CreateDirectory(Current.SnapshotDirectory);
            return Current.SnapshotDirectory;
        }

        var pictures = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);
        var defaultDir = Path.Combine(
            string.IsNullOrWhiteSpace(pictures) ? AppDataDirectory : pictures,
            "Kinoteka");
        Directory.CreateDirectory(defaultDir);
        return defaultDir;
    }

    private static AppSettings Sanitize(AppSettings s)
    {
        s.Volume = Math.Clamp(s.Volume, 0, 100);
        s.PlaybackSpeed = Math.Clamp(s.PlaybackSpeed, 0.25f, 2.0f);
        s.SubtitleSizePercent = Math.Clamp(s.SubtitleSizePercent, 50, 200);
        s.SubtitleDelayMs = Math.Clamp(s.SubtitleDelayMs, -60000, 60000);
        s.WindowWidth = Math.Clamp(s.WindowWidth, 640, 3840);
        s.WindowHeight = Math.Clamp(s.WindowHeight, 440, 2160);
        if (string.IsNullOrWhiteSpace(s.CultureName))
            s.CultureName = "hr";
        return s;
    }
}
