using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Kinoteka.Models;
using Kinoteka.Services;
using LibVLCSharp.Shared;

namespace Kinoteka.ViewModels;

public sealed partial class MainViewModel : ObservableObject, IDisposable
{
    private readonly IMediaPlaybackService _playback;
    private readonly ISettingsService _settingsService;
    private readonly IHistoryService _historyService;
    private readonly IPlaylistService _playlistService;
    private readonly ISubtitleService _subtitleService;
    private readonly IThemeService _themeService;
    private readonly Dispatcher _dispatcher;

    private readonly DispatcherTimer _osdTimer;
    private readonly DispatcherTimer _positionSaveTimer;
    private readonly DispatcherTimer _subtitleResizeDebounceTimer;

    private bool _isSeeking;
    private bool _suppressKnobSync;
    private bool _suppressTrackSelection;
    private bool _disposed;
    private DateTime _lastUiTimeUpdate = DateTime.MinValue;
    private string? _lastExternalSubtitlePath;
    private int _pendingSubtitleSizePercent = 100;

    public IMediaPlaybackService PlaybackService => _playback;
    public ISettingsService SettingsService => _settingsService;
    public IHistoryService HistoryService => _historyService;
    public IPlaylistService PlaylistService => _playlistService;
    public IThemeService ThemeService => _themeService;
    public PlaylistViewModel Playlist { get; } = new();

    public ObservableCollection<MediaHistoryEntry> RecentFiles { get; } = [];
    public ObservableCollection<TrackOption> AudioTracks { get; } = [];
    public ObservableCollection<TrackOption> SubtitleTracks { get; } = [];

    public float[] AvailableSpeeds { get; } = [0.25f, 0.5f, 0.75f, 1.0f, 1.25f, 1.5f, 1.75f, 2.0f];

    [ObservableProperty] private string _currentFilePath = string.Empty;
    [ObservableProperty] private string _currentTitle = string.Empty;
    [ObservableProperty] private bool _hasActiveMedia;
    [ObservableProperty] private bool _isPlaying;
    [ObservableProperty] private bool _isAudioOnly;
    [ObservableProperty] private long _currentTimeMs;
    [ObservableProperty] private long _durationMs;
    [ObservableProperty] private double _seekPositionMs;
    [ObservableProperty] private int _volume = 80;
    [ObservableProperty] private bool _isMuted;
    [ObservableProperty] private float _playbackSpeed = 1.0f;
    [ObservableProperty] private bool _hardwareDecoding = true;
    [ObservableProperty] private bool _resumeLastPosition = true;
    [ObservableProperty] private bool _autoLoadSubtitles = true;
    [ObservableProperty] private SubtitleEncodingOption _subtitleEncoding = SubtitleEncodingOption.Auto;
    [ObservableProperty] private int _subtitleSizePercent = 100;
    [ObservableProperty] private long _subtitleDelayMs;
    [ObservableProperty] private AppTheme _currentTheme = AppTheme.Light;
    [ObservableProperty] private bool _isFullscreen;
    [ObservableProperty] private bool _isMiniMode;
    [ObservableProperty] private bool _alwaysOnTop;
    [ObservableProperty] private bool _isControlsVisible = true;
    [ObservableProperty] private bool _isDragOver;
    [ObservableProperty] private bool _isSubtitlePanelOpen;
    [ObservableProperty] private bool _isAudioPanelOpen;
    [ObservableProperty] private bool _isRecentPanelOpen;
    [ObservableProperty] private bool _isSpeedPanelOpen;
    [ObservableProperty] private string _osdMessage = string.Empty;
    [ObservableProperty] private string _errorMessage = string.Empty;
    [ObservableProperty] private TrackOption? _selectedAudioTrack;
    [ObservableProperty] private TrackOption? _selectedSubtitleTrack;
    [ObservableProperty] private double _channelKnobValue = 1.0;

    public string WindowTitle => string.IsNullOrWhiteSpace(CurrentTitle)
        ? LocalizationService.Instance["AppTitle"]
        : $"{CurrentTitle} — {LocalizationService.Instance["AppTitle"]}";

    public string SpeedDisplay => $"{PlaybackSpeed:0.##}x";
    public string VolumeDisplay => IsMuted ? "0%" : $"{Volume}%";
    public string SubtitleSizeDisplay => $"{SubtitleSizePercent}%";
    public string SubtitleDelayDisplay => $"{SubtitleDelayMs:+#;-#;0} ms";
    public bool ShowTvFrame => !IsFullscreen;
    public bool ShowDockedPlaylist => Playlist.IsOpen && !IsFullscreen && !IsMiniMode;
    public bool ShowOverlayPlaylist => Playlist.IsOpen && (IsFullscreen || IsMiniMode);
    public bool HasAnyOverlayPanelOpen => IsSubtitlePanelOpen || IsAudioPanelOpen || IsRecentPanelOpen || IsSpeedPanelOpen || ShowOverlayPlaylist;

