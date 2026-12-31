using System.IO;
using Kinoteka.Models;
using LibVLCSharp.Shared;

namespace Kinoteka.Services;

public interface IMediaPlaybackService : IDisposable
{
    MediaPlayer? MediaPlayer { get; }
    bool IsInitialized { get; }
    bool IsPlaying { get; }
    long TimeMs { get; }
    long LengthMs { get; }
    int Volume { get; }
    bool IsMuted { get; }
    float PlaybackRate { get; }
    bool HasVideoOutput { get; }

    event EventHandler<MediaPlayer?>? MediaPlayerChanged;
    event EventHandler<bool>? PlayingStateChanged;
    event EventHandler<long>? TimeChanged;
    event EventHandler<long>? LengthChanged;
    event EventHandler? MediaEnded;
    event EventHandler? TracksChanged;
    event EventHandler<bool>? VideoOutputChanged;
    event EventHandler<string>? PlaybackError;

    Task InitializeAsync(int subtitleSizePercent);
    Task ReconfigureSubtitleSizeAsync(int subtitleSizePercent);
    Task LoadAndPlayAsync(string filePath, bool hardwareDecoding, long startPositionMs = 0, float playbackRate = 1.0f);
    void Play();
    void Pause();
    void TogglePlayPause();
    void Stop();
    void SeekToMs(long targetMs);
    void SeekRelativeMs(long deltaMs);
    void SetVolume(int volume);
    void SetMute(bool muted);
    void SetPlaybackRate(float rate);
    void SetSubtitleDelayMs(long delayMs);
    IReadOnlyList<TrackOption> GetAudioTracks();
    IReadOnlyList<TrackOption> GetSubtitleTracks();
    int GetCurrentAudioTrackId();
    int GetCurrentSubtitleTrackId();
    void SetAudioTrack(int trackId);
    void SetSubtitleTrack(int trackId);
    Task<bool> AddExternalSubtitleAsync(string utf8SubtitlePath);
    Task<bool> TakeSnapshotAsync(string pngFilePath);
}

public sealed class LibVlcPlaybackService : IMediaPlaybackService
{
    private static bool _coreInitialized;
    private static readonly object CoreLock = new();

    private readonly SemaphoreSlim _engineLock = new(1, 1);
    private LibVLC? _libVlc;
    private MediaPlayer? _mediaPlayer;
    private Media? _currentMedia;

    private int _currentSubtitleSizePercent = 100;
    private int _targetVolume = 80;
    private bool _targetMuted;
    private float _targetRate = 1.0f;
    private long _targetSubtitleDelayMs;
    private long _pendingResumeMs;
    private bool _hasVideoOutput;
    private string? _activeFilePath;
    private bool _disposed;

    public MediaPlayer? MediaPlayer => _mediaPlayer;
    public bool IsInitialized => _mediaPlayer is not null;
    public bool IsPlaying => _mediaPlayer?.IsPlaying ?? false;
    public long TimeMs => _mediaPlayer?.Time ?? 0;
    public long LengthMs => _mediaPlayer?.Length ?? 0;
    public int Volume => _targetVolume;
    public bool IsMuted => _targetMuted;
    public float PlaybackRate => _targetRate;
    public bool HasVideoOutput => _hasVideoOutput;

    public event EventHandler<MediaPlayer?>? MediaPlayerChanged;
    public event EventHandler<bool>? PlayingStateChanged;
    public event EventHandler<long>? TimeChanged;
    public event EventHandler<long>? LengthChanged;
    public event EventHandler? MediaEnded;
    public event EventHandler? TracksChanged;
    public event EventHandler<bool>? VideoOutputChanged;
    public event EventHandler<string>? PlaybackError;

    public async Task InitializeAsync(int subtitleSizePercent)
    {
        await _engineLock.WaitAsync().ConfigureAwait(false);
        try
        {
            if (_disposed || _mediaPlayer is not null)
                return;

            _currentSubtitleSizePercent = Math.Clamp(subtitleSizePercent, 50, 200);
            await Task.Run(() => CreateEngineInternal(_currentSubtitleSizePercent)).ConfigureAwait(false);
        }
        finally
        {
            _engineLock.Release();
        }

        MediaPlayerChanged?.Invoke(this, _mediaPlayer);
    }

    public async Task ReconfigureSubtitleSizeAsync(int subtitleSizePercent)
    {
        var clamped = Math.Clamp(subtitleSizePercent, 50, 200);
        if (clamped == _currentSubtitleSizePercent && _mediaPlayer is not null)
            return;

        await _engineLock.WaitAsync().ConfigureAwait(false);
        try
        {
            if (_disposed)
                return;

            _currentSubtitleSizePercent = clamped;
            MediaPlayerChanged?.Invoke(this, null);

            await Task.Run(() =>
            {
                DisposeEngineInternal();
                CreateEngineInternal(_currentSubtitleSizePercent);
            }).ConfigureAwait(false);
        }
        finally
        {
            _engineLock.Release();
        }

        MediaPlayerChanged?.Invoke(this, _mediaPlayer);
    }

