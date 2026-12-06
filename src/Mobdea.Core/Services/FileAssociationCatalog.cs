using Mobdea.Core.Models;

namespace Mobdea.Core.Services;

public static class FileAssociationCatalog
{
    public const string ProgId = "Mobdea.Player";
    public const string AppUserModelId = "Mobdea.CodecPack.Player";

    public static readonly IReadOnlyList<FileAssociationDefinition> All =
    [
        new(".mkv", ProgId, "video", "Format.Mkv", "video/x-matroska"),
        new(".mp4", ProgId, "video", "Format.Mp4", "video/mp4"),
        new(".m4v", ProgId, "video", "Format.M4v", "video/x-m4v"),
        new(".mov", ProgId, "video", "Format.Mov", "video/quicktime"),
        new(".avi", ProgId, "video", "Format.Avi", "video/x-msvideo"),
        new(".wmv", ProgId, "video", "Format.Wmv", "video/x-ms-wmv"),
        new(".webm", ProgId, "video", "Format.Webm", "video/webm"),
        new(".flv", ProgId, "video", "Format.Flv", "video/x-flv"),
        new(".ts", ProgId, "video", "Format.Ts", "video/mp2t"),
        new(".m2ts", ProgId, "video", "Format.M2ts", "video/mp2t"),
        new(".mpg", ProgId, "video", "Format.Mpeg", "video/mpeg"),
        new(".mpeg", ProgId, "video", "Format.Mpeg", "video/mpeg"),
        new(".ogv", ProgId, "video", "Format.Ogv", "video/ogg"),
        new(".mp3", ProgId, "audio", "Format.Mp3", "audio/mpeg"),
        new(".flac", ProgId, "audio", "Format.Flac", "audio/flac"),
        new(".aac", ProgId, "audio", "Format.Aac", "audio/aac"),
        new(".m4a", ProgId, "audio", "Format.M4a", "audio/mp4"),
        new(".opus", ProgId, "audio", "Format.Opus", "audio/opus"),
        new(".ogg", ProgId, "audio", "Format.Ogg", "audio/ogg"),
        new(".wav", ProgId, "audio", "Format.Wav", "audio/wav"),
        new(".wma", ProgId, "audio", "Format.Wma", "audio/x-ms-wma"),
        new(".dts", ProgId, "audio", "Format.Dts", "audio/vnd.dts"),
        new(".ac3", ProgId, "audio", "Format.Ac3", "audio/ac3")
    ];

    public static IReadOnlyList<FileAssociationDefinition> Video =>
        All.Where(a => a.MediaType == "video").ToArray();

    public static IReadOnlyList<FileAssociationDefinition> Audio =>
        All.Where(a => a.MediaType == "audio").ToArray();
}
