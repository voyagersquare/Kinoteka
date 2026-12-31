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

    /// <summary>
    /// Synchronous/awaitable UI-thread hook to attach or detach VideoView.MediaPlayer.
    /// MUST complete before native MediaPlayer/LibVLC disposal to prevent 0xC0000005 access violations.
    /// </summary>
    Func<MediaPlayer?, Task>? VideoSurfaceBindingHandler { get; set; }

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
    Task<(IReadOnlyList<TrackOption> Audio, int CurrentAudioId, IReadOnlyList<TrackOption> Subtitles, int CurrentSubId)> QueryTracksAsync();
    void SetAudioTrack(int trackId);
    void SetSubtitleTrack(int trackId);
    Task<bool> AddExternalSubtitleAsync(string utf8SubtitlePath);
    Task<bool> TakeSnapshotAsync(string pngFilePath);
}

/// <summary>
/// Thread-safe LibVLCSharp 3.10.2 wrapper.
/// Serializes every native libvlc_media_player_t call behind _engineLock, coalesces rapid
/// knob/slider mutations (volume, playback speed, seek, subtitle delay), and strictly awaits
/// VideoView detachment on the UI thread before disposing native resources.
/// </summary>
public sealed class LibVlcPlaybackService : IMediaPlaybackService
{
    private static bool _coreInitialized;
    private static readonly object CoreLock = new();

    private readonly SemaphoreSlim _engineLock = new(1, 1);
    private LibVLC? _libVlc;
    private MediaPlayer? _mediaPlayer;
    private Media? _currentMedia;

    private int _currentSubtitleSizePercent = 100;
    private volatile int _targetVolume = 80;
    private volatile bool _targetMuted;
    private volatile float _targetRate = 1.0f;
    private long _targetSubtitleDelayMs;
    private long _pendingResumeMs;
    private volatile bool _hasVideoOutput;
    private volatile bool _isPlayingCached;
    private long _lastTimeMs;
    private long _lastLengthMs;
    private string? _activeFilePath;
    private volatile bool _disposed;

    // Coalescing flags so dragging knobs at 60Hz never piles up overlapping native calls
    private int _volumeDirty;
    private int _muteDirty;
    private int _rateDirty;
    private int _subDelayDirty;
    private int _coalesceLoopRunning;

    public MediaPlayer? MediaPlayer => _mediaPlayer;
    public bool IsInitialized => _mediaPlayer is not null;
    public bool IsPlaying => _isPlayingCached;
    public long TimeMs => Interlocked.Read(ref _lastTimeMs);
    public long LengthMs => Interlocked.Read(ref _lastLengthMs);
    public int Volume => _targetVolume;
    public bool IsMuted => _targetMuted;
    public float PlaybackRate => _targetRate;
    public bool HasVideoOutput => _hasVideoOutput;

    public Func<MediaPlayer?, Task>? VideoSurfaceBindingHandler { get; set; }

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
        MediaPlayer? created;
        try
        {
            if (_disposed || _mediaPlayer is not null)
                return;

            _currentSubtitleSizePercent = Math.Clamp(subtitleSizePercent, 50, 200);
            await Task.Run(() => CreateEngineInternal(_currentSubtitleSizePercent)).ConfigureAwait(false);
            created = _mediaPlayer;
        }
        finally
        {
            _engineLock.Release();
        }

