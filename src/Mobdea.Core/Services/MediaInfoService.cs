using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.Json;
using Mobdea.Core.Infrastructure;
using Mobdea.Core.Models;

namespace Mobdea.Core.Services;

/// <summary>
/// Reads deep track metadata. Prefers the MediaInfo CLI for reliable Unicode
/// paths and falls back to the MediaInfo native DLL when available. If neither
/// engine is installed the result is an explicit error, never fabricated data.
/// </summary>
public sealed class MediaInfoService
{
    private readonly AppPaths _paths;
    private readonly Log _log;

    public MediaInfoService(AppPaths paths, Log log)
    {
        _paths = paths;
        _log = log;
    }

    public string? CliPath
    {
        get
        {
            var local = Path.Combine(_paths.InstallRoot, "MediaInfo", "MediaInfo.exe");
            if (File.Exists(local)) return local;
            return null;
        }
    }

    public string? DllPath => File.Exists(_paths.MediaInfoLibrary) ? _paths.MediaInfoLibrary : null;
    public bool IsAvailable => CliPath is not null || DllPath is not null;

    public async Task<MediaInspection> InspectAsync(string filePath, CancellationToken cancellationToken = default)
    {
        if (!File.Exists(filePath))
        {
            return new MediaInspection { FilePath = filePath, Error = "File not found." };
        }

        try
        {
            string? json = null;
            if (CliPath is not null)
            {
                json = await ReadWithCliAsync(filePath, cancellationToken).ConfigureAwait(false);
            }
            else if (DllPath is not null)
            {
                json = ReadWithDll(filePath);
            }
            else
            {
                return new MediaInspection
                {
                    FilePath = filePath,
                    FileSizeBytes = new FileInfo(filePath).Length,
                    Error = "MediaInfo engine is not installed. Enable the MediaInfo component to inspect tracks."
                };
            }

            if (string.IsNullOrWhiteSpace(json))
            {
                return new MediaInspection { FilePath = filePath, Error = "MediaInfo returned no metadata." };
            }

            return Parse(filePath, json);
        }
        catch (Exception ex)
        {
            _log.Error("MediaInfo", ex);
            return new MediaInspection { FilePath = filePath, Error = ex.Message };
        }
    }

    private async Task<string?> ReadWithCliAsync(string filePath, CancellationToken cancellationToken)
    {
        var result = await ProcessRunner.RunAsync(
            CliPath!,
            ["--Output=JSON", "--Language=raw", "--", filePath],
            TimeSpan.FromSeconds(45),
            cancellationToken: cancellationToken).ConfigureAwait(false);

        return result.Success ? result.StandardOutput : null;
    }

    private string? ReadWithDll(string filePath)
    {
        var handle = IntPtr.Zero;
        try
        {
            NativeLibrary.Load(DllPath!);
            handle = MediaInfoNative.MediaInfo_New();
            if (handle == IntPtr.Zero) return null;

            MediaInfoNative.MediaInfo_Option(handle, "Output", "JSON");
            MediaInfoNative.MediaInfo_Option(handle, "Language", "raw");
            if (MediaInfoNative.MediaInfo_Open(handle, filePath) == 0)
            {
                return null;
            }

            var info = MediaInfoNative.MediaInfo_Inform(handle, 0);
            return info == IntPtr.Zero ? null : Marshal.PtrToStringUni(info);
        }
        finally
        {
            if (handle != IntPtr.Zero)
            {
                try
                {
                    MediaInfoNative.MediaInfo_Close(handle);
                    MediaInfoNative.MediaInfo_Delete(handle);
                }
                catch { }
            }
        }
    }

    internal static MediaInspection Parse(string filePath, string json)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        var media = root.TryGetProperty("media", out var m) ? m : root;

        var tracks = new List<JsonElement>();
        if (media.TryGetProperty("track", out var trackElement) && trackElement.ValueKind == JsonValueKind.Array)
        {
            tracks.AddRange(trackElement.EnumerateArray());
        }

        var general = tracks.FirstOrDefault(t => Str(t, "@type") == "General");
        var video = tracks.FirstOrDefault(t => Str(t, "@type") == "Video");
        var audio = tracks.FirstOrDefault(t => Str(t, "@type") == "Audio");
        var textTracks = tracks.Where(t => Str(t, "@type") == "Text" || Str(t, "@type") == "Subtitle").ToArray();

        var duration = ParseDuration(Str(general, "Duration") ?? Str(video, "Duration"));
        var hdr = FirstNonEmpty(
            Str(video, "HDR_Format_Compatibility"),
            Str(video, "HDR_Format_Profile"),
            Str(video, "HDR_Format"),
            Str(video, "transfer_characteristics"));

