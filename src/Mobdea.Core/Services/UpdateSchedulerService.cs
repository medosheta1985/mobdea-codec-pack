using Mobdea.Core.Infrastructure;
using Mobdea.Core.Models;

namespace Mobdea.Core.Services;

/// <summary>
/// Manages the Windows Task Scheduler entry that runs
/// "Mobdea.Updater.exe --silent" daily with highest privileges.
/// </summary>
public sealed class UpdateSchedulerService
{
    public const string TaskName = @"Mobdea\CodecAutoUpdate";
    private readonly AppPaths _paths;
    private readonly ElevationService _elevation;
    private readonly Log _log;

    public UpdateSchedulerService(AppPaths paths, ElevationService elevation, Log log)
    {
        _paths = paths;
        _elevation = elevation;
        _log = log;
    }

    public async Task<bool> IsInstalledAsync(CancellationToken cancellationToken = default)
    {
        var schtasks = Path.Combine(Environment.SystemDirectory, "schtasks.exe");
        var result = await ProcessRunner.RunAsync(
            schtasks, ["/Query", "/TN", TaskName], TimeSpan.FromSeconds(30), cancellationToken: cancellationToken)
            .ConfigureAwait(false);
        return result.Success;
    }

    public async Task<ElevatedResult> EnableAsync(CancellationToken cancellationToken = default)
    {
        if (!File.Exists(_paths.UpdaterExecutable))
        {
            return new ElevatedResult
            {
                Success = false,
                Error = "Mobdea.Updater.exe is missing; reinstall the application."
            };
        }

        var result = await _elevation.ExecuteAsync("Enable silent codec updates",
            [new ElevatedOperation { Type = "create-update-task" }], cancellationToken).ConfigureAwait(false);
        if (result.Success)
        {
            _log.Info("Scheduler", $"Scheduled task '{TaskName}' enabled.");
        }
        return result;
    }

    public async Task<ElevatedResult> DisableAsync(CancellationToken cancellationToken = default)
    {
        var result = await _elevation.ExecuteAsync("Disable silent codec updates",
            [new ElevatedOperation { Type = "delete-update-task" }], cancellationToken).ConfigureAwait(false);
        if (result.Success)
        {
            _log.Info("Scheduler", $"Scheduled task '{TaskName}' removed.");
        }
        return result;
    }
}
