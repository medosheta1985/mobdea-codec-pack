using Microsoft.Win32;
using Mobdea.Core.Infrastructure;
using Mobdea.Core.Models;

namespace Mobdea.Core.Services;

public enum DiagnosticStatus
{
    Ok,
    Info,
    Warning,
    Error
}

public sealed record DiagnosticItem(
    string Id,
    string TitleKey,
    DiagnosticStatus Status,
    string Detail,
    string? FixAction = null);

public sealed class DirectShowDiagnosticsService
{
    private readonly AppPaths _paths;
    private readonly Log _log;
    private readonly FilterRegistrationService _filters;
    private readonly GpuDetectionService _gpu;
    private readonly InstallationStateStore _state;
    private readonly ElevationService _elevation;

    public DirectShowDiagnosticsService(
        AppPaths paths,
        Log log,
        FilterRegistrationService filters,
        GpuDetectionService gpu,
        InstallationStateStore state,
        ElevationService elevation)
    {
        _paths = paths;
        _log = log;
        _filters = filters;
        _gpu = gpu;
        _state = state;
        _elevation = elevation;
    }

    public async Task<IReadOnlyList<DiagnosticItem>> RunAsync(CancellationToken cancellationToken = default)
    {
        var items = new List<DiagnosticItem>();
        var filterStatuses = _filters.Inspect();

        foreach (var status in filterStatuses.Where(s => s.Definition.Required))
        {
            if (!status.FileExists)
            {
                items.Add(new DiagnosticItem(
                    "filter-file-" + status.Definition.Id,
                    "Diagnostics.FilterFileMissing",
                    DiagnosticStatus.Warning,
                    $"{status.Definition.FileName} is not installed. Enable {status.Definition.Id} in Codec Manager.",
                    "install"));
                continue;
            }

            if (status.Definition.Clsid is { } clsid)
            {
                var (registered, registeredPath) = FilterRegistrationService.InspectClsid(clsid);
                var matches = registeredPath is not null &&
                              string.Equals(Path.GetFullPath(registeredPath),
                                  Path.GetFullPath(status.ExpectedPath), StringComparison.OrdinalIgnoreCase);
                items.Add(new DiagnosticItem(
                    "filter-clsid-" + status.Definition.Id,
                    "Diagnostics.FilterRegistration",
                    matches ? DiagnosticStatus.Ok : DiagnosticStatus.Error,
                    matches
                        ? $"{status.Definition.FileName} registered correctly."
                        : registered
                            ? $"{status.Definition.FileName} is registered from a stale path: {registeredPath}"
                            : $"{status.Definition.FileName} is present but not registered.",
                    matches ? null : "reregister-filters"));
            }
        }

        var gpu = _gpu.Detect();
        items.Add(new DiagnosticItem(
            "gpu",
            "Diagnostics.Gpu",
            gpu.Preferred is null ? DiagnosticStatus.Warning : DiagnosticStatus.Ok,
            gpu.Summary,
            null));

        var mfPath = Path.Combine(Environment.SystemDirectory, "mfplat.dll");
        items.Add(new DiagnosticItem(
            "media-foundation",
            "Diagnostics.MediaFoundation",
            File.Exists(mfPath) ? DiagnosticStatus.Ok : DiagnosticStatus.Warning,
            File.Exists(mfPath)
                ? "Windows Media Foundation core is present."
                : "mfplat.dll could not be found in System32.",
            File.Exists(mfPath) ? null : "reset-media-foundation"));

        var mpv = File.Exists(_paths.MpvLibrary);
        items.Add(new DiagnosticItem(
            "player-engine",
            "Diagnostics.PlayerEngine",
            mpv ? DiagnosticStatus.Ok : DiagnosticStatus.Warning,
            mpv
                ? "libmpv player engine is installed."
                : "libmpv-2.dll is missing; the built-in player cannot start. Install the Player Engine component.",
            mpv ? null : "install-player"));

        var mediaInfo = File.Exists(Path.Combine(_paths.InstallRoot, "MediaInfo", "MediaInfo.exe")) ||
                        File.Exists(_paths.MediaInfoLibrary);
        items.Add(new DiagnosticItem(
            "mediainfo",
            "Diagnostics.MediaInfo",
            mediaInfo ? DiagnosticStatus.Ok : DiagnosticStatus.Info,
            mediaInfo
                ? "MediaInfo deep-inspection engine is available."
                : "MediaInfo is not installed; Ctrl+I inspection will show an engine-missing message.",
            mediaInfo ? null : "install-mediainfo"));

        var state = _state.Current;
        items.Add(new DiagnosticItem(
            "installed-state",
            "Diagnostics.InstallationState",
            state.Packages.Count > 0 ? DiagnosticStatus.Ok : DiagnosticStatus.Info,
            state.Packages.Count > 0
                ? $"{state.Packages.Count} package(s) tracked under {_paths.InstallRoot}."
                : "No packages have been installed through the manager yet.",
            null));

        return await Task.FromResult(items);
    }

