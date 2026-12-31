using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using Kinoteka.Models;

namespace Kinoteka.Services;

public interface IPlaylistService
{
    Task<IReadOnlyList<PlaylistItem>> ScanPathsAsync(IEnumerable<string> paths, CancellationToken ct = default);
    Task<IReadOnlyList<PlaylistItem>> LoadM3uAsync(string m3uPath, CancellationToken ct = default);
    Task SaveM3uAsync(string m3uPath, IEnumerable<PlaylistItem> items, CancellationToken ct = default);
}

public sealed class PlaylistService : IPlaylistService
{
    private static readonly Regex NaturalSplitRegex = new(@"(\d+)", RegexOptions.Compiled);

    public Task<IReadOnlyList<PlaylistItem>> ScanPathsAsync(IEnumerable<string> paths, CancellationToken ct = default)
    {
        return Task.Run<IReadOnlyList<PlaylistItem>>(() =>
        {
            var discovered = new List<PlaylistItem>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var rawPath in paths)
            {
                ct.ThrowIfCancellationRequested();
                if (string.IsNullOrWhiteSpace(rawPath))
                    continue;

                if (Directory.Exists(rawPath))
                {
                    try
                    {
                        var files = Directory.EnumerateFiles(rawPath, "*.*", SearchOption.AllDirectories)
                            .Where(MediaFormats.IsSupportedMedia)
                            .OrderBy(f => f, NaturalStringComparer.Instance);

                        foreach (var file in files)
                        {
                            ct.ThrowIfCancellationRequested();
                            if (seen.Add(file))
                                discovered.Add(new PlaylistItem(file));
                        }
                    }
                    catch
                    {
                        // Skip inaccessible subdirectories without crashing.
                    }
                }
                else if (File.Exists(rawPath))
                {
                    if (MediaFormats.IsPlaylistFile(rawPath))
                    {
                        var m3uItems = LoadM3uCore(rawPath);
                        foreach (var item in m3uItems)
                        {
                            if (seen.Add(item.FilePath))
                                discovered.Add(item);
                        }
                    }
                    else if (MediaFormats.IsSupportedMedia(rawPath) && seen.Add(rawPath))
                    {
                        discovered.Add(new PlaylistItem(rawPath));
                    }
                }
            }

            return discovered;
        }, ct);
    }

    public Task<IReadOnlyList<PlaylistItem>> LoadM3uAsync(string m3uPath, CancellationToken ct = default)
    {
        return Task.Run<IReadOnlyList<PlaylistItem>>(() => LoadM3uCore(m3uPath), ct);
    }

    public async Task SaveM3uAsync(string m3uPath, IEnumerable<PlaylistItem> items, CancellationToken ct = default)
    {
        var sb = new StringBuilder();
        sb.AppendLine("#EXTM3U");

        foreach (var item in items)
        {
            ct.ThrowIfCancellationRequested();
            var seconds = item.Duration > TimeSpan.Zero ? (int)Math.Round(item.Duration.TotalSeconds) : -1;
            sb.AppendLine($"#EXTINF:{seconds},{item.Title}");
            sb.AppendLine(item.FilePath);
        }

        await File.WriteAllTextAsync(m3uPath, sb.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true), ct)
            .ConfigureAwait(false);
    }

    private static List<PlaylistItem> LoadM3uCore(string m3uPath)
    {
        var results = new List<PlaylistItem>();
        if (!File.Exists(m3uPath))
            return results;

        var baseDir = Path.GetDirectoryName(m3uPath) ?? string.Empty;
        string? pendingTitle = null;
        TimeSpan pendingDuration = TimeSpan.Zero;

        foreach (var rawLine in File.ReadLines(m3uPath, Encoding.UTF8))
        {
            var line = rawLine.Trim();
            if (string.IsNullOrEmpty(line))
                continue;

            if (line.StartsWith("#EXTINF:", StringComparison.OrdinalIgnoreCase))
            {
                var payload = line[8..];
                var commaIdx = payload.IndexOf(',');
                if (commaIdx >= 0)
                {
                    if (int.TryParse(payload[..commaIdx].Trim(), out var secs) && secs > 0)
                        pendingDuration = TimeSpan.FromSeconds(secs);
                    pendingTitle = payload[(commaIdx + 1)..].Trim();
                }
                continue;
            }

            if (line.StartsWith('#'))
                continue;

            var resolved = Path.IsPathRooted(line) ? line : Path.GetFullPath(Path.Combine(baseDir, line));
            if (File.Exists(resolved) && MediaFormats.IsSupportedMedia(resolved))
            {
                results.Add(new PlaylistItem(resolved, pendingTitle, pendingDuration));
            }

            pendingTitle = null;
            pendingDuration = TimeSpan.Zero;
        }

        return results;
    }

    private sealed class NaturalStringComparer : IComparer<string>
    {
        public static NaturalStringComparer Instance { get; } = new();

        public int Compare(string? x, string? y)
        {
            if (ReferenceEquals(x, y)) return 0;
            if (x is null) return -1;
            if (y is null) return 1;

            var px = NaturalSplitRegex.Split(x);
            var py = NaturalSplitRegex.Split(y);
            var len = Math.Min(px.Length, py.Length);

            for (var i = 0; i < len; i++)
            {
                if (long.TryParse(px[i], out var nx) && long.TryParse(py[i], out var ny))
                {
                    var cmp = nx.CompareTo(ny);
                    if (cmp != 0) return cmp;
                }
                else
                {
                    var cmp = string.Compare(px[i], py[i], StringComparison.OrdinalIgnoreCase);
                    if (cmp != 0) return cmp;
                }
            }

            return px.Length.CompareTo(py.Length);
        }
    }
}