    public async Task LoadAndPlayAsync(string filePath, bool hardwareDecoding, long startPositionMs = 0, float playbackRate = 1.0f)
    {
        if (_disposed)
            return;

        if (!File.Exists(filePath))
        {
            PlaybackError?.Invoke(this, LocalizationService.Instance.Format("ErrorFileNotFound", Path.GetFileName(filePath)));
            return;
        }

        var fileInfo = new FileInfo(filePath);
        if (fileInfo.Length == 0)
        {
            PlaybackError?.Invoke(this, LocalizationService.Instance.Format("ErrorCorruptedOrUnplayable", Path.GetFileName(filePath)));
            return;
        }

        if (_mediaPlayer is null)
            await InitializeAsync(_currentSubtitleSizePercent).ConfigureAwait(false);

        await _engineLock.WaitAsync().ConfigureAwait(false);
        try
        {
            if (_disposed || _libVlc is null || _mediaPlayer is null)
                return;

            _activeFilePath = filePath;
            _hasVideoOutput = false;
            _pendingResumeMs = Math.Max(0, startPositionMs);
            _targetRate = Math.Clamp(playbackRate, 0.25f, 2.0f);

            await Task.Run(() =>
            {
                var media = new Media(_libVlc, filePath, FromType.FromPath);
                media.AddOption(hardwareDecoding ? ":avcodec-hw=any" : ":avcodec-hw=none");
                media.AddOption(":file-caching=300");

                var oldMedia = Interlocked.Exchange(ref _currentMedia, media);
                oldMedia?.Dispose();

                var started = _mediaPlayer.Play(media);
                if (!started)
                {
                    PlaybackError?.Invoke(
                        this,
                        LocalizationService.Instance.Format("ErrorCorruptedOrUnplayable", Path.GetFileName(filePath)));
                }
            }).ConfigureAwait(false);
        }
        finally
        {
            _engineLock.Release();
        }
    }

    public void Play()
    {
        var mp = _mediaPlayer;
        if (mp is null || _disposed) return;
        Task.Run(() => mp.Play());
    }

    public void Pause()
    {
        var mp = _mediaPlayer;
        if (mp is null || _disposed) return;
        Task.Run(() => mp.SetPause(true));
    }

    public void TogglePlayPause()
    {
        var mp = _mediaPlayer;
        if (mp is null || _disposed) return;
        Task.Run(() =>
        {
            if (mp.IsPlaying)
                mp.SetPause(true);
            else
                mp.Play();
        });
    }

    public void Stop()
    {
        var mp = _mediaPlayer;
        if (mp is null || _disposed) return;
        _hasVideoOutput = false;
        Task.Run(() => mp.Stop());
    }

    public void SeekToMs(long targetMs)
    {
        var mp = _mediaPlayer;
        if (mp is null || _disposed) return;
        var length = mp.Length;
        var clamped = length > 0 ? Math.Clamp(targetMs, 0, Math.Max(0, length - 200)) : Math.Max(0, targetMs);
        Task.Run(() =>
        {
            if (mp.IsSeekable)
                mp.Time = clamped;
        });
    }

    public void SeekRelativeMs(long deltaMs)
    {
        var mp = _mediaPlayer;
        if (mp is null || _disposed) return;
        SeekToMs(mp.Time + deltaMs);
    }

    public void SetVolume(int volume)
    {
        _targetVolume = Math.Clamp(volume, 0, 100);
        var mp = _mediaPlayer;
        if (mp is null || _disposed) return;
        Task.Run(() => mp.Volume = _targetVolume);
    }

    public void SetMute(bool muted)
    {
        _targetMuted = muted;
        var mp = _mediaPlayer;
        if (mp is null || _disposed) return;
        Task.Run(() => mp.Mute = _targetMuted);
    }

    public void SetPlaybackRate(float rate)
    {
        _targetRate = Math.Clamp(rate, 0.25f, 2.0f);
        var mp = _mediaPlayer;
        if (mp is null || _disposed) return;
        Task.Run(() => mp.SetRate(_targetRate));
    }

    public void SetSubtitleDelayMs(long delayMs)
    {
        _targetSubtitleDelayMs = Math.Clamp(delayMs, -60000, 60000);
        var mp = _mediaPlayer;
        if (mp is null || _disposed) return;
        var micros = _targetSubtitleDelayMs * 1000L;
        Task.Run(() => mp.SetSpuDelay(micros));
    }