    public async Task<ElevatedResult> RepairAsync(
        IEnumerable<string> fixActions,
        CancellationToken cancellationToken = default)
    {
        var actions = new HashSet<string>(fixActions, StringComparer.OrdinalIgnoreCase);
        var operations = new List<ElevatedOperation>();

        if (actions.Contains("reregister-filters"))
        {
            foreach (var filter in _filters.Inspect().Where(s => s.FileExists))
            {
                operations.Add(new ElevatedOperation
                {
                    Type = "register-filter",
                    Parameters = new Dictionary<string, string?> { ["path"] = filter.ExpectedPath }
                });
            }
        }

        if (actions.Contains("restart-audio"))
        {
            operations.Add(new ElevatedOperation
            {
                Type = "restart-service",
                Parameters = new Dictionary<string, string?> { ["name"] = "Audiosrv" }
            });
        }

        if (actions.Contains("reset-media-foundation"))
        {
            operations.Add(new ElevatedOperation
            {
                Type = "restart-service",
                Parameters = new Dictionary<string, string?> { ["name"] = "AudioEndpointBuilder" }
            });
            operations.Add(new ElevatedOperation { Type = "clear-thumbnail-cache" });
        }

        if (actions.Contains("clear-thumbnails"))
        {
            operations.Add(new ElevatedOperation { Type = "clear-thumbnail-cache" });
        }

        if (operations.Count == 0)
        {
            return new ElevatedResult
            {
                Success = true,
                ExitCode = 0,
                Log = [new ElevatedLogEntry(DateTimeOffset.Now, "Info", "No elevated repair was required.")]
            };
        }

        _log.Info("Diagnostics", $"Running repair: {string.Join(", ", actions)}");
        return await _elevation.ExecuteAsync("Repair Mobdea media components", operations, cancellationToken)
            .ConfigureAwait(false);
    }

    public async Task<ElevatedResult> SetLavThumbnailStateAsync(bool enabled, CancellationToken cancellationToken = default)
    {
        var handlerDirectory = Path.Combine(_paths.CodecsRoot, "Thumbnails");
        var handlers = Directory.Exists(handlerDirectory)
            ? Directory.GetFiles(handlerDirectory, "*.dll")
            : [];
        var operations = handlers.Select(h => new ElevatedOperation
        {
            Type = enabled ? "register-filter" : "unregister-filter",
            Parameters = new Dictionary<string, string?> { ["path"] = h }
        }).ToList();

        if (operations.Count == 0)
        {
            return new ElevatedResult
            {
                Success = false,
                Error = "No thumbnail handler binary is installed. Install the Icaros component first."
            };
        }

        operations.Add(new ElevatedOperation { Type = "clear-thumbnail-cache" });
        return await _elevation.ExecuteAsync("Configure Explorer thumbnails", operations, cancellationToken)
            .ConfigureAwait(false);
    }
}