        await NotifyVideoSurfaceAsync(created).ConfigureAwait(false);
    }

    public async Task ReconfigureSubtitleSizeAsync(int subtitleSizePercent)
    {
        var clamped = Math.Clamp(subtitleSizePercent, 50, 200);
        if (clamped == _currentSubtitleSizePercent && _mediaPlayer is not null)
            return;

        // STEP 1: Detach VideoView.MediaPlayer SYNCHRONOUSLY on UI thread BEFORE entering native teardown!
        await NotifyVideoSurfaceAsync(null).ConfigureAwait(false);

        MediaPlayer? recreated = null;
        await _engineLock.WaitAsync().ConfigureAwait(false);
        try
        {
            if (_disposed)
                return;

            _currentSubtitleSizePercent = clamped;
            await Task.Run(() =>
            {
                DisposeEngineInternal();
                CreateEngineInternal(_currentSubtitleSizePercent);
            }).ConfigureAwait(false);
            recreated = _mediaPlayer;
        }
        finally
        {
            _engineLock.Release();
        }

        // STEP 2: Re-attach new MediaPlayer to VideoView on UI thread BEFORE starting playback!
        await NotifyVideoSurfaceAsync(recreated).ConfigureAwait(false);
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
            Interlocked.Exchange(ref _lastTimeMs, 0);
            Interlocked.Exchange(ref _lastLengthMs, 0);
            Interlocked.Exchange(ref _pendingResumeMs, Math.Max(0, startPositionMs));
            _targetRate = Math.Clamp(playbackRate, 0.25f, 2.0f);

            await Task.Run(() =>
            {
                var media = new Media(_libVlc, filePath, FromType.FromPath);
                media.AddOption(hardwareDecoding ? ":avcodec-hw=any" : ":avcodec-hw=none");
                media.AddOption(":file-caching=300");

                var started = _mediaPlayer.Play(media);
                var oldMedia = Interlocked.Exchange(ref _currentMedia, media);
                oldMedia?.Dispose();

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

    public void Play() => RunSerialized(mp => mp.Play());

    public void Pause() => RunSerialized(mp => mp.SetPause(true));

    public void TogglePlayPause() => RunSerialized(mp =>
    {
        if (mp.IsPlaying)
            mp.SetPause(true);
        else
            mp.Play();
    });

    public void Stop()
    {
        _hasVideoOutput = false;
        _isPlayingCached = false;
        RunSerialized(mp => mp.Stop());
    }

    public void SeekToMs(long targetMs) => RunSerialized(mp =>
    {
        if (!IsMediaActive(mp) || !mp.IsSeekable)
            return;
        var length = mp.Length;
        var clamped = length > 0 ? Math.Clamp(targetMs, 0, Math.Max(0, length - 200)) : Math.Max(0, targetMs);
        mp.Time = clamped;
        Interlocked.Exchange(ref _lastTimeMs, clamped);
    });

    public void SeekRelativeMs(long deltaMs) => RunSerialized(mp =>
    {
        if (!IsMediaActive(mp) || !mp.IsSeekable)
            return;
        var length = mp.Length;
        var target = mp.Time + deltaMs;
        var clamped = length > 0 ? Math.Clamp(target, 0, Math.Max(0, length - 200)) : Math.Max(0, target);
        mp.Time = clamped;
        Interlocked.Exchange(ref _lastTimeMs, clamped);
    });

    public void SetVolume(int volume)
    {
        _targetVolume = Math.Clamp(volume, 0, 100);
        Interlocked.Exchange(ref _volumeDirty, 1);
        TriggerCoalescedFlush();
    }

    public void SetMute(bool muted)
    {
        _targetMuted = muted;
        Interlocked.Exchange(ref _muteDirty, 1);
        TriggerCoalescedFlush();
    }

    public void SetPlaybackRate(float rate)
    {
        _targetRate = Math.Clamp(rate, 0.25f, 2.0f);
        Interlocked.Exchange(ref _rateDirty, 1);
        TriggerCoalescedFlush();
    }

    public void SetSubtitleDelayMs(long delayMs)
    {
        Interlocked.Exchange(ref _targetSubtitleDelayMs, Math.Clamp(delayMs, -60000, 60000));
        Interlocked.Exchange(ref _subDelayDirty, 1);
        TriggerCoalescedFlush();
    }

    public async Task<(IReadOnlyList<TrackOption> Audio, int CurrentAudioId, IReadOnlyList<TrackOption> Subtitles, int CurrentSubId)> QueryTracksAsync()
    {
        var emptySubs = new List<TrackOption>
        {
            new() { Id = -1, Name = LocalizationService.Instance.GetString("SubtitlesNone") }
        };

        if (_disposed)
            return ([], -1, emptySubs, -1);

        await _engineLock.WaitAsync().ConfigureAwait(false);
        try
        {
            var mp = _mediaPlayer;
            if (_disposed || mp is null || !IsMediaActive(mp))
                return ([], -1, emptySubs, -1);

            return await Task.Run(() =>
            {
                var audioList = new List<TrackOption>();
                var currentAudio = -1;
                var subList = new List<TrackOption>(emptySubs);
                var currentSub = -1;

                try
                {
                    var aTracks = mp.AudioTrackDescription;
                    if (aTracks is not null)
                    {
                        foreach (var t in aTracks)
                        {
                            if (t.Id == -1) continue;
                            audioList.Add(new TrackOption
                            {
                                Id = t.Id,
                                Name = string.IsNullOrWhiteSpace(t.Name) ? $"Audio #{t.Id}" : t.Name
                            });
                        }
                    }
                    currentAudio = mp.AudioTrack;
                }
                catch { }

                try
                {
                    var sTracks = mp.SpuDescription;
                    if (sTracks is not null)
                    {
                        foreach (var t in sTracks)
                        {
                            if (t.Id == -1) continue;
                            subList.Add(new TrackOption
                            {
                                Id = t.Id,
                                Name = string.IsNullOrWhiteSpace(t.Name) ? $"Titl #{t.Id}" : t.Name
                            });
                        }
                    }
                    currentSub = mp.Spu;
                }
                catch { }

                return ((IReadOnlyList<TrackOption>)audioList, currentAudio, (IReadOnlyList<TrackOption>)subList, currentSub);
            }).ConfigureAwait(false);
        }
        finally
        {
            _engineLock.Release();
        }
    }

    public void SetAudioTrack(int trackId) => RunSerialized(mp =>
    {
        if (IsMediaActive(mp))
            mp.SetAudioTrack(trackId);
    });

    public void SetSubtitleTrack(int trackId) => RunSerialized(mp =>
    {
        if (IsMediaActive(mp))
            mp.SetSpu(trackId);
    });

    public async Task<bool> AddExternalSubtitleAsync(string utf8SubtitlePath)
    {
        if (_disposed || !File.Exists(utf8SubtitlePath))
            return false;

        await _engineLock.WaitAsync().ConfigureAwait(false);
        try
        {
            var mp = _mediaPlayer;
            if (_disposed || mp is null || !IsMediaActive(mp))
                return false;

            return await Task.Run(() =>
            {
                try
                {
                    var uri = new Uri(utf8SubtitlePath).AbsoluteUri;
                    var added = mp.AddSlave(MediaSlaveType.Subtitle, uri, select: true);
                    var delay = Interlocked.Read(ref _targetSubtitleDelayMs);
                    if (added && delay != 0)
                        mp.SetSpuDelay(delay * 1000L);
                    return added;
                }
                catch
                {
                    return false;
                }
            }).ConfigureAwait(false);
        }
        finally
        {
            _engineLock.Release();
        }
    }

    public async Task<bool> TakeSnapshotAsync(string pngFilePath)
    {
        if (_disposed || !_hasVideoOutput)
            return false;

        await _engineLock.WaitAsync().ConfigureAwait(false);
        try
        {
            var mp = _mediaPlayer;
            if (_disposed || mp is null || !_hasVideoOutput || !IsMediaActive(mp))
                return false;

            return await Task.Run(() =>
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
            }).ConfigureAwait(false);
        }
        finally
        {
            _engineLock.Release();
        }
    }

    private void RunSerialized(Action<MediaPlayer> action)
    {
        if (_disposed) return;

        _ = Task.Run(async () =>
        {
            if (_disposed) return;
            await _engineLock.WaitAsync().ConfigureAwait(false);
            try
            {
                var mp = _mediaPlayer;
                if (!_disposed && mp is not null)
                    action(mp);
            }
            catch
            {
                // Prevent native wrapper errors from crashing the process.
            }
            finally
            {
                _engineLock.Release();
            }
        });
    }

    private void TriggerCoalescedFlush()
    {
        if (_disposed) return;
        if (Interlocked.CompareExchange(ref _coalesceLoopRunning, 1, 0) != 0)
            return;

        _ = Task.Run(async () =>
        {
            try
            {
                while (!_disposed)
                {
                    var doVol = Interlocked.Exchange(ref _volumeDirty, 0) == 1;
                    var doMute = Interlocked.Exchange(ref _muteDirty, 0) == 1;
                    var doRate = Interlocked.Exchange(ref _rateDirty, 0) == 1;
                    var doDelay = Interlocked.Exchange(ref _subDelayDirty, 0) == 1;

                    if (!doVol && !doMute && !doRate && !doDelay)
                        break;

                    await _engineLock.WaitAsync().ConfigureAwait(false);
                    try
                    {
                        var mp = _mediaPlayer;
                        if (!_disposed && mp is not null)
                        {
                            if (doVol) mp.Volume = _targetVolume;
                            if (doMute) mp.Mute = _targetMuted;
                            if (doRate && IsMediaActive(mp)) mp.SetRate(_targetRate);
                            if (doDelay && IsMediaActive(mp)) mp.SetSpuDelay(Interlocked.Read(ref _targetSubtitleDelayMs) * 1000L);
                        }
                    }
                    catch
                    {
                        // Ignore transient native state errors.
                    }
                    finally
                    {
                        _engineLock.Release();
                    }

                    // Gentle 35ms coalescing window so rapid wheel/drag gestures stay buttery-smooth & crash-free
                    await Task.Delay(35).ConfigureAwait(false);
                }
            }
            finally
            {
                Interlocked.Exchange(ref _coalesceLoopRunning, 0);
                // Re-check if another mutation arrived right as we exited
                if (!_disposed &&
                    (Volatile.Read(ref _volumeDirty) == 1 ||
                     Volatile.Read(ref _muteDirty) == 1 ||
                     Volatile.Read(ref _rateDirty) == 1 ||
                     Volatile.Read(ref _subDelayDirty) == 1))
                {
                    TriggerCoalescedFlush();
                }
            }
        });
    }

    private static bool IsMediaActive(MediaPlayer mp)
    {
        var state = mp.State;
        return state is VLCState.Playing or VLCState.Paused or VLCState.Buffering or VLCState.Opening;
    }

    private async Task NotifyVideoSurfaceAsync(MediaPlayer? mp)
    {
        var handler = VideoSurfaceBindingHandler;
        if (handler is not null)
        {
            try
            {
                await handler(mp).ConfigureAwait(false);
            }
            catch
            {
                // Ignore if window is already closed.
            }
        }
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
        var clamped = Math.Clamp(percent, 50, 200);
        var mapped = (int)Math.Round(16.0 * (100.0 / clamped));
        return Math.Clamp(mapped, 9, 26);
    }

    private void OnPlaying(object? sender, EventArgs e)
    {
        _isPlayingCached = true;
        PlayingStateChanged?.Invoke(this, true);

        var resume = Interlocked.Exchange(ref _pendingResumeMs, 0);
        RunSerialized(mp =>
        {
            mp.Volume = _targetVolume;
            mp.Mute = _targetMuted;
            if (Math.Abs(_targetRate - 1.0f) > 0.001f)
                mp.SetRate(_targetRate);
            var delay = Interlocked.Read(ref _targetSubtitleDelayMs);
            if (delay != 0)
                mp.SetSpuDelay(delay * 1000L);
            if (resume > 0 && mp.IsSeekable)
                mp.Time = resume;
            TracksChanged?.Invoke(this, EventArgs.Empty);
        });
    }

    private void OnPaused(object? sender, EventArgs e)
    {
        _isPlayingCached = false;
        PlayingStateChanged?.Invoke(this, false);
    }

    private void OnStopped(object? sender, EventArgs e)
    {
        _hasVideoOutput = false;
        _isPlayingCached = false;
        PlayingStateChanged?.Invoke(this, false);
        VideoOutputChanged?.Invoke(this, false);
    }

    private void OnEndReached(object? sender, EventArgs e)
    {
        _isPlayingCached = false;
        PlayingStateChanged?.Invoke(this, false);
        Task.Run(() => MediaEnded?.Invoke(this, EventArgs.Empty));
    }

    private void OnEncounteredError(object? sender, EventArgs e)
    {
        _isPlayingCached = false;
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
        Interlocked.Exchange(ref _lastTimeMs, e.Time);
        TimeChanged?.Invoke(this, e.Time);
    }

    private void OnLengthChanged(object? sender, MediaPlayerLengthChangedEventArgs e)
    {
        Interlocked.Exchange(ref _lastLengthMs, e.Length);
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
            try { _mediaPlayer.Dispose(); } catch { }
            _mediaPlayer = null;
        }

        Interlocked.Exchange(ref _currentMedia, null)?.Dispose();

        try { _libVlc?.Dispose(); } catch { }
        _libVlc = null;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        _engineLock.Wait();
        try
        {
            DisposeEngineInternal();
        }
        finally
        {
            _engineLock.Release();
            _engineLock.Dispose();
        }
    }
}
