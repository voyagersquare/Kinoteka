using System.IO;
using System.Security.Cryptography;
using System.Text;
using Kinoteka.Models;

namespace Kinoteka.Services;

public interface ISubtitleService : IDisposable
{
    Task<string?> FindMatchingSubtitleAsync(string mediaFilePath);
    Task<string> PrepareUtf8SubtitleFileAsync(string subtitleFilePath, SubtitleEncodingOption encodingOption);
}

/// <summary>
/// Handles auto-discovery of SRT/ASS/VTT sidecar subtitles and guarantees clean
/// Croatian diacritics (č, ć, ž, š, đ) by converting Windows-1250 or UTF-8 inputs
/// into normalized UTF-8 files for LibVLC.
/// </summary>
public sealed class SubtitleService : ISubtitleService
{
    private static readonly string[] PreferredExtensions = [".srt", ".ass", ".vtt"];
    private static readonly string[] CroatianSuffixes = ["", ".hr", ".hrv", ".cro", ".hr-HR"];
    private readonly string _tempDir;

    static SubtitleService()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
    }

    public SubtitleService()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "Kinoteka", "Subtitles");
        Directory.CreateDirectory(_tempDir);
    }

    public Task<string?> FindMatchingSubtitleAsync(string mediaFilePath)
    {
        return Task.Run<string?>(() =>
        {
            if (string.IsNullOrWhiteSpace(mediaFilePath) || !File.Exists(mediaFilePath))
                return null;

            var dir = Path.GetDirectoryName(mediaFilePath);
            var baseName = Path.GetFileNameWithoutExtension(mediaFilePath);
            if (string.IsNullOrWhiteSpace(dir) || string.IsNullOrWhiteSpace(baseName))
                return null;

            // Priority 1: Exact same filename (and common Croatian language suffixes)
            foreach (var suffix in CroatianSuffixes)
            {
                foreach (var ext in PreferredExtensions)
                {
                    var candidate = Path.Combine(dir, baseName + suffix + ext);
                    if (File.Exists(candidate))
                        return candidate;
                }
            }

            // Priority 2: Case-insensitive match inside same directory
            try
            {
                foreach (var file in Directory.EnumerateFiles(dir))
                {
                    var ext = Path.GetExtension(file);
                    if (!MediaFormats.SubtitleExtensions.Contains(ext))
                        continue;

                    var fileBase = Path.GetFileNameWithoutExtension(file);
                    if (string.Equals(fileBase, baseName, StringComparison.OrdinalIgnoreCase))
                        return file;
                }
            }
            catch
            {
                // Ignore enumeration issues.
            }

            return null;
        });
    }

    public async Task<string> PrepareUtf8SubtitleFileAsync(string subtitleFilePath, SubtitleEncodingOption encodingOption)
    {
        if (!File.Exists(subtitleFilePath))
            throw new FileNotFoundException("Datoteka titla nije pronađena.", subtitleFilePath);

        var bytes = await File.ReadAllBytesAsync(subtitleFilePath).ConfigureAwait(false);
        var decodedText = DecodeSubtitleBytes(bytes, encodingOption);

        Directory.CreateDirectory(_tempDir);
        var ext = Path.GetExtension(subtitleFilePath).ToLowerInvariant();
        if (!MediaFormats.SubtitleExtensions.Contains(ext))
            ext = ".srt";

        var hashBytes = SHA256.HashData(Encoding.UTF8.GetBytes($"{subtitleFilePath}|{encodingOption}|{bytes.Length}"));
        var hashHex = Convert.ToHexString(hashBytes)[..16];
        var outPath = Path.Combine(_tempDir, $"sub_{hashHex}{ext}");

        // Write UTF-8 with BOM so LibVLC always identifies UTF-8 with 100% accuracy
        await File.WriteAllTextAsync(outPath, decodedText, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true))
            .ConfigureAwait(false);
        return outPath;
    }

    public static string DecodeSubtitleBytes(byte[] bytes, SubtitleEncodingOption option)
    {
        if (bytes.Length == 0)
            return string.Empty;

        // Check explicit Unicode BOMs first
        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
            return Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
        if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
            return Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2);
        if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
            return Encoding.BigEndianUnicode.GetString(bytes, 2, bytes.Length - 2);

        if (option == SubtitleEncodingOption.Windows1250)
            return Encoding.GetEncoding(1250).GetString(bytes);

        if (option == SubtitleEncodingOption.Utf8)
            return Encoding.UTF8.GetString(bytes);

        // Auto detection: try strict UTF-8 validation first; if any invalid byte sequence exists,
        // fall back to Windows-1250 (Croatian / Central European ANSI).
        var strictUtf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
        try
        {
            return strictUtf8.GetString(bytes);
        }
        catch (DecoderFallbackException)
        {
            return Encoding.GetEncoding(1250).GetString(bytes);
        }
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempDir))
                Directory.Delete(_tempDir, recursive: true);
        }
        catch
        {
            // Ignore locked temp files on exit.
        }
    }
}
