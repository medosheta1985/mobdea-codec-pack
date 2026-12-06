using System.Text.Json;
using Mobdea.Core.Infrastructure;
using Mobdea.Core.Models;

namespace Mobdea.Core.Services;

/// <summary>
/// When the Inno Setup package installs a verified offline payload, the app has
/// no per-file state yet. This seeder records matching package versions once so
/// the updater and manager see the bundled components as installed.
/// </summary>
public sealed class InstallationStateSeeder
{
    private readonly AppPaths _paths;
    private readonly InstallationStateStore _state;
    private readonly Log _log;

    public InstallationStateSeeder(AppPaths paths, InstallationStateStore state, Log log)
    {
        _paths = paths;
        _state = state;
        _log = log;
    }

    public async Task<bool> SeedIfEmptyAsync(CancellationToken cancellationToken = default)
    {
        if (_state.Current.Packages.Count > 0)
        {
            return false;
        }

        var manifestPath = Path.Combine(_paths.PayloadRoot, "codecs_manifest.json");
        if (!File.Exists(manifestPath))
        {
            return false;
        }

        try
        {
            var manifest = JsonSerializer.Deserialize<CodecManifest>(
                await File.ReadAllTextAsync(manifestPath, cancellationToken).ConfigureAwait(false),
                JsonDefaults.Manifest);
            if (manifest is null) return false;
            CodecManifestService.Validate(manifest);

            var installed = new Dictionary<string, InstalledPackageState>(StringComparer.OrdinalIgnoreCase);
            foreach (var package in manifest.Packages)
            {
                var files = new Dictionary<string, InstalledFileState>(StringComparer.OrdinalIgnoreCase);
                var complete = true;
                foreach (var file in package.Files.Where(f => f.Architecture is "x64" or "any" && !f.Optional))
                {
                    var target = SafePath.CombineUnderRoot(_paths.InstallRoot, file.TargetPath);
                    if (!File.Exists(target) || new FileInfo(target).Length != file.SizeBytes)
                    {
                        complete = false;
                        break;
                    }

                    var hash = await FileHash.Sha256Async(target, cancellationToken).ConfigureAwait(false);
                    if (!FileHash.EqualsHex(hash, file.Sha256))
                    {
                        complete = false;
                        break;
                    }

                    files[file.TargetPath] = new InstalledFileState
                    {
                        Sha256 = hash,
                        SizeBytes = file.SizeBytes,
                        Registered = file.Register,
                        WrittenAt = DateTimeOffset.Now
                    };
                }

                if (complete && files.Count > 0)
                {
                    installed[package.Id] = new InstalledPackageState
                    {
                        Id = package.Id,
                        Version = package.Version,
                        InstalledAt = DateTimeOffset.Now,
                        Files = files
                    };
                }
            }

            if (installed.Count == 0)
            {
                return false;
            }

            var state = _state.Current;
            foreach (var (id, package) in installed)
            {
                state.Packages[id] = package;
            }
            state.ManagerVersion = typeof(InstallationStateSeeder).Assembly.GetName().Version?.ToString(3) ?? "1.0.0";
            await _state.SaveAsync(state, cancellationToken).ConfigureAwait(false);
            _log.Info("State", $"Seeded {installed.Count} package(s) from the offline payload.");
            return true;
        }
        catch (Exception ex)
        {
            _log.Warn("State", $"Offline payload could not be seeded: {ex.Message}");
            return false;
        }
    }
}
