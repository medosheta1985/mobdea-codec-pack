namespace Mobdea.Core.Models;

public sealed class MediaInspection
{
    public string FilePath { get; init; } = "";
    public string FileName => Path.GetFileName(FilePath);
    public string Container { get; init; } = "Unknown";
    public string VideoCodec { get; init; } = "—";
    public string VideoProfile { get; init; } = "—";
    public int Width { get; init; }
    public int Height { get; init; }
    public double FrameRate { get; init; }
    public long VideoBitrate { get; init; }
    public string DynamicRange { get; init; } = "SDR";
    public string ColorPrimaries { get; init; } = "—";
    public string ColorTransfer { get; init; } = "—";
    public string HdrMetadata { get; init; } = "—";
    public string AudioCodec { get; init; } = "—";
    public string AudioProfile { get; init; } = "—";
    public int AudioChannels { get; init; }
    public long AudioBitrate { get; init; }
    public string AudioLanguages { get; init; } = "—";
    public string SubtitleLanguages { get; init; } = "—";
    public TimeSpan Duration { get; init; }
    public long FileSizeBytes { get; init; }
    public int TrackCount { get; init; }
    public string? RawJson { get; init; }
    public string? Error { get; init; }

    public string Resolution => Width > 0 && Height > 0 ? $"{Width} × {Height}" : "—";
    public string DurationDisplay => Duration > TimeSpan.Zero ? Duration.ToString(@"h\:mm\:ss") : "—";
    public string VideoBitrateDisplay => VideoBitrate > 0 ? $"{VideoBitrate / 1000d:0.0} Mb/s" : "—";
    public string AudioBitrateDisplay => AudioBitrate > 0 ? $"{AudioBitrate / 1000d:0} kb/s" : "—";
    public string FileSizeDisplay => GpuDisplayFormat.Bytes(FileSizeBytes);
    public bool IsHdr => DynamicRange.Contains("HDR", StringComparison.OrdinalIgnoreCase) ||
                          HdrMetadata.Contains("HDR", StringComparison.OrdinalIgnoreCase) ||
                          HdrMetadata.Contains("PQ", StringComparison.OrdinalIgnoreCase) ||
                          HdrMetadata.Contains("HLG", StringComparison.OrdinalIgnoreCase);
}

internal static class GpuDisplayFormat
{
    public static string Bytes(long bytes)
    {
        if (bytes <= 0) return "—";
        string[] units = ["B", "KB", "MB", "GB", "TB"];
        double value = bytes;
        var unit = 0;
        while (value >= 1024 && unit < units.Length - 1)
        {
            value /= 1024;
            unit++;
        }
        return $"{value:0.##} {units[unit]}";
    }
}
