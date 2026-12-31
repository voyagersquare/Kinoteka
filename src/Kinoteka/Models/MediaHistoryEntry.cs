namespace Kinoteka.Models;

public sealed class MediaHistoryEntry
{
    public string FilePath { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public long LastPositionMs { get; set; }
    public long DurationMs { get; set; }
    public DateTime LastPlayedUtc { get; set; } = DateTime.UtcNow;

    public bool HasResumablePosition =>
        LastPositionMs > 3000 &&
        (DurationMs <= 0 || (double)LastPositionMs / DurationMs < 0.95);
}
