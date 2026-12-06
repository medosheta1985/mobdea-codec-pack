using Mobdea.Core.Models;

namespace Mobdea.Core.Services;

/// <summary>
/// Static product catalog. Package ids map to releases in codecs_manifest.json.
/// Nothing in this class downloads or executes code.
/// </summary>
public static class CodecCatalog
{
    public static readonly IReadOnlyList<InstallProfileDefinition> Profiles =
    [
        new(InstallProfileKind.Essential,
            "Profile.Essential.Name", "Profile.Essential.Tagline", "Profile.Essential.Description",
            ["Profile.Feature.Playback", "Profile.Feature.Lav", "Profile.Feature.HwAccel", "Profile.Feature.LowFootprint"],
            false),
        new(InstallProfileKind.Standard,
            "Profile.Standard.Name", "Profile.Standard.Tagline", "Profile.Standard.Description",
            ["Profile.Feature.EverythingEssential", "Profile.Feature.MpcRenderer", "Profile.Feature.Thumbnails", "Profile.Feature.Player"],
            true),
        new(InstallProfileKind.Pro,
            "Profile.Pro.Name", "Profile.Pro.Tagline", "Profile.Pro.Description",
            ["Profile.Feature.AllStandard", "Profile.Feature.MadVr", "Profile.Feature.YtDlp", "Profile.Feature.Subtitles", "Profile.Feature.Hdr"],
            false),
        new(InstallProfileKind.Custom,
            "Profile.Custom.Name", "Profile.Custom.Tagline", "Profile.Custom.Description",
            ["Profile.Feature.PickComponents", "Profile.Feature.Advanced", "Profile.Feature.Portable"],
            false)
    ];

