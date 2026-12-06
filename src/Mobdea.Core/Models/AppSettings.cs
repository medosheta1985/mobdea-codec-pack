using Mobdea.Core.Services;

namespace Mobdea.Core.Models;

public sealed class AppSettings
{
    public int SchemaVersion { get; set; } = 1;
    public string Language { get; set; } = "ar";
    public string Theme { get; set; } = "Mobdea Dark";
    public string Accent { get; set; } = "Cyan";
    public bool LaunchWithWindows { get; set; }
    public bool MinimizeToTray { get; set; } = true;

    public string InstallProfile { get; set; } = nameof(InstallProfileKind.Standard);
    public HashSet<string> EnabledComponents { get; set; } = [];
    public HardwareDecoder? PreferredDecoderOverride { get; set; }
    public bool AutoOptimizeGpu { get; set; } = true;
    public bool EnableExplorerThumbnails { get; set; } = true;
    public bool EnableFileAssociations { get; set; } = true;

    public string ManifestUrl { get; set; } = "https://raw.githubusercontent.com/mobdea/mobdea-codec-pack/main/codecs_manifest.json";
    public string UpdateChannel { get; set; } = "stable";
    public UpdatePolicy UpdatePolicy { get; set; } = UpdatePolicy.NotifyBeforeInstall;
    public bool AutoCheckUpdates { get; set; } = true;
    public int UpdateCheckIntervalHours { get; set; } = 24;
    public bool RequireManifestSignature { get; set; }
    public string? ManifestPublicKeyPem { get; set; }
    public DateTimeOffset? LastUpdateCheck { get; set; }
    public string? LastKnownManifestVersion { get; set; }

    public string PlayerEngine { get; set; } = "libmpv";
    public bool PlayerAutoHideHud { get; set; } = true;
    public int PlayerHudTimeoutSeconds { get; set; } = 3;

    /// <summary>Preferred libmpv subtitle vertical position (0 top, 100 bottom).</summary>
    public double PlayerSubtitlePosition { get; set; } = 100;
    public string? YtDlpPath { get; set; }
    public string PlayerHardwareDecoder { get; set; } = "auto";
    public bool PlayerPreferHdrPassthrough { get; set; } = true;

    public bool SendAnonymousCrashReports { get; set; }
    public bool EnableDebugLogging { get; set; }

    public AppSettings Clone()
    {
        var clone = (AppSettings)MemberwiseClone();
        clone.EnabledComponents = new HashSet<string>(EnabledComponents, StringComparer.OrdinalIgnoreCase);
        return clone;
    }

    public static AppSettings CreateDefault()
    {
        var settings = new AppSettings();
        settings.EnabledComponents = new HashSet<string>(
            CodecCatalog.StandardComponentIds, StringComparer.OrdinalIgnoreCase);
        return settings;
    }
}