    public event EventHandler? OpenFileRequested;
    public event EventHandler? OpenFilesRequested;
    public event EventHandler? OpenFolderRequested;
    public event EventHandler? OpenSubtitleRequested;
    public event EventHandler? OpenSettingsRequested;
    public event EventHandler? SaveM3uRequested;
    public event EventHandler? LoadM3uRequested;

    public MainViewModel(
        IMediaPlaybackService playback,
        ISettingsService settingsService,
        IHistoryService historyService,
        IPlaylistService playlistService,
        ISubtitleService subtitleService,
        IThemeService themeService)
    {
        _playback = playback;
        _settingsService = settingsService;
        _historyService = historyService;
        _playlistService = playlistService;
        _subtitleService = subtitleService;
        _themeService = themeService;
        _dispatcher = Application.Current?.Dispatcher ?? Dispatcher.CurrentDispatcher;

        _osdTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2.2) };
        _osdTimer.Tick += (_, _) =>
        {
            _osdTimer.Stop();
            OsdMessage = string.Empty;
        };

        _positionSaveTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
        _positionSaveTimer.Tick += async (_, _) => await SaveCurrentPositionAsync();

        // Debounce subtitle size reconfiguration (650ms) so dragging the 3D knob never destroys LibVLC mid-drag!
        _subtitleResizeDebounceTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(650) };
        _subtitleResizeDebounceTimer.Tick += async (_, _) =>
        {
            _subtitleResizeDebounceTimer.Stop();
            await ApplySubtitleSizeAsync(_pendingSubtitleSizePercent);
        };

        ApplySettingsToProperties(_settingsService.Current);

        Playlist.PlayItemRequested += async (_, item) => await PlayPlaylistItemAsync(item);
        Playlist.AddFilesRequested += (_, _) => OpenFilesRequested?.Invoke(this, EventArgs.Empty);
        Playlist.AddFolderRequested += (_, _) => OpenFolderRequested?.Invoke(this, EventArgs.Empty);
        Playlist.SaveM3uRequested += (_, _) => SaveM3uRequested?.Invoke(this, EventArgs.Empty);
        Playlist.LoadM3uRequested += (_, _) => LoadM3uRequested?.Invoke(this, EventArgs.Empty);
        Playlist.SettingsChanged += (_, _) =>
        {
            NotifyLayoutVisibilityChanged();
            _ = PersistSettingsAsync();
        };
        Playlist.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(PlaylistViewModel.IsOpen))
                NotifyLayoutVisibilityChanged();
        };

        _playback.PlayingStateChanged += OnPlaybackPlayingStateChanged;
        _playback.TimeChanged += OnPlaybackTimeChanged;
        _playback.LengthChanged += OnPlaybackLengthChanged;
        _playback.MediaEnded += OnPlaybackMediaEnded;
        _playback.TracksChanged += OnPlaybackTracksChanged;
        _playback.VideoOutputChanged += OnPlaybackVideoOutputChanged;
        _playback.PlaybackError += OnPlaybackError;
    }

    public async Task InitializeAsync(string[] startupArgs)
    {
        RefreshRecentFiles();
        await _playback.InitializeAsync(SubtitleSizePercent);
        _playback.SetVolume(Volume);
        _playback.SetMute(IsMuted);
        _playback.SetSubtitleDelayMs(SubtitleDelayMs);

        if (startupArgs is { Length: > 0 })
        {
            var validPaths = startupArgs.Where(p => !string.IsNullOrWhiteSpace(p)).ToArray();
            if (validPaths.Length > 0)
            {
                await OpenPathsAsync(validPaths, replaceQueue: true);
            }
        }
    }

    public async Task OpenPathsAsync(IEnumerable<string> paths, bool replaceQueue = true)
    {
        ClearError();
        CloseFloatingPanels();

        var rawList = paths.Where(p => !string.IsNullOrWhiteSpace(p)).ToList();
        if (rawList.Count == 0)
            return;

        if (rawList.Count == 1 && HasActiveMedia && MediaFormats.IsSubtitleFile(rawList[0]))
        {
            await LoadExternalSubtitleAsync(rawList[0]);
            return;
        }

        if (rawList.Count == 1 && File.Exists(rawList[0]) &&
            !MediaFormats.IsSupportedMedia(rawList[0]) &&
            !MediaFormats.IsPlaylistFile(rawList[0]))
        {
            ReportError(LocalizationService.Instance.Format("ErrorUnsupportedFormat", Path.GetFileName(rawList[0])));
            return;
        }

        var items = await _playlistService.ScanPathsAsync(rawList);
        if (items.Count == 0)
        {
            if (rawList.Any(Directory.Exists))
                ReportError(LocalizationService.Instance["ErrorNoMediaInFolder"]);
            else
                ReportError(LocalizationService.Instance.Format("ErrorFileNotFound", Path.GetFileName(rawList[0])));
            return;
        }

        var shouldStartImmediately = replaceQueue || !HasActiveMedia;
        if (replaceQueue)
            Playlist.ReplaceItems(items);
        else
            Playlist.AppendItems(items);

        if (shouldStartImmediately && Playlist.Items.Count > 0)
            await PlayPlaylistItemAsync(Playlist.Items[0]);
    }

    public async Task LoadM3uPlaylistAsync(string m3uPath)
    {
        var items = await _playlistService.LoadM3uAsync(m3uPath);
        if (items.Count == 0)
        {
            ReportError(LocalizationService.Instance["ErrorNoMediaInFolder"]);
            return;
        }

        Playlist.ReplaceItems(items);
        await PlayPlaylistItemAsync(Playlist.Items[0]);
    }

    public async Task SaveM3uPlaylistAsync(string m3uPath)
    {
        try
        {
            await _playlistService.SaveM3uAsync(m3uPath, Playlist.Items);
            ShowOsd(LocalizationService.Instance.Format("OsdPlaylistSaved", Path.GetFileName(m3uPath)));
        }
        catch (Exception ex)
        {
            ReportError(ex.Message);
        }
    }

    public async Task PlayPlaylistItemAsync(PlaylistItem item)
    {
        Playlist.SetCurrentItem(item);
        var idx = Playlist.CurrentIndex;
        if (idx >= 0)
            ChannelKnobValue = (idx % 6) + 1;

        await PlayFileInternalAsync(item.FilePath);
    }

    public async Task PlayFileInternalAsync(string filePath)
    {
        ClearError();
        await SaveCurrentPositionAsync();

        if (!File.Exists(filePath))
        {
            ReportError(LocalizationService.Instance.Format("ErrorFileNotFound", Path.GetFileName(filePath)));
            return;
        }

        if (!MediaFormats.IsSupportedMedia(filePath))
        {
            ReportError(LocalizationService.Instance.Format("ErrorUnsupportedFormat", Path.GetFileName(filePath)));
            return;
        }

        _lastExternalSubtitlePath = null;
        CurrentFilePath = filePath;
        CurrentTitle = Path.GetFileName(filePath);
        HasActiveMedia = true;
        IsAudioOnly = MediaFormats.IsAudioExtension(Path.GetExtension(filePath));
        CurrentTimeMs = 0;
        SeekPositionMs = 0;
        DurationMs = 0;
        OnPropertyChanged(nameof(WindowTitle));

        var resumeMs = ResumeLastPosition ? _historyService.GetResumePositionMs(filePath) : 0;
        await _playback.LoadAndPlayAsync(filePath, HardwareDecoding, resumeMs, PlaybackSpeed);

        if (resumeMs > 3000)
        {
            var ts = TimeSpan.FromMilliseconds(resumeMs);
            var formatted = ts.TotalHours >= 1 ? ts.ToString(@"h\:mm\:ss") : ts.ToString(@"mm\:ss");
            ShowOsd(LocalizationService.Instance.Format("OsdResumedFrom", formatted));
        }

        await _historyService.RecordPlaybackAsync(filePath, resumeMs, 0);
        RefreshRecentFiles();

        if (AutoLoadSubtitles && !IsAudioOnly)
        {
            var matchingSub = await _subtitleService.FindMatchingSubtitleAsync(filePath);
            if (!string.IsNullOrWhiteSpace(matchingSub))
            {
                await Task.Delay(350);
                await LoadExternalSubtitleAsync(matchingSub, silentIfFailed: true);
            }
        }
    }

    public async Task LoadExternalSubtitleAsync(string subtitleFilePath, bool silentIfFailed = false)
    {
        try
        {
            var preparedPath = await _subtitleService.PrepareUtf8SubtitleFileAsync(subtitleFilePath, SubtitleEncoding);
            var ok = await _playback.AddExternalSubtitleAsync(preparedPath);
            if (ok)
            {
                _lastExternalSubtitlePath = subtitleFilePath;
                ShowOsd(LocalizationService.Instance.Format("OsdSubtitleLoaded", Path.GetFileName(subtitleFilePath)));
                await Task.Delay(250);
                RefreshTracksOnUi();
            }
            else if (!silentIfFailed)
            {
                ReportError(LocalizationService.Instance.Format("ErrorSubtitleLoadFailed", Path.GetFileName(subtitleFilePath)));
            }
        }
        catch
        {
            if (!silentIfFailed)
                ReportError(LocalizationService.Instance.Format("ErrorSubtitleLoadFailed", Path.GetFileName(subtitleFilePath)));
        }
    }

    [RelayCommand]
    private void TogglePlayPause()
    {
        if (!HasActiveMedia)
        {
            if (Playlist.Items.Count > 0)
                _ = PlayPlaylistItemAsync(Playlist.Items[0]);
            else
                OpenFileRequested?.Invoke(this, EventArgs.Empty);
            return;
        }

        _playback.TogglePlayPause();
        ShowOsd(IsPlaying ? LocalizationService.Instance["OsdPause"] : LocalizationService.Instance["OsdPlay"]);
    }

    [RelayCommand]
    private async Task StopAsync()
    {
        await SaveCurrentPositionAsync();
        _playback.Stop();
        IsPlaying = false;
        CurrentTimeMs = 0;
        SeekPositionMs = 0;
        ShowOsd(LocalizationService.Instance["OsdStop"]);
    }

    [RelayCommand]
    private async Task NextTrackAsync()
    {
        var next = Playlist.GetNextItem(manualTrigger: true);
        if (next is not null)
            await PlayPlaylistItemAsync(next);
    }

    [RelayCommand]
    private async Task PreviousTrackAsync()
    {
        if (CurrentTimeMs > 4000 && Playlist.Items.Count <= 1)
        {
            _playback.SeekToMs(0);
            return;
        }

        var prev = Playlist.GetPreviousItem();
        if (prev is not null)
            await PlayPlaylistItemAsync(prev);
    }

    [RelayCommand]
    private void SeekBackward()
    {
        if (!HasActiveMedia) return;
        _playback.SeekRelativeMs(-10_000);
        ShowOsd(LocalizationService.Instance.Format("OsdSeekFormat", "-10 s"));
    }

    [RelayCommand]
    private void SeekForward()
    {
        if (!HasActiveMedia) return;
        _playback.SeekRelativeMs(10_000);
        ShowOsd(LocalizationService.Instance.Format("OsdSeekFormat", "+10 s"));
    }

    public void BeginSeek() => _isSeeking = true;

    public void CommitSeek(double positionMs)
    {
        _isSeeking = false;
        var target = (long)Math.Clamp(positionMs, 0, Math.Max(0, DurationMs));
        CurrentTimeMs = target;
        SeekPositionMs = target;
        _playback.SeekToMs(target);
    }

    [RelayCommand]
    private void ToggleMute() => IsMuted = !IsMuted;

    [RelayCommand]
    private void VolumeUp()
    {
        if (IsMuted) IsMuted = false;
        Volume = Math.Clamp(Volume + 5, 0, 100);
    }

    [RelayCommand]
    private void VolumeDown() => Volume = Math.Clamp(Volume - 5, 0, 100);

    [RelayCommand]
    private void SetSpeed(float speed)
    {
        PlaybackSpeed = Math.Clamp(speed, 0.25f, 2.0f);
        IsSpeedPanelOpen = false;
    }

    [RelayCommand]
    private void ToggleFullscreen()
    {
        if (IsMiniMode && !IsFullscreen)
            IsMiniMode = false;
        IsFullscreen = !IsFullscreen;
        if (!IsFullscreen)
            IsControlsVisible = true;
    }

    [RelayCommand]
    private void ExitFullscreen()
    {
        if (IsFullscreen)
        {
            IsFullscreen = false;
            IsControlsVisible = true;
        }
    }

    [RelayCommand]
    private void ToggleMiniMode()
    {
        if (IsFullscreen)
            IsFullscreen = false;
        IsMiniMode = !IsMiniMode;
    }

    [RelayCommand]
    private void ToggleAlwaysOnTop()
    {
        AlwaysOnTop = !AlwaysOnTop;
        _ = PersistSettingsAsync();
    }

    [RelayCommand]
    private void ToggleTheme()
    {
        CurrentTheme = CurrentTheme == AppTheme.Light ? AppTheme.Dark : AppTheme.Light;
    }

    [RelayCommand]
    private void ToggleSubtitlePanel()
    {
        var next = !IsSubtitlePanelOpen;
        CloseFloatingPanels();
        IsSubtitlePanelOpen = next;
        if (next) RefreshTracksOnUi();
    }

    [RelayCommand]
    private void ToggleAudioPanel()
    {
        var next = !IsAudioPanelOpen;
        CloseFloatingPanels();
        IsAudioPanelOpen = next;
        if (next) RefreshTracksOnUi();
    }

    [RelayCommand]
    private void ToggleRecentPanel()
    {
        var next = !IsRecentPanelOpen;
        CloseFloatingPanels();
        IsRecentPanelOpen = next;
        if (next) RefreshRecentFiles();
    }

    [RelayCommand]
    private void ToggleSpeedPanel()
    {
        var next = !IsSpeedPanelOpen;
        CloseFloatingPanels();
        IsSpeedPanelOpen = next;
    }

    [RelayCommand]
    private void CloseFloatingPanels()
    {
        IsSubtitlePanelOpen = false;
        IsAudioPanelOpen = false;
        IsRecentPanelOpen = false;
        IsSpeedPanelOpen = false;
    }

    [RelayCommand]
    private async Task TakeSnapshotAsync()
    {
        if (!HasActiveMedia || IsAudioOnly)
        {
            ShowOsd(LocalizationService.Instance["OsdSnapshotFailed"]);
            return;
        }

        var dir = _settingsService.GetEffectiveSnapshotDirectory();
        var baseName = Path.GetFileNameWithoutExtension(CurrentFilePath);
        if (string.IsNullOrWhiteSpace(baseName))
            baseName = "Kinoteka";
        var stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");
        var filePath = Path.Combine(dir, $"{baseName}_{stamp}.png");

        var ok = await _playback.TakeSnapshotAsync(filePath);
        ShowOsd(ok
            ? LocalizationService.Instance.Format("OsdSnapshotSaved", Path.GetFileName(filePath))
            : LocalizationService.Instance["OsdSnapshotFailed"]);
    }

    [RelayCommand]
    private void OpenFileDialog() => OpenFileRequested?.Invoke(this, EventArgs.Empty);

    [RelayCommand]
    private void OpenFilesDialog() => OpenFilesRequested?.Invoke(this, EventArgs.Empty);

    [RelayCommand]
    private void OpenFolderDialog() => OpenFolderRequested?.Invoke(this, EventArgs.Empty);

    [RelayCommand]
    private void OpenSubtitleDialog()
    {
        CloseFloatingPanels();
        OpenSubtitleRequested?.Invoke(this, EventArgs.Empty);
    }

    [RelayCommand]
    private void OpenSettingsDialog()
    {
        CloseFloatingPanels();
        OpenSettingsRequested?.Invoke(this, EventArgs.Empty);
    }

    [RelayCommand]
    private async Task OpenRecentFileAsync(MediaHistoryEntry? entry)
    {
        if (entry is null) return;
        CloseFloatingPanels();
        await OpenPathsAsync([entry.FilePath], replaceQueue: true);
    }

    [RelayCommand]
    private async Task ClearRecentFilesAsync()
    {
        await _historyService.ClearRecentAsync();
        RefreshRecentFiles();
    }

    [RelayCommand]
    private void ClearError() => ErrorMessage = string.Empty;

    [RelayCommand]
    private void AdjustSubtitleDelay(string? deltaText)
    {
        if (long.TryParse(deltaText, out var deltaMs))
            SubtitleDelayMs = Math.Clamp(SubtitleDelayMs + deltaMs, -60000, 60000);
    }

    [RelayCommand]
    private void ResetSubtitleDelay() => SubtitleDelayMs = 0;

    [RelayCommand]
    private async Task SetSubtitleEncodingAsync(SubtitleEncodingOption option)
    {
        SubtitleEncoding = option;
        await PersistSettingsAsync();

        if (!string.IsNullOrWhiteSpace(_lastExternalSubtitlePath) && File.Exists(_lastExternalSubtitlePath))
        {
            await LoadExternalSubtitleAsync(_lastExternalSubtitlePath);
        }
    }

    public void ReportError(string message)
    {
        _dispatcher.BeginInvoke(() => ErrorMessage = message);
    }

    public void ShowOsd(string message)
    {
        _dispatcher.BeginInvoke(() =>
        {
            OsdMessage = message;
            _osdTimer.Stop();
            _osdTimer.Start();
        });
    }

    private void NotifyLayoutVisibilityChanged()
    {
        OnPropertyChanged(nameof(ShowTvFrame));
        OnPropertyChanged(nameof(ShowDockedPlaylist));
        OnPropertyChanged(nameof(ShowOverlayPlaylist));
        OnPropertyChanged(nameof(HasAnyOverlayPanelOpen));
    }

    partial void OnIsFullscreenChanged(bool value) => NotifyLayoutVisibilityChanged();
    partial void OnIsMiniModeChanged(bool value) => NotifyLayoutVisibilityChanged();
    partial void OnIsSubtitlePanelOpenChanged(bool value) => OnPropertyChanged(nameof(HasAnyOverlayPanelOpen));
    partial void OnIsAudioPanelOpenChanged(bool value) => OnPropertyChanged(nameof(HasAnyOverlayPanelOpen));
    partial void OnIsRecentPanelOpenChanged(bool value) => OnPropertyChanged(nameof(HasAnyOverlayPanelOpen));
    partial void OnIsSpeedPanelOpenChanged(bool value) => OnPropertyChanged(nameof(HasAnyOverlayPanelOpen));

    partial void OnVolumeChanged(int value)
    {
        var clamped = Math.Clamp(value, 0, 100);
        if (clamped != value)
        {
            Volume = clamped;
            return;
        }

        _playback.SetVolume(clamped);
        OnPropertyChanged(nameof(VolumeDisplay));
        if (!_suppressKnobSync)
            ShowOsd(LocalizationService.Instance.Format("OsdVolumeFormat", clamped));
        _ = PersistSettingsAsync();
    }

    partial void OnIsMutedChanged(bool value)
    {
        _playback.SetMute(value);
        OnPropertyChanged(nameof(VolumeDisplay));
        if (!_suppressKnobSync)
            ShowOsd(value
                ? LocalizationService.Instance["OsdMuted"]
                : LocalizationService.Instance.Format("OsdVolumeFormat", Volume));
        _ = PersistSettingsAsync();
    }

    partial void OnPlaybackSpeedChanged(float value)
    {
        var clamped = (float)Math.Round(Math.Clamp(value, 0.25f, 2.0f), 2);
        if (Math.Abs(clamped - value) > 0.001f)
        {
            PlaybackSpeed = clamped;
            return;
        }

        _playback.SetPlaybackRate(clamped);
        OnPropertyChanged(nameof(SpeedDisplay));
        if (!_suppressKnobSync)
            ShowOsd(LocalizationService.Instance.Format("OsdSpeedFormat", clamped));
        _ = PersistSettingsAsync();
    }

    partial void OnSubtitleDelayMsChanged(long value)
    {
        _playback.SetSubtitleDelayMs(value);
        OnPropertyChanged(nameof(SubtitleDelayDisplay));
        if (!_suppressKnobSync)
            ShowOsd(LocalizationService.Instance.Format("OsdSubtitleDelay", value));
        _ = PersistSettingsAsync();
    }

    partial void OnSubtitleSizePercentChanged(int value)
    {
        var clamped = Math.Clamp(value, 50, 200);
        if (clamped != value)
        {
            SubtitleSizePercent = clamped;
            return;
        }

        OnPropertyChanged(nameof(SubtitleSizeDisplay));
        if (!_suppressKnobSync)
        {
            _pendingSubtitleSizePercent = clamped;
            ShowOsd(LocalizationService.Instance.Format("OsdSubtitleSize", clamped));
            _subtitleResizeDebounceTimer.Stop();
            _subtitleResizeDebounceTimer.Start();
        }
        _ = PersistSettingsAsync();
    }

    partial void OnCurrentThemeChanged(AppTheme value)
    {
        _themeService.ApplyTheme(value);
        _ = PersistSettingsAsync();
    }

    partial void OnSelectedAudioTrackChanged(TrackOption? value)
    {
        if (!_suppressTrackSelection && value is not null)
            _playback.SetAudioTrack(value.Id);
    }

    partial void OnSelectedSubtitleTrackChanged(TrackOption? value)
    {
        if (!_suppressTrackSelection && value is not null)
            _playback.SetSubtitleTrack(value.Id);
    }

    private async Task ApplySubtitleSizeAsync(int sizePercent)
    {
        var wasActive = HasActiveMedia && !string.IsNullOrWhiteSpace(CurrentFilePath);
        var savedTime = CurrentTimeMs;
        var wasPlaying = IsPlaying;
        var savedExternalSub = _lastExternalSubtitlePath;

        await _playback.ReconfigureSubtitleSizeAsync(sizePercent);
        _playback.SetVolume(Volume);
        _playback.SetMute(IsMuted);
        _playback.SetSubtitleDelayMs(SubtitleDelayMs);

        if (wasActive)
        {
            await _playback.LoadAndPlayAsync(CurrentFilePath, HardwareDecoding, savedTime, PlaybackSpeed);
            if (!string.IsNullOrWhiteSpace(savedExternalSub) && File.Exists(savedExternalSub))
            {
                await Task.Delay(350);
                await LoadExternalSubtitleAsync(savedExternalSub, silentIfFailed: true);
            }
            if (!wasPlaying)
            {
                await Task.Delay(250);
                _playback.Pause();
            }
        }
    }

    public async Task ApplySettingsFromDialogAsync(AppSettings updated)
    {
        var hwChanged = updated.HardwareDecoding != HardwareDecoding;
        var subSizeChanged = updated.SubtitleSizePercent != SubtitleSizePercent;
        var encChanged = updated.SubtitleEncoding != SubtitleEncoding;

        _suppressKnobSync = true;
        CurrentTheme = updated.Theme;
        HardwareDecoding = updated.HardwareDecoding;
        ResumeLastPosition = updated.ResumeLastPosition;
        AutoLoadSubtitles = updated.AutoLoadSubtitles;
        SubtitleEncoding = updated.SubtitleEncoding;
        SubtitleDelayMs = updated.SubtitleDelayMs;
        AlwaysOnTop = updated.AlwaysOnTop;
        _settingsService.Current.SnapshotDirectory = updated.SnapshotDirectory;
        _suppressKnobSync = false;

        if (subSizeChanged)
        {
            SubtitleSizePercent = updated.SubtitleSizePercent;
        }
        else if (hwChanged && HasActiveMedia && !string.IsNullOrWhiteSpace(CurrentFilePath))
        {
            var savedTime = CurrentTimeMs;
            await _playback.LoadAndPlayAsync(CurrentFilePath, HardwareDecoding, savedTime, PlaybackSpeed);
            ShowOsd(HardwareDecoding
                ? LocalizationService.Instance["OsdHwDecOn"]
                : LocalizationService.Instance["OsdHwDecOff"]);
        }

        if (encChanged && !string.IsNullOrWhiteSpace(_lastExternalSubtitlePath) && File.Exists(_lastExternalSubtitlePath))
        {
            await LoadExternalSubtitleAsync(_lastExternalSubtitlePath, silentIfFailed: true);
        }

        await PersistSettingsAsync();
    }

    private void ApplySettingsToProperties(AppSettings s)
    {
        _suppressKnobSync = true;
        Volume = s.Volume;
        IsMuted = s.IsMuted;
        PlaybackSpeed = s.PlaybackSpeed;
        HardwareDecoding = s.HardwareDecoding;
        ResumeLastPosition = s.ResumeLastPosition;
        AutoLoadSubtitles = s.AutoLoadSubtitles;
        SubtitleEncoding = s.SubtitleEncoding;
        SubtitleSizePercent = s.SubtitleSizePercent;
        SubtitleDelayMs = s.SubtitleDelayMs;
        CurrentTheme = s.Theme;
        AlwaysOnTop = s.AlwaysOnTop;
        Playlist.LoadSettings(s.RepeatMode, s.IsShuffleEnabled, isOpen: false);
        _suppressKnobSync = false;
    }

    public Task PersistSettingsAsync()
    {
        var s = _settingsService.Current;
        s.Theme = CurrentTheme;
        s.Volume = Volume;
        s.IsMuted = IsMuted;
        s.PlaybackSpeed = PlaybackSpeed;
        s.HardwareDecoding = HardwareDecoding;
        s.ResumeLastPosition = ResumeLastPosition;
        s.AutoLoadSubtitles = AutoLoadSubtitles;
        s.SubtitleEncoding = SubtitleEncoding;
        s.SubtitleSizePercent = SubtitleSizePercent;
        s.SubtitleDelayMs = SubtitleDelayMs;
        s.AlwaysOnTop = AlwaysOnTop;
        s.RepeatMode = Playlist.RepeatMode;
        s.IsShuffleEnabled = Playlist.IsShuffleEnabled;
        s.IsPlaylistOpen = Playlist.IsOpen;
        return _settingsService.SaveAsync(s);
    }

    public async Task SaveCurrentPositionAsync()
    {
        if (HasActiveMedia && !string.IsNullOrWhiteSpace(CurrentFilePath) && CurrentTimeMs > 0)
        {
            await _historyService.RecordPlaybackAsync(CurrentFilePath, CurrentTimeMs, DurationMs);
        }
    }

    private void RefreshRecentFiles()
    {
        _dispatcher.BeginInvoke(() =>
        {
            RecentFiles.Clear();
            foreach (var entry in _historyService.RecentEntries)
                RecentFiles.Add(entry);
        });
    }

    private void RefreshTracksOnUi()
    {
        _ = Task.Run(async () =>
        {
            var (audio, currentAudio, subs, currentSub) = await _playback.QueryTracksAsync().ConfigureAwait(false);
            await _dispatcher.InvokeAsync(() =>
            {
                if (_disposed) return;
                _suppressTrackSelection = true;
                try
                {
                    AudioTracks.Clear();
                    foreach (var t in audio) AudioTracks.Add(t);
                    SelectedAudioTrack = AudioTracks.FirstOrDefault(t => t.Id == currentAudio) ?? AudioTracks.FirstOrDefault();

                    SubtitleTracks.Clear();
                    foreach (var t in subs) SubtitleTracks.Add(t);
                    SelectedSubtitleTrack = SubtitleTracks.FirstOrDefault(t => t.Id == currentSub) ?? SubtitleTracks.FirstOrDefault();
                }
                finally
                {
                    _suppressTrackSelection = false;
                }
            });
        });
    }

    private void OnPlaybackPlayingStateChanged(object? sender, bool playing)
    {
        _dispatcher.BeginInvoke(() =>
        {
            IsPlaying = playing;
            if (playing)
                _positionSaveTimer.Start();
            else
                _positionSaveTimer.Stop();
        });
    }

    private void OnPlaybackTimeChanged(object? sender, long timeMs)
    {
        var now = DateTime.UtcNow;
        if ((now - _lastUiTimeUpdate).TotalMilliseconds < 120)
            return;
        _lastUiTimeUpdate = now;

        _dispatcher.BeginInvoke(() =>
        {
            CurrentTimeMs = timeMs;
            if (!_isSeeking)
                SeekPositionMs = timeMs;
        });
    }

    private void OnPlaybackLengthChanged(object? sender, long lengthMs)
    {
        _dispatcher.BeginInvoke(() =>
        {
            DurationMs = Math.Max(0, lengthMs);
            if (Playlist.CurrentItem is not null && lengthMs > 0)
                Playlist.CurrentItem.Duration = TimeSpan.FromMilliseconds(lengthMs);
        });
    }

    private void OnPlaybackMediaEnded(object? sender, EventArgs e)
    {
        _dispatcher.BeginInvoke(async () =>
        {
            IsPlaying = false;
            if (!string.IsNullOrWhiteSpace(CurrentFilePath))
                await _historyService.RecordPlaybackAsync(CurrentFilePath, DurationMs, DurationMs);

            var next = Playlist.GetNextItem(manualTrigger: false);
            if (next is not null)
                await PlayPlaylistItemAsync(next);
        });
    }

    private void OnPlaybackTracksChanged(object? sender, EventArgs e) => RefreshTracksOnUi();

    private void OnPlaybackVideoOutputChanged(object? sender, bool hasVideo)
    {
        _dispatcher.BeginInvoke(() => IsAudioOnly = HasActiveMedia && !hasVideo);
    }

    private void OnPlaybackError(object? sender, string message) => ReportError(message);

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        _osdTimer.Stop();
        _positionSaveTimer.Stop();
        _subtitleResizeDebounceTimer.Stop();

        _playback.PlayingStateChanged -= OnPlaybackPlayingStateChanged;
        _playback.TimeChanged -= OnPlaybackTimeChanged;
        _playback.LengthChanged -= OnPlaybackLengthChanged;
        _playback.MediaEnded -= OnPlaybackMediaEnded;
        _playback.TracksChanged -= OnPlaybackTracksChanged;
        _playback.VideoOutputChanged -= OnPlaybackVideoOutputChanged;
        _playback.PlaybackError -= OnPlaybackError;

        if (HasActiveMedia && !string.IsNullOrWhiteSpace(CurrentFilePath))
        {
            try
            {
                _historyService.RecordPlaybackAsync(CurrentFilePath, CurrentTimeMs, DurationMs).GetAwaiter().GetResult();
                PersistSettingsAsync().GetAwaiter().GetResult();
            }
            catch
            {
                // Best-effort flush on exit.
            }
        }
    }
}