    public IReadOnlyList<TrackOption> GetAudioTracks()
    {
        var mp = _mediaPlayer;
        if (mp is null || _disposed)
            return [];

        try
        {
            var tracks = mp.AudioTrackDescription;
            if (tracks is null || tracks.Length == 0)
                return [];

            return tracks
                .Where(t => t.Id != -1)
                .Select(t => new TrackOption
                {
                    Id = t.Id,
                    Name = string.IsNullOrWhiteSpace(t.Name) ? $"Audio #{t.Id}" : t.Name
                })
                .ToList();
        }
        catch
        {
            return [];
        }
    }

    public IReadOnlyList<TrackOption> GetSubtitleTracks()
    {
        var mp = _mediaPlayer;
        var list = new List<TrackOption>
        {
            new()
            {
                Id = -1,
                Name = LocalizationService.Instance.GetString("SubtitlesNone")
            }
        };

        if (mp is null || _disposed)
            return list;

        try
        {
            var spu = mp.SpuDescription;
            if (spu is not null)
            {
                foreach (var t in spu)
                {
                    if (t.Id == -1) continue;
                    list.Add(new TrackOption
                    {
                        Id = t.Id,
                        Name = string.IsNullOrWhiteSpace(t.Name) ? $"Titl #{t.Id}" : t.Name
                    });
                }
            }
        }
        catch
        {
            // Ignore transient track query errors while switching media.
        }

        return list;
    }

    public int GetCurrentAudioTrackId() => _mediaPlayer?.AudioTrack ?? -1;

    public int GetCurrentSubtitleTrackId() => _mediaPlayer?.Spu ?? -1;

    public void SetAudioTrack(int trackId)
    {
        var mp = _mediaPlayer;
        if (mp is null || _disposed) return;
        Task.Run(() => mp.SetAudioTrack(trackId));
    }

    public void SetSubtitleTrack(int trackId)
    {
        var mp = _mediaPlayer;
        if (mp is null || _disposed) return;
        Task.Run(() => mp.SetSpu(trackId));
    }

    public Task<bool> AddExternalSubtitleAsync(string utf8SubtitlePath)
    {
        var mp = _mediaPlayer;
        if (mp is null || _disposed || !File.Exists(utf8SubtitlePath))
            return Task.FromResult(false);

        return Task.Run(() =>
        {
            try
            {
                var uri = new Uri(utf8SubtitlePath).AbsoluteUri;
                var added = mp.AddSlave(MediaSlaveType.Subtitle, uri, select: true);
                if (added && _targetSubtitleDelayMs != 0)
                    mp.SetSpuDelay(_targetSubtitleDelayMs * 1000L);
                return added;
            }
            catch
            {
                return false;
            }
        });
    }

    public Task<bool> TakeSnapshotAsync(string pngFilePath)
    {
        var mp = _mediaPlayer;
        if (mp is null || _disposed || !_hasVideoOutput)
            return Task.FromResult(false);

        return Task.Run(() =>
        {
            try
            {
                var dir = Path.GetDirectoryName(pngFilePath);
                if (!string.IsNullOrWhiteSpace(dir))
                    Directory.CreateDirectory(dir);
                return mp.TakeSnapshot(0, pngFilePath, 0, 0);
            }
            catch
            {
                return false;
            }
        });
    }

    private void CreateEngineInternal(int subtitleSizePercent)
    {
        lock (CoreLock)
        {
            if (!_coreInitialized)
            {
                Core.Initialize();
                _coreInitialized = true;
            }
        }

        var relFontSize = MapSubtitlePercentToFreetypeRelSize(subtitleSizePercent);
        var options = new[]
        {
            "--no-video-title-show",
            "--no-sub-autodetect-file",
            "--subsdec-encoding=UTF-8",
            "--freetype-font=Segoe UI",
            $"--freetype-rel-fontsize={relFontSize}",
            "--quiet"
        };

        _libVlc = new LibVLC(options);
        _mediaPlayer = new MediaPlayer(_libVlc)
        {
            EnableHardwareDecoding = true,
            Volume = _targetVolume,
            Mute = _targetMuted
        };

        _mediaPlayer.Playing += OnPlaying;
        _mediaPlayer.Paused += OnPaused;
        _mediaPlayer.Stopped += OnStopped;
        _mediaPlayer.EndReached += OnEndReached;
        _mediaPlayer.EncounteredError += OnEncounteredError;
        _mediaPlayer.TimeChanged += OnTimeChanged;
        _mediaPlayer.LengthChanged += OnLengthChanged;
        _mediaPlayer.Vout += OnVout;
        _mediaPlayer.ESAdded += OnElementaryStreamChanged;
        _mediaPlayer.ESDeleted += OnElementaryStreamChanged;
    }

