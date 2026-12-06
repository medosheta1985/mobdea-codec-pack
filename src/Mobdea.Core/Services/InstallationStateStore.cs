using System.Text.Json;
using Mobdea.Core.Infrastructure;
using Mobdea.Core.Models;

namespace Mobdea.Core.Services;

public sealed class InstallationStateStore
{
    private readonly AppPaths _paths;
    private readonly Log _log;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private InstalledCodecState _state = new() { InstalledAt = DateTimeOffset.Now, UpdatedAt = DateTimeOffset.Now };

    public InstallationStateStore(AppPaths paths, Log log)
    {
        _paths = paths;
        _log = log;
    }

    public InstalledCodecState Current => _state;

    public async Task<InstalledCodecState> LoadAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var loaded = await JsonFileStore.ReadAsync<InstalledCodecState>(
                _paths.InstallationStateFile, JsonDefaults.State, cancellationToken).ConfigureAwait(false);
            if (loaded is not null)
            {
                _state = loaded;
            }
        }
        catch (Exception ex)
        {
            _log.Error("InstallState", ex);
        }
        finally
        {
            _gate.Release();
        }

        return _state;
    }

    public async Task SaveAsync(InstalledCodecState state, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            state = new InstalledCodecState
            {
                SchemaVersion = state.SchemaVersion,
                InstalledAt = state.InstalledAt,
                UpdatedAt = DateTimeOffset.Now,
                ManagerVersion = state.ManagerVersion,
                Packages = state.Packages
            };
            await JsonFileStore.WriteAtomicAsync(
                _paths.InstallationStateFile, state, JsonDefaults.State, cancellationToken).ConfigureAwait(false);
            _state = state;
        }
        finally
        {
            _gate.Release();
        }
    }

    public string? GetInstalledVersion(string packageId) =>
        _state.Packages.TryGetValue(packageId, out var package) ? package.Version : null;

    public bool IsFileCurrent(string packageId, CodecFileRelease file, string targetPath)
    {
        if (!_state.Packages.TryGetValue(packageId, out var package))
        {
            return false;
        }

        if (!package.Files.TryGetValue(targetPath, out var installed))
        {
            return false;
        }

        return File.Exists(targetPath) &&
               string.Equals(installed.Sha256, file.Sha256, StringComparison.OrdinalIgnoreCase);
    }

    public async Task RecordFileAsync(
        string packageId,
        string packageVersion,
        string targetPath,
        string sha256,
        long size,
        bool registered,
        CancellationToken cancellationToken = default)
    {
        if (!_state.Packages.TryGetValue(packageId, out var package))
        {
            package = new InstalledPackageState
            {
                Id = packageId,
                Version = packageVersion,
                InstalledAt = DateTimeOffset.Now
            };
            _state.Packages[packageId] = package;
        }

        package.Version = packageVersion;
        package.Files[targetPath] = new InstalledFileState
        {
            Sha256 = sha256,
            SizeBytes = size,
            Registered = registered,
            WrittenAt = DateTimeOffset.Now
        };

        await SaveAsync(_state, cancellationToken).ConfigureAwait(false);
    }

    public async Task<InstalledCodecState> ReloadFromDiskAsync(CancellationToken cancellationToken = default) =>
        await LoadAsync(cancellationToken).ConfigureAwait(false);

    public string Serialize() => JsonSerializer.Serialize(_state, JsonDefaults.State);
}