    public static readonly IReadOnlyList<CodecCategoryDefinition> Categories =
    [
        new("splitters", "Codec.Category.Splitters", "M3 7h18M3 12h18M3 17h12",
        [
            new("lav-splitter", "Codec.LavSplitter.Name", "Codec.LavSplitter.Description", "splitters",
                CodecKind.Splitter, ["lav-filters"], AllProfiles(), 2_400_000, Required: true,
                LicenseNote: "GPL-2.0 · LAV Filters"),
            new("matroska-splitter", "Codec.MatroskaSplitter.Name", "Codec.MatroskaSplitter.Description", "splitters",
                CodecKind.Splitter, ["lav-filters"], [InstallProfileKind.Pro, InstallProfileKind.Custom], 800_000,
                LicenseNote: "GPL-2.0 · LAV Filters"),
            new("mpeg-splitter", "Codec.MpegSplitter.Name", "Codec.MpegSplitter.Description", "splitters",
                CodecKind.Splitter, ["lav-filters"], [InstallProfileKind.Pro, InstallProfileKind.Custom], 450_000,
                LicenseNote: "GPL-2.0 · LAV Filters")
        ]),
        new("video", "Codec.Category.Video", "M4 5h16v14H4zM9 9l6 3-6 3z",
        [
            new("lav-video", "Codec.LavVideo.Name", "Codec.LavVideo.Description", "video",
                CodecKind.Video, ["lav-filters"], AllProfiles(), 6_800_000, Required: true,
                LicenseNote: "GPL-2.0 · LAV Filters"),
            new("hevc", "Codec.Hevc.Name", "Codec.Hevc.Description", "video",
                CodecKind.Video, ["lav-filters"], AllProfiles(), 0,
                LicenseNote: "Decoded by LAV Video"),
            new("av1", "Codec.Av1.Name", "Codec.Av1.Description", "video",
                CodecKind.Video, ["lav-filters"], AllProfiles(), 0,
                LicenseNote: "Decoded by LAV Video"),
            new("vp9", "Codec.Vp9.Name", "Codec.Vp9.Description", "video",
                CodecKind.Video, ["lav-filters"], AllProfiles(), 0,
                LicenseNote: "Decoded by LAV Video")
        ]),
        new("audio", "Codec.Category.Audio", "M9 18V5l12-2v13M9 9l12-2M6 18a3 3 0 1 0 0 .1",
        [
            new("lav-audio", "Codec.LavAudio.Name", "Codec.LavAudio.Description", "audio",
                CodecKind.Audio, ["lav-filters"], AllProfiles(), 4_200_000, Required: true,
                LicenseNote: "GPL-2.0 · LAV Filters"),
            new("dts", "Codec.Dts.Name", "Codec.Dts.Description", "audio",
                CodecKind.Audio, ["lav-filters"], [InstallProfileKind.Standard, InstallProfileKind.Pro, InstallProfileKind.Custom], 0,
                LicenseNote: "Decoded by LAV Audio"),
            new("flac", "Codec.Flac.Name", "Codec.Flac.Description", "audio",
                CodecKind.Audio, ["lav-filters"], AllProfiles(), 0,
                LicenseNote: "Decoded by LAV Audio"),
            new("atmos", "Codec.Atmos.Name", "Codec.Atmos.Description", "audio",
                CodecKind.Audio, ["lav-filters"], [InstallProfileKind.Pro, InstallProfileKind.Custom], 0,
                LicenseNote: "Bitstream passthrough requires a compatible receiver")
        ]),
        new("renderers", "Codec.Category.Renderers", "M4 4h16v12H4zM8 20h8M12 16v4",
        [
            new("mpc-video-renderer", "Codec.MpcRenderer.Name", "Codec.MpcRenderer.Description", "renderers",
                CodecKind.Renderer, ["mpc-video-renderer"], [InstallProfileKind.Standard, InstallProfileKind.Pro, InstallProfileKind.Custom], 1_900_000,
                LicenseNote: "GPL-3.0 · MPC Video Renderer"),
            new("madvr", "Codec.MadVr.Name", "Codec.MadVr.Description", "renderers",
                CodecKind.Renderer, ["madvr"], [InstallProfileKind.Pro, InstallProfileKind.Custom], 38_000_000,
                LicenseNote: "Freeware · madVR (downloaded from upstream, not redistributed)")
        ]),
        new("subtitles", "Codec.Category.Subtitles", "M4 6h16v12H4zM7 10h4M7 14h10",
        [
            new("xy-subfilter", "Codec.XySubFilter.Name", "Codec.XySubFilter.Description", "subtitles",
                CodecKind.Subtitle, ["xy-subfilter"], [InstallProfileKind.Pro, InstallProfileKind.Custom], 1_100_000,
                LicenseNote: "GPL-3.0 · xy-VSFilter"),
            new("subtitle-engine", "Codec.SubtitleEngine.Name", "Codec.SubtitleEngine.Description", "subtitles",
                CodecKind.Subtitle, ["libmpv"], [InstallProfileKind.Standard, InstallProfileKind.Pro, InstallProfileKind.Custom], 0,
                LicenseNote: "libmpv built-in ASS/SSA renderer")
        ]),
        new("extras", "Codec.Category.Extras", "M12 2l2.4 6.6H21l-5.3 4 2 6.4-5.7-4.1-5.7 4.1 2-6.4L3 8.6h6.6z",
        [
            new("media-info", "Codec.MediaInfo.Name", "Codec.MediaInfo.Description", "extras",
                CodecKind.Utility, ["mediainfo"], AllProfiles(), 6_500_000,
                RequiresElevation: false, LicenseNote: "BSD-2-Clause · MediaInfo"),
            new("icaros", "Codec.Icaros.Name", "Codec.Icaros.Description", "extras",
                CodecKind.ThumbnailProvider, ["icaros"], [InstallProfileKind.Standard, InstallProfileKind.Pro, InstallProfileKind.Custom], 5_100_000,
                LicenseNote: "Freeware · Icaros (property handler)"),
            new("mpv-engine", "Codec.MpvEngine.Name", "Codec.MpvEngine.Description", "extras",
                CodecKind.Utility, ["libmpv"], [InstallProfileKind.Standard, InstallProfileKind.Pro, InstallProfileKind.Custom], 31_000_000,
                RequiresElevation: false, LicenseNote: "LGPL-2.1+ · mpv/libmpv"),
            new("yt-dlp", "Codec.YtDlp.Name", "Codec.YtDlp.Description", "extras",
                CodecKind.Utility, ["yt-dlp"], [InstallProfileKind.Pro, InstallProfileKind.Custom], 18_000_000,
                RequiresElevation: false, LicenseNote: "Unlicense · yt-dlp")
        ])
    ];

    public static readonly IReadOnlyList<CodecComponentDefinition> AllComponents =
        Categories.SelectMany(c => c.Components).ToArray();

    public static readonly IReadOnlyList<string> StandardComponentIds =
        AllComponents.Where(c => c.IsIncludedIn(InstallProfileKind.Standard)).Select(c => c.Id).ToArray();

    public static readonly IReadOnlyList<string> ProComponentIds =
        AllComponents.Where(c => c.IsIncludedIn(InstallProfileKind.Pro)).Select(c => c.Id).ToArray();

    public static IReadOnlyList<string> GetComponentsFor(InstallProfileKind profile) =>
        profile == InstallProfileKind.Custom
            ? AllComponents.Select(c => c.Id).ToArray()
            : AllComponents.Where(c => c.IsIncludedIn(profile)).Select(c => c.Id).ToArray();

    public static CodecComponentDefinition? FindComponent(string id) =>
        AllComponents.FirstOrDefault(c => string.Equals(c.Id, id, StringComparison.OrdinalIgnoreCase));

    public static InstallProfileDefinition GetProfile(InstallProfileKind kind) =>
        Profiles.First(p => p.Kind == kind);

    public static string[] GetPackageIds(IEnumerable<string> componentIds) =>
        componentIds
            .Select(FindComponent)
            .Where(c => c is not null)
            .SelectMany(c => c!.PackageIds)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

    private static InstallProfileKind[] AllProfiles() =>
        [InstallProfileKind.Essential, InstallProfileKind.Standard, InstallProfileKind.Pro, InstallProfileKind.Custom];
}