        var width = ParseInt(Str(video, "Width"));
        var height = ParseInt(Str(video, "Height"));

        var inspection = new MediaInspection
        {
            FilePath = filePath,
            Container = FirstNonEmpty(Str(general, "Format"), Str(general, "Format/String")) ?? "Unknown",
            VideoCodec = FirstNonEmpty(Str(video, "Format"), Str(video, "CodecID")) ?? "—",
            VideoProfile = FirstNonEmpty(Str(video, "Format_Profile"), Str(video, "Format_Level"), "—")!,
            Width = width,
            Height = height,
            FrameRate = ParseDouble(Str(video, "FrameRate")),
            VideoBitrate = ParseLong(Str(video, "BitRate")),
            DynamicRange = IsHdrValue(hdr) ? "HDR" : "SDR",
            ColorPrimaries = FirstNonEmpty(Str(video, "colour_primaries"), Str(video, "ColorSpace"), "—")!,
            ColorTransfer = FirstNonEmpty(Str(video, "transfer_characteristics"), "—")!,
            HdrMetadata = hdr ?? "—",
            AudioCodec = FirstNonEmpty(Str(audio, "Format"), Str(audio, "CodecID")) ?? "—",
            AudioProfile = FirstNonEmpty(Str(audio, "Format_Profile"), Str(audio, "Format_AdditionalFeatures"), "—")!,
            AudioChannels = ParseChannels(Str(audio, "Channels")),
            AudioBitrate = ParseLong(Str(audio, "BitRate")),
            AudioLanguages = JoinLanguages(tracks.Where(t => Str(t, "@type") == "Audio")),
            SubtitleLanguages = textTracks.Length == 0 ? "—" : JoinLanguages(textTracks),
            Duration = duration,
            FileSizeBytes = ParseLong(Str(general, "FileSize")) is var fs && fs > 0
                ? fs
                : File.Exists(filePath) ? new FileInfo(filePath).Length : 0,
            TrackCount = tracks.Count,
            RawJson = json
        };

        return inspection;
    }

    private static string JoinLanguages(IEnumerable<JsonElement> tracks) =>
        string.Join(", ", tracks
            .Select(t => Str(t, "Language"))
            .Where(v => !string.IsNullOrWhiteSpace(v) && v != "en")
            .Select(v => v!.ToUpperInvariant())
            .Distinct()
            .DefaultIfEmpty("UND")
            .Take(6));

    private static bool IsHdrValue(string? value) =>
        !string.IsNullOrWhiteSpace(value) &&
        (value.Contains("HDR", StringComparison.OrdinalIgnoreCase) ||
         value.Contains("PQ", StringComparison.OrdinalIgnoreCase) ||
         value.Contains("HLG", StringComparison.OrdinalIgnoreCase) ||
         value.Contains("2084", StringComparison.OrdinalIgnoreCase) ||
         value.Contains("2086", StringComparison.OrdinalIgnoreCase));

    private static string? Str(JsonElement element, string property) =>
        element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static int ParseInt(string? value) =>
        int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var result) ? result : 0;

    private static long ParseLong(string? value) =>
        long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var result) ? result : 0;

    private static double ParseDouble(string? value) =>
        double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var result) ? result : 0;

    private static int ParseChannels(string? value) =>
        int.TryParse(value?.Split('/')[0].Trim(), out var result) ? result : 0;

    private static TimeSpan ParseDuration(string? seconds) =>
        double.TryParse(seconds, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) && value > 0
            ? TimeSpan.FromSeconds(value)
            : TimeSpan.Zero;

    private static string? FirstNonEmpty(params string?[] values) =>
        values.FirstOrDefault(v => !string.IsNullOrWhiteSpace(v) && v != "0");

    private static class MediaInfoNative
    {
        private const string Library = "MediaInfo.dll";

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
        internal static extern IntPtr MediaInfo_New();

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
        internal static extern int MediaInfo_Open(IntPtr handle, [MarshalAs(UnmanagedType.LPWStr)] string fileName);

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
        internal static extern IntPtr MediaInfo_Option(IntPtr handle, [MarshalAs(UnmanagedType.LPWStr)] string option,
            [MarshalAs(UnmanagedType.LPWStr)] string value);

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
        internal static extern IntPtr MediaInfo_Inform(IntPtr handle, int reserved);

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
        internal static extern void MediaInfo_Close(IntPtr handle);

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
        internal static extern void MediaInfo_Delete(IntPtr handle);
    }
}
