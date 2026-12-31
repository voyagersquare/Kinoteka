namespace Kinoteka.Models;

public sealed class AppSettings
{
    public AppTheme Theme { get; set; } = AppTheme.Light;
    public int Volume { get; set; } = 80;
    public bool IsMuted { get; set; }
    public float PlaybackSpeed { get; set; } = 1.0f;
    public bool HardwareDecoding { get; set; } = true;
    public bool ResumeLastPosition { get; set; } = true;
    public bool AutoLoadSubtitles { get; set; } = true;
    public SubtitleEncodingOption SubtitleEncoding { get; set; } = SubtitleEncodingOption.Auto;
    /// <summary>
    /// Relative subtitle font size percentage (50 to 200, default 100).
    /// Mapped to LibVLC freetype-rel-fontsize.
    /// </summary>
    public int SubtitleSizePercent { get; set; } = 100;
    public long SubtitleDelayMs { get; set; }
    public RepeatMode RepeatMode { get; set; } = RepeatMode.Off;
    public bool IsShuffleEnabled { get; set; }
    public bool AlwaysOnTop { get; set; }
    public bool IsPlaylistOpen { get; set; }
    public double WindowWidth { get; set; } = 1180;
    public double WindowHeight { get; set; } = 780;
    public string SnapshotDirectory { get; set; } = string.Empty;
    public string CultureName { get; set; } = "hr";
}
