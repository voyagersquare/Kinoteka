using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Kinoteka.Models;
using Kinoteka.Services;

namespace Kinoteka.ViewModels;

public sealed partial class SettingsViewModel : ObservableObject
{
    public sealed record ChoiceItem<T>(T Value, string Label)
    {
        public override string ToString() => Label;
    }

    public IReadOnlyList<ChoiceItem<AppTheme>> ThemeOptions { get; }
    public IReadOnlyList<ChoiceItem<SubtitleEncodingOption>> EncodingOptions { get; }

    [ObservableProperty] private ChoiceItem<AppTheme> _selectedTheme;
    [ObservableProperty] private ChoiceItem<SubtitleEncodingOption> _selectedEncoding;
    [ObservableProperty] private bool _hardwareDecoding;
    [ObservableProperty] private bool _resumeLastPosition;
    [ObservableProperty] private bool _autoLoadSubtitles;
    [ObservableProperty] private int _subtitleSizePercent;
    [ObservableProperty] private long _subtitleDelayMs;
    [ObservableProperty] private bool _alwaysOnTop;
    [ObservableProperty] private string _snapshotDirectory;

    public string SubtitleSizeDisplay => $"{SubtitleSizePercent}%";
    public string SubtitleDelayDisplay => $"{SubtitleDelayMs:+#;-#;0} ms";

    public event EventHandler? BrowseSnapshotFolderRequested;
    public event EventHandler<bool>? CloseRequested;

    public SettingsViewModel(AppSettings source, string effectiveSnapshotDirectory)
    {
        var loc = LocalizationService.Instance;

        ThemeOptions =
        [
            new ChoiceItem<AppTheme>(AppTheme.Light, loc["ThemeLight"]),
            new ChoiceItem<AppTheme>(AppTheme.Dark, loc["ThemeDark"])
        ];

        EncodingOptions =
        [
            new ChoiceItem<SubtitleEncodingOption>(SubtitleEncodingOption.Auto, loc["EncodingAuto"]),
            new ChoiceItem<SubtitleEncodingOption>(SubtitleEncodingOption.Utf8, loc["EncodingUtf8"]),
            new ChoiceItem<SubtitleEncodingOption>(SubtitleEncodingOption.Windows1250, loc["EncodingWin1250"])
        ];

        _selectedTheme = ThemeOptions.First(o => o.Value == source.Theme);
        _selectedEncoding = EncodingOptions.First(o => o.Value == source.SubtitleEncoding);
        _hardwareDecoding = source.HardwareDecoding;
        _resumeLastPosition = source.ResumeLastPosition;
        _autoLoadSubtitles = source.AutoLoadSubtitles;
        _subtitleSizePercent = source.SubtitleSizePercent;
        _subtitleDelayMs = source.SubtitleDelayMs;
        _alwaysOnTop = source.AlwaysOnTop;
        _snapshotDirectory = string.IsNullOrWhiteSpace(source.SnapshotDirectory)
            ? effectiveSnapshotDirectory
            : source.SnapshotDirectory;
    }

    public AppSettings BuildUpdatedSettings(AppSettings baseSettings)
    {
        return new AppSettings
        {
            Theme = SelectedTheme.Value,
            Volume = baseSettings.Volume,
            IsMuted = baseSettings.IsMuted,
            PlaybackSpeed = baseSettings.PlaybackSpeed,
            HardwareDecoding = HardwareDecoding,
            ResumeLastPosition = ResumeLastPosition,
            AutoLoadSubtitles = AutoLoadSubtitles,
            SubtitleEncoding = SelectedEncoding.Value,
            SubtitleSizePercent = Math.Clamp(SubtitleSizePercent, 50, 200),
            SubtitleDelayMs = Math.Clamp(SubtitleDelayMs, -60000, 60000),
            RepeatMode = baseSettings.RepeatMode,
            IsShuffleEnabled = baseSettings.IsShuffleEnabled,
            AlwaysOnTop = AlwaysOnTop,
            IsPlaylistOpen = baseSettings.IsPlaylistOpen,
            WindowWidth = baseSettings.WindowWidth,
            WindowHeight = baseSettings.WindowHeight,
            SnapshotDirectory = SnapshotDirectory.Trim(),
            CultureName = baseSettings.CultureName
        };
    }

    [RelayCommand]
    private void BrowseSnapshotFolder() => BrowseSnapshotFolderRequested?.Invoke(this, EventArgs.Empty);

    [RelayCommand]
    private void ResetDefaults()
    {
        var defaults = new AppSettings();
        SelectedTheme = ThemeOptions.First(o => o.Value == defaults.Theme);
        SelectedEncoding = EncodingOptions.First(o => o.Value == defaults.SubtitleEncoding);
        HardwareDecoding = defaults.HardwareDecoding;
        ResumeLastPosition = defaults.ResumeLastPosition;
        AutoLoadSubtitles = defaults.AutoLoadSubtitles;
        SubtitleSizePercent = defaults.SubtitleSizePercent;
        SubtitleDelayMs = defaults.SubtitleDelayMs;
        AlwaysOnTop = defaults.AlwaysOnTop;
        SnapshotDirectory = string.Empty;
    }

    [RelayCommand]
    private void Save() => CloseRequested?.Invoke(this, true);

    [RelayCommand]
    private void Cancel() => CloseRequested?.Invoke(this, false);

    partial void OnSubtitleSizePercentChanged(int value) => OnPropertyChanged(nameof(SubtitleSizeDisplay));
    partial void OnSubtitleDelayMsChanged(long value) => OnPropertyChanged(nameof(SubtitleDelayDisplay));
}
