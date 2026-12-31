using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Kinoteka.Models;

public sealed partial class PlaylistItem : ObservableObject
{
    public string FilePath { get; }
    public string Title { get; }
    public string Extension { get; }
    public bool IsAudioOnly { get; }

    [ObservableProperty]
    private TimeSpan _duration;

    [ObservableProperty]
    private bool _isCurrent;

    [ObservableProperty]
    private int _indexDisplay;

    public PlaylistItem(string filePath, string? customTitle = null, TimeSpan duration = default)
    {
        FilePath = filePath;
        Extension = Path.GetExtension(filePath).ToLowerInvariant();
        Title = string.IsNullOrWhiteSpace(customTitle)
            ? Path.GetFileNameWithoutExtension(filePath)
            : customTitle;
        IsAudioOnly = Services.MediaFormats.IsAudioExtension(Extension);
        _duration = duration;
    }

    public string DurationText => Duration > TimeSpan.Zero
        ? (Duration.TotalHours >= 1 ? Duration.ToString(@"hh\:mm\:ss") : Duration.ToString(@"mm\:ss"))
        : string.Empty;

    partial void OnDurationChanged(TimeSpan value) => OnPropertyChanged(nameof(DurationText));
}