    private static int MapSubtitlePercentToFreetypeRelSize(int percent)
    {
        // LibVLC freetype-rel-fontsize is inverted (smaller value => bigger subtitle text).
        // 100% -> 16 (normal), 50% -> 24 (small), 200% -> 10 (extra large)
        var clamped = Math.Clamp(percent, 50, 200);
        var mapped = (int)Math.Round(16.0 * (100.0 / clamped));
        return Math.Clamp(mapped, 9, 26);
    }

    private void OnPlaying(object? sender, EventArgs e)
    {
        PlayingStateChanged?.Invoke(this, true);

        // Apply saved volume, mute, rate, subtitle delay, and resume timestamp off the callback thread
        var mp = _mediaPlayer;
        var resume = Interlocked.Exchange(ref _pendingResumeMs, 0);
        Task.Run(() =>
        {
            if (mp is null || _disposed) return;
            mp.Volume = _targetVolume;
            mp.Mute = _targetMuted;
            if (Math.Abs(_targetRate - 1.0f) > 0.001f)
                mp.SetRate(_targetRate);
            if (_targetSubtitleDelayMs != 0)
                mp.SetSpuDelay(_targetSubtitleDelayMs * 1000L);
            if (resume > 0 && mp.IsSeekable)
                mp.Time = resume;
            TracksChanged?.Invoke(this, EventArgs.Empty);
        });
    }

    private void OnPaused(object? sender, EventArgs e)
    {
        PlayingStateChanged?.Invoke(this, false);
    }

    private void OnStopped(object? sender, EventArgs e)
    {
        _hasVideoOutput = false;
        PlayingStateChanged?.Invoke(this, false);
        VideoOutputChanged?.Invoke(this, false);
    }

    private void OnEndReached(object? sender, EventArgs e)
    {
        PlayingStateChanged?.Invoke(this, false);
        Task.Run(() => MediaEnded?.Invoke(this, EventArgs.Empty));
    }

    private void OnEncounteredError(object? sender, EventArgs e)
    {
        PlayingStateChanged?.Invoke(this, false);
        var fileName = string.IsNullOrWhiteSpace(_activeFilePath)
            ? string.Empty
            : Path.GetFileName(_activeFilePath);
        Task.Run(() => PlaybackError?.Invoke(
            this,
            LocalizationService.Instance.Format("ErrorCorruptedOrUnplayable", fileName)));
    }

    private void OnTimeChanged(object? sender, MediaPlayerTimeChangedEventArgs e)
    {
        TimeChanged?.Invoke(this, e.Time);
    }

    private void OnLengthChanged(object? sender, MediaPlayerLengthChangedEventArgs e)
    {
        LengthChanged?.Invoke(this, e.Length);
    }

    private void OnVout(object? sender, MediaPlayerVoutEventArgs e)
    {
        _hasVideoOutput = e.Count > 0;
        VideoOutputChanged?.Invoke(this, _hasVideoOutput);
    }

    private void OnElementaryStreamChanged(object? sender, MediaPlayerESAddedEventArgs e)
    {
        Task.Run(() => TracksChanged?.Invoke(this, EventArgs.Empty));
    }

    private void OnElementaryStreamChanged(object? sender, MediaPlayerESDeletedEventArgs e)
    {
        Task.Run(() => TracksChanged?.Invoke(this, EventArgs.Empty));
    }

    private void DisposeEngineInternal()
    {
        if (_mediaPlayer is not null)
        {
            _mediaPlayer.Playing -= OnPlaying;
            _mediaPlayer.Paused -= OnPaused;
            _mediaPlayer.Stopped -= OnStopped;
            _mediaPlayer.EndReached -= OnEndReached;
            _mediaPlayer.EncounteredError -= OnEncounteredError;
            _mediaPlayer.TimeChanged -= OnTimeChanged;
            _mediaPlayer.LengthChanged -= OnLengthChanged;
            _mediaPlayer.Vout -= OnVout;
            _mediaPlayer.ESAdded -= OnElementaryStreamChanged;
            _mediaPlayer.ESDeleted -= OnElementaryStreamChanged;

            try { _mediaPlayer.Stop(); } catch { }
            _mediaPlayer.Dispose();
            _mediaPlayer = null;
        }

        Interlocked.Exchange(ref _currentMedia, null)?.Dispose();

        _libVlc?.Dispose();
        _libVlc = null;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        MediaPlayerChanged?.Invoke(this, null);
        DisposeEngineInternal();
        _engineLock.Dispose();
    }
}
