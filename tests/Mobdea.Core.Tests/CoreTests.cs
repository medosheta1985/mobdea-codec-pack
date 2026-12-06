using Mobdea.Core.Infrastructure;
using Mobdea.Core.Models;
using Mobdea.Core.Services;
using Xunit;

namespace Mobdea.Core.Tests;

public sealed class VersionTests
{
    [Theory]
    [InlineData("0.79.2", "0.79.1", true)]
    [InlineData("1.0", "1.0.0", false)]
    [InlineData("2.0.0-beta", "1.9.9", true)]
    [InlineData("1.0.0", "1.0.0-beta", true)]
    public void Compares_semantic_versions(string candidate, string current, bool newer)
    {
        Assert.Equal(newer, SemVersion.IsNewer(candidate, current));
    }

    [Fact]
    public void Parses_prefixed_release_text()
    {
        Assert.True(SemVersion.TryParse("v0.79.2-14-gabc", out var version));
        Assert.Equal(0, version.Major);
        Assert.Equal(79, version.Minor);
        Assert.Equal(2, version.Patch);
    }
}

public sealed class SafePathTests
{
    [Theory]
    [InlineData("Codecs\\x64\\LAVVideo.ax")]
    [InlineData("Player/libmpv-2.dll")]
    public void Accepts_relative_paths_under_root(string relative)
    {
        var path = SafePath.CombineUnderRoot(@"C:\Mobdea", relative);
        Assert.StartsWith(@"C:\Mobdea\", path, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("..\\Windows\\System32\\evil.dll")]
    [InlineData("Codecs\\..\\..\\evil.dll")]
    [InlineData("C:\\Windows\\System32\\evil.dll")]
    [InlineData("\\\\server\\share\\evil.dll")]
    public void Rejects_escapes_and_absolute_paths(string relative)
    {
        Assert.ThrowsAny<ArgumentException>(() => SafePath.CombineUnderRoot(@"C:\Mobdea", relative));
    }
}

public sealed class ManifestTests
{
    private const string Hash = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";

    private static CodecManifest CreateValid() => new()
    {
        SchemaVersion = 1,
        Channel = "stable",
        ManagerMinimumVersion = "1.0.0",
        PublishedAt = DateTimeOffset.UtcNow,
        Packages =
        [
            new CodecPackageRelease
            {
                Id = "lav-filters",
                Name = "LAV Filters",
                Version = "0.79.2",
                Kind = CodecKind.Splitter,
                Files =
                [
                    new CodecFileRelease
                    {
                        TargetPath = "Codecs\\x64\\LAVVideo.ax",
                        Url = "https://example.test/LAVVideo.ax",
                        Sha256 = Hash,
                        SizeBytes = 1024,
                        Register = true
                    }
                ]
            }
        ]
    };

    [Fact]
    public void Accepts_a_valid_manifest()
    {
        CodecManifestService.Validate(CreateValid());
    }

    [Fact]
    public void Rejects_http_download_urls()
    {
        var manifest = CreateValid();
        manifest.Packages[0].Files[0].Url = "http://example.test/LAVVideo.ax";
        Assert.Throws<ManifestValidationException>(() => CodecManifestService.Validate(manifest));
    }

    [Fact]
    public void Rejects_duplicate_target_paths()
    {
        var manifest = CreateValid();
        manifest.Packages[0].Files = [manifest.Packages[0].Files[0], manifest.Packages[0].Files[0]];
        Assert.Throws<ManifestValidationException>(() => CodecManifestService.Validate(manifest));
    }

    [Fact]
    public void Rejects_registering_a_non_filter_extension()
    {
        var manifest = CreateValid();
        manifest.Packages[0].Files[0].TargetPath = "Codecs\\x64\\evil.exe";
        manifest.Packages[0].Files[0].Register = true;
        Assert.Throws<ManifestValidationException>(() => CodecManifestService.Validate(manifest));
    }

    [Fact]
    public void Rejects_path_traversal()
    {
        var manifest = CreateValid();
        manifest.Packages[0].Files[0].TargetPath = "..\\..\\evil.dll";
        Assert.Throws<ManifestValidationException>(() => CodecManifestService.Validate(manifest));
    }

    [Fact]
    public void Requires_a_newer_manager_when_declared()
    {
        var manifest = CreateValid();
        manifest.ManagerMinimumVersion = "99.0.0";
        Assert.Throws<ManifestValidationException>(() => CodecManifestService.Validate(manifest));
    }
}

public sealed class CatalogTests
{
    [Fact]
    public void Every_profile_contains_the_required_lav_core()
    {
        foreach (var profile in Enum.GetValues<InstallProfileKind>())
        {
            var components = CodecCatalog.GetComponentsFor(profile).ToHashSet();
            Assert.Contains("lav-splitter", components);
            Assert.Contains("lav-video", components);
            Assert.Contains("lav-audio", components);
        }
    }

    [Fact]
    public void Package_ids_are_deduplicated()
    {
        var ids = CodecCatalog.GetPackageIds(["lav-video", "lav-audio", "lav-splitter"]);
        Assert.Single(ids);
        Assert.Equal("lav-filters", ids[0]);
    }
}

public sealed class MediaInfoParseTests
{
    private const string Sample = """
    {
      "media": {
        "@ref": "sample.mkv",
        "track": [
          { "@type": "General", "Format": "Matroska", "Duration": "120.500", "FileSize": "1048576" },
          { "@type": "Video", "Format": "HEVC", "Format_Profile": "Main 10", "Width": "3840", "Height": "2160",
            "FrameRate": "23.976", "BitRate": "15000000", "HDR_Format": "Dolby Vision / SMPTE ST 2086",
            "transfer_characteristics": "PQ", "colour_primaries": "BT.2020" },
          { "@type": "Audio", "Format": "DTS", "Channels": "6", "BitRate": "1536000", "Language": "en" },
          { "@type": "Text", "Format": "PGS", "Language": "ar" }
        ]
      }
    }
    """;

    [Fact]
    public void Extracts_video_audio_and_hdr_metadata()
    {
        var result = MediaInfoService.Parse(@"C:\media\sample.mkv", Sample);
        Assert.Equal("Matroska", result.Container);
        Assert.Equal("HEVC", result.VideoCodec);
        Assert.Equal(3840, result.Width);
        Assert.True(result.IsHdr);
        Assert.Equal(6, result.AudioChannels);
        Assert.Equal("AR", result.SubtitleLanguages);
        Assert.Equal(4, result.TrackCount);
        Assert.Equal(TimeSpan.FromSeconds(120.5), result.Duration);
    }
}

public sealed class AssociationCatalogTests
{
    [Fact]
    public void All_extensions_are_unique_and_start_with_a_dot()
    {
        Assert.Equal(FileAssociationCatalog.All.Count,
            FileAssociationCatalog.All.Select(a => a.Extension).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.All(FileAssociationCatalog.All, a => Assert.StartsWith(".", a.Extension));
    }
}
