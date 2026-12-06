namespace Mobdea.Core.Infrastructure;

/// <summary>
/// Central path policy. User-writable state always lives below LocalAppData;
/// machine-wide binaries live below the application directory.
/// </summary>
public sealed class AppPaths
{
    public const string ProductName = "Mobdea Codec Pack";
    public const string CompanyName = "Mobdea";
    public const string PlayerExecutableName = "Mobdea.exe";
    public const string ElevatedExecutableName = "Mobdea.Elevated.exe";
    public const string UpdaterExecutableName = "Mobdea.Updater.exe";

    public AppPaths(string? installRoot = null, string? dataRoot = null)
    {
        InstallRoot = Path.GetFullPath(installRoot ?? AppContext.BaseDirectory);
        DataRoot = Path.GetFullPath(dataRoot ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            CompanyName, "CodecPack"));

        SettingsFile = Path.Combine(DataRoot, "settings.json");
        InstallationStateFile = Path.Combine(DataRoot, "installation-state.json");
        ManifestCacheFile = Path.Combine(DataRoot, "cache", "codecs_manifest.json");
        PlaybackHistoryFile = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "MobdeaCodecPack",
            "playback_history.json");
        LogsRoot = Path.Combine(DataRoot, "logs");
        StagingRoot = Path.Combine(DataRoot, "staging");
        BackupRoot = Path.Combine(DataRoot, "backups");
        ElevationRoot = Path.Combine(DataRoot, "elevation");
        PayloadRoot = Path.Combine(InstallRoot, "payload");
        CodecsRoot = Path.Combine(InstallRoot, "Codecs");
        PlayerRoot = Path.Combine(InstallRoot, "Player");
        ManifestExamplePath = Path.Combine(DataRoot, "cache", "codecs_manifest.example.json");
        TrustedManifestKeyFile = Path.Combine(InstallRoot, "Manifest", "manifest_public_key.pem");
        SessionLogFile = Path.Combine(LogsRoot, $"mobdea-{DateTime.Now:yyyyMMdd}.log");
    }

    public string InstallRoot { get; }
    public string DataRoot { get; }
    public string SettingsFile { get; }
    public string InstallationStateFile { get; }
    public string ManifestCacheFile { get; }
    public string PlaybackHistoryFile { get; }
    public string ManifestExamplePath { get; }
    public string TrustedManifestKeyFile { get; }
    public string LogsRoot { get; }
    public string SessionLogFile { get; }
    public string StagingRoot { get; }
    public string BackupRoot { get; }
    public string ElevationRoot { get; }
    public string PayloadRoot { get; }
    public string CodecsRoot { get; }
    public string PlayerRoot { get; }

    public string ElevatedExecutable => Path.Combine(InstallRoot, ElevatedExecutableName);
    public string UpdaterExecutable => Path.Combine(InstallRoot, UpdaterExecutableName);
    public string PlayerExecutable => Path.Combine(InstallRoot, PlayerExecutableName);

    /// <summary>
    /// Resolve libmpv from the configured override, the installed Player folder,
    /// or the application directory. This keeps portable/copy-deployed builds
    /// working even if the payload was placed beside the executable.
    /// </summary>
    public string MpvLibrary
    {
        get
        {
            var overridePath = Environment.GetEnvironmentVariable("MOBDIA_MPV_LIBRARY")
                               ?? Environment.GetEnvironmentVariable("MOBDIA_PLAYER_ENGINE");
            var candidates = new[]
            {
                overridePath,
                Path.Combine(PlayerRoot, "libmpv-2.dll"),
                Path.Combine(InstallRoot, "libmpv-2.dll"),
                Path.Combine(AppContext.BaseDirectory, "libmpv-2.dll"),
                Path.Combine(AppContext.BaseDirectory, "Player", "libmpv-2.dll"),
                Path.Combine(Environment.CurrentDirectory, "Player", "libmpv-2.dll")
            };

            foreach (var candidate in candidates)
            {
                if (string.IsNullOrWhiteSpace(candidate)) continue;
                try
                {
                    var full = Path.GetFullPath(candidate);
                    if (File.Exists(full)) return full;
                }
                catch
                {
                    // Ignore malformed configured paths and continue probing.
                }
            }

            return Path.Combine(PlayerRoot, "libmpv-2.dll");
        }
    }
    public string MediaInfoLibrary => Path.Combine(InstallRoot, "MediaInfo", "MediaInfo.dll");
    public string YtDlpExecutable => Path.Combine(InstallRoot, "Tools", "yt-dlp.exe");

    public bool IsPortable =>
        File.Exists(Path.Combine(InstallRoot, "portable.flag")) ||
        !InstallRoot.StartsWith(
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            StringComparison.OrdinalIgnoreCase);

    public void EnsureUserDirectories()
    {
        Directory.CreateDirectory(DataRoot);
        Directory.CreateDirectory(LogsRoot);
        Directory.CreateDirectory(StagingRoot);
        Directory.CreateDirectory(BackupRoot);
        Directory.CreateDirectory(ElevationRoot);
        Directory.CreateDirectory(Path.GetDirectoryName(ManifestCacheFile)!);
    }

    /// <summary>True when the current process can write to the install directory.</summary>
    public bool IsInstallRootWritable()
    {
        try
        {
            var probe = Path.Combine(InstallRoot, $".mobdea-write-{Guid.NewGuid():N}.tmp");
            using (File.Create(probe, 1, FileOptions.DeleteOnClose)) { }
            return true;
        }
        catch
        {
            return false;
        }
    }
}
