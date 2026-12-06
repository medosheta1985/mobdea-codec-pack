namespace Mobdea.Core.Models;

/// <summary>
/// Remote codec manifest. The manifest is fetched as raw bytes, optionally
/// signature-verified, and only then deserialized.
/// </summary>
public sealed class CodecManifest
{
    public int SchemaVersion { get; init; } = 1;
    public string Channel { get; init; } = "stable";
    public DateTimeOffset PublishedAt { get; init; }
    public string ManagerMinimumVersion { get; set; } = "1.0.0";
    public string? Notes { get; init; }
    public IReadOnlyList<CodecPackageRelease> Packages { get; set; } = [];
}

public sealed class CodecPackageRelease
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required string Version { get; set; }
    public CodecKind Kind { get; init; }
    public string Vendor { get; init; } = "";
    public string? Homepage { get; init; }
    public string? License { get; init; }
    public string? ReleaseNotesUrl { get; init; }
    public string? Changelog { get; init; }
    public IReadOnlyList<CodecFileRelease> Files { get; set; } = [];
}

public sealed class CodecFileRelease
{
    /// <summary>Path relative to the install root, e.g. Codecs\x64\LAVSplitter.ax.</summary>
    public required string TargetPath { get; set; }
    public required string Url { get; set; }
    public required string Sha256 { get; set; }
    public long SizeBytes { get; set; }
    public string Architecture { get; set; } = "x64";
    public bool Register { get; set; }
    public bool Optional { get; set; }
    public string? DisplayName { get; init; }
}

public sealed class InstalledCodecState
{
    public int SchemaVersion { get; init; } = 1;
    public DateTimeOffset InstalledAt { get; init; }
    public DateTimeOffset UpdatedAt { get; init; }
    public string ManagerVersion { get; set; } = "";
    public Dictionary<string, InstalledPackageState> Packages { get; init; } = new(StringComparer.OrdinalIgnoreCase);
}

public sealed class InstalledPackageState
{
    public required string Id { get; init; }
    public required string Version { get; set; }
    public DateTimeOffset InstalledAt { get; init; }
    public Dictionary<string, InstalledFileState> Files { get; init; } = new(StringComparer.OrdinalIgnoreCase);
}

public sealed class InstalledFileState
{
    public required string Sha256 { get; set; }
    public long SizeBytes { get; set; }
    public bool Registered { get; init; }
    public DateTimeOffset WrittenAt { get; init; }
}



