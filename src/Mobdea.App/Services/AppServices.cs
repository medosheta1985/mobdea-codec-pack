using System.Net.Http;
using Mobdea.Core.Infrastructure;
using Mobdea.Core.Playback;
using Mobdea.Core.Services;

namespace Mobdea.App.Services;

/// <summary>Composition root. Constructed once on the UI thread after settings load.</summary>
public sealed class AppServices : IDisposable
{
    public AppServices(AppPaths paths, Log log, SettingsService settings, InstallationStateStore state)
    {
        Paths = paths;
        Log = log;
        Settings = settings;
        State = state;

        Elevation = new ElevationService(paths, log);
        Filters = new FilterRegistrationService(paths, log, Elevation);
        Lav = new LavVideoConfigurator(log);
        Gpu = new GpuDetectionService(log);
        Manifest = new CodecManifestService(paths, log);
        Updater = new CodecUpdaterService(paths, log, settings, state, Manifest, Elevation, Filters);
        Installer = new CodecInstallService(Manifest, Updater, state, settings, log);
        Associations = new FileAssociationService(paths, log);
        Thumbnails = new ThumbnailProviderService(paths, log, Elevation);
        MediaInfo = new MediaInfoService(paths, log);
        Diagnostics = new DirectShowDiagnosticsService(paths, log, Filters, Gpu, state, Elevation);
        Scheduler = new UpdateSchedulerService(paths, Elevation, log);
        StartupRegistration = new StartupRegistrationService(paths, log);
        StateSeeder = new InstallationStateSeeder(paths, state, log);
        Toasts = new ToastService();
        History = new PlaybackHistoryService(paths, log);

        PlayerEngines = new PlayerEngineFactory(paths, log, settings);
    }

    public AppPaths Paths { get; }
    public Log Log { get; }
    public SettingsService Settings { get; }
    public InstallationStateStore State { get; }
    public ElevationService Elevation { get; }
    public FilterRegistrationService Filters { get; }
    public LavVideoConfigurator Lav { get; }
    public GpuDetectionService Gpu { get; }
    public CodecManifestService Manifest { get; }
    public CodecUpdaterService Updater { get; }
    public CodecInstallService Installer { get; }
    public FileAssociationService Associations { get; }
    public ThumbnailProviderService Thumbnails { get; }
    public MediaInfoService MediaInfo { get; }
    public DirectShowDiagnosticsService Diagnostics { get; }
    public UpdateSchedulerService Scheduler { get; }
    public StartupRegistrationService StartupRegistration { get; }
    public InstallationStateSeeder StateSeeder { get; }
    public ToastService Toasts { get; }
    public PlaybackHistoryService History { get; }
    public PlayerEngineFactory PlayerEngines { get; }
    public PlayerWindowCoordinator? PlayerWindows { get; set; }

    public void Dispose()
    {
        Log.Info("App", "Mobdea shutting down.");
        Log.Dispose();
    }
}

public sealed class PlayerEngineFactory
{
    private readonly AppPaths _paths;
    private readonly Log _log;
    private readonly SettingsService _settings;

    public PlayerEngineFactory(AppPaths paths, Log log, SettingsService settings)
    {
        _paths = paths;
        _log = log;
        _settings = settings;
    }

    public MpvPlaybackEngine Create() => new(_paths, _log, _settings);
}
