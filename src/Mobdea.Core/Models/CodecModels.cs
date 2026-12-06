namespace Mobdea.Core.Models;

public enum CodecKind
{
    Video,
    Audio,
    Splitter,
    Renderer,
    Subtitle,
    ThumbnailProvider,
    Utility
}

public enum CodecStatus
{
    NotInstalled,
    Installed,
    UpdateAvailable,
    Broken,
    PendingRestart
}

public enum InstallProfileKind
{
    Essential,
    Standard,
    Pro,
    Custom
}

/// <summary>
/// LAV Video hardware decoder modes. Values intentionally match the LAV Video
/// registry contract (HKCU\Software\LAV\Video\HWAccel).
/// </summary>
public enum HardwareDecoder
{
    None = 0,
    NvidiaCuda = 1,
    IntelQuickSync = 2,
    Dxva2Native = 3,
    Dxva2CopyBack = 4,
    D3D11Native = 5,
    D3D11CopyBack = 6
}

[Flags]
public enum VideoCodecMask
{
    None = 0,
    H264 = 1 << 0,
    Hevc = 1 << 1,
    Vp9 = 1 << 2,
    Av1 = 1 << 3,
    Mpeg2 = 1 << 4,
    Vc1 = 1 << 5,
    All = H264 | Hevc | Vp9 | Av1 | Mpeg2 | Vc1
}

public enum GpuVendor
{
    Unknown,
    Nvidia,
    Amd,
    Intel,
    Microsoft
}

/// <summary>
/// A single selectable unit shown in the codec tree.
/// </summary>
public sealed record CodecComponentDefinition(
    string Id,
    string DisplayNameKey,
    string DescriptionKey,
    string Category,
    CodecKind Kind,
    IReadOnlyList<string> PackageIds,
    IReadOnlyList<InstallProfileKind> IncludedIn,
    long EstimatedBytes,
    bool Required = false,
    bool RequiresElevation = true,
    string? LicenseNote = null)
{
    public bool IsIncludedIn(InstallProfileKind profile) =>
        Required || profile == InstallProfileKind.Custom || IncludedIn.Contains(profile);
}

public sealed record CodecCategoryDefinition(
    string Id,
    string DisplayNameKey,
    string Glyph,
    IReadOnlyList<CodecComponentDefinition> Components);

public sealed record InstallProfileDefinition(
    InstallProfileKind Kind,
    string DisplayNameKey,
    string TaglineKey,
    string DescriptionKey,
    IReadOnlyList<string> FeatureKeys,
    bool IsRecommended = false);

public sealed record FileAssociationDefinition(
    string Extension,
    string ProgId,
    string MediaType,
    string DescriptionKey,
    string? ContentType = null);

public sealed record GpuAdapter(
    string Name,
    GpuVendor Vendor,
    string DriverVersion,
    long? DedicatedMemoryBytes,
    IReadOnlyList<HardwareDecoder> SupportedDecoders,
    HardwareDecoder RecommendedDecoder,
    string DetectionSource)
{
    public string VendorDisplay => Vendor switch
    {
        GpuVendor.Nvidia => "NVIDIA",
        GpuVendor.Amd => "AMD",
        GpuVendor.Intel => "Intel",
        GpuVendor.Microsoft => "Microsoft",
        _ => "Unknown"
    };
}

public sealed record GpuReport(
    IReadOnlyList<GpuAdapter> Adapters,
    GpuAdapter? Preferred,
    DateTimeOffset DetectedAt,
    string Summary)
{
    public static GpuReport Empty { get; } = new([], null, DateTimeOffset.MinValue, "No display adapter detected.");
}

public sealed record HardwareOptimizationResult(
    GpuAdapter? Adapter,
    HardwareDecoder Decoder,
    VideoCodecMask CodecMask,
    bool RegistryUpdated,
    string Explanation);
