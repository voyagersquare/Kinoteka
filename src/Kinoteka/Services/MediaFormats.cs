using System.IO;

namespace Kinoteka.Services;

public static class MediaFormats
{
    public static readonly HashSet<string> VideoExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".mp4", ".mkv", ".avi", ".mov", ".wmv", ".webm", ".flv"
    };

    public static readonly HashSet<string> AudioExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".mp3", ".wav", ".flac"
    };

    public static readonly HashSet<string> AllMediaExtensions = new(
        VideoExtensions.Concat(AudioExtensions),
        StringComparer.OrdinalIgnoreCase);

    public static readonly HashSet<string> SubtitleExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".srt", ".ass", ".vtt"
    };

    public static readonly HashSet<string> PlaylistExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".m3u", ".m3u8"
    };

    public static bool IsSupportedMedia(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath))
            return false;
        var ext = Path.GetExtension(filePath);
        return AllMediaExtensions.Contains(ext);
    }

    public static bool IsAudioExtension(string extension) => AudioExtensions.Contains(extension);
    public static bool IsVideoExtension(string extension) => VideoExtensions.Contains(extension);
    public static bool IsSubtitleFile(string filePath) => SubtitleExtensions.Contains(Path.GetExtension(filePath));
    public static bool IsPlaylistFile(string filePath) => PlaylistExtensions.Contains(Path.GetExtension(filePath));
}
