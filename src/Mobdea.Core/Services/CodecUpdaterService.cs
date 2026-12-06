using System.Net;
using System.Security.Cryptography;
using System.Text;
using Mobdea.Core.Infrastructure;
using Mobdea.Core.Models;

namespace Mobdea.Core.Services;

/// <summary>
/// Delta update engine. Only files whose SHA-256 differs are downloaded. Every
/// byte is hashed while streaming and verified again after it lands in staging.
/// Destination paths are constrained to codec/player/tool directories, never
/// the manager executable itself.
/// </summary>
public sealed class CodecUpdaterService
{
    private const long MaxSingleFileBytes = 1_500_000_000;

    private readonly AppPaths _paths;
    private readonly Log _log;
    private readonly SettingsService _settings;
    private readonly InstallationStateStore _state;
    private readonly CodecManifestService _manifestService;
    private readonly ElevationService _elevation;
    private readonly FilterRegistrationService _filters;
    private readonly HttpClient _http;
    private readonly SemaphoreSlim _applyGate = new(1, 1);

    public CodecUpdaterService(
        AppPaths paths,
        Log log,
        SettingsService settings,
        InstallationStateStore state,
        CodecManifestService manifestService,
        ElevationService elevation,
        FilterRegistrationService filters,
        HttpClient? http = null)
    {
        _paths = paths;
        _log = log;
        _settings = settings;
        _state = state;
        _manifestService = manifestService;
        _elevation = elevation;
        _filters = filters;
        _http = http ?? CodecManifestService.CreateHttpClient();
    }

    public event EventHandler<UpdateDownloadProgress>? DownloadProgress;
    public event EventHandler<string>? LogMessage;

    public async Task<UpdateCheckResult> CheckForUpdatesAsync(
        bool includeNewPackages = false,
        CancellationToken cancellationToken = default)
    {
        var settings = _settings.Current;
        if (!Uri.TryCreate(settings.ManifestUrl, UriKind.Absolute, out var uri))
        {
            return new UpdateCheckResult(DateTimeOffset.Now, new Uri("https://invalid.local/manifest.json"),
                new CodecManifest(), [], "The configured manifest URL is not a valid absolute URI.");
        }

        var signature = BuildSignatureOptions(settings);

        try
        {
            var manifest = await _manifestService.FetchAsync(settings.ManifestUrl, signature, cancellationToken)
                .ConfigureAwait(false);

            var updates = BuildUpdateList(manifest, includeNewPackages);
            await _settings.UpdateAsync(s =>
            {
                s.LastUpdateCheck = DateTimeOffset.Now;
                s.LastKnownManifestVersion = manifest.PublishedAt.ToString("O");
            }, cancellationToken).ConfigureAwait(false);

            return new UpdateCheckResult(DateTimeOffset.Now, uri, manifest, updates);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.Error("Updater", ex);
            var cached = await _manifestService.ReadCachedAsync(BuildSignatureOptions(settings), cancellationToken)
                .ConfigureAwait(false);
            if (cached is not null)
            {
                return new UpdateCheckResult(
                    DateTimeOffset.Now, uri, cached, BuildUpdateList(cached, includeNewPackages),
                    $"Live check failed ({ex.Message}). Showing the last verified manifest.");
            }

            return new UpdateCheckResult(DateTimeOffset.Now, uri,
                new CodecManifest(), [], ex.Message);
        }
    }

    public async Task<UpdateApplyResult> ApplyUpdatesAsync(
        UpdateCheckResult check,
        IProgress<UpdateDownloadProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var packages = check.Updates
            .Select(update => check.Manifest.Packages.FirstOrDefault(p =>
                string.Equals(p.Id, update.PackageId, StringComparison.OrdinalIgnoreCase)))
            .Where(p => p is not null)
            .Select(p => p!)
            .ToArray();

        if (packages.Length == 0)
        {
            return new UpdateApplyResult(true, false, "No updates to apply.", [], DateTimeOffset.Now);
        }

        return await InstallPackagesAsync(packages, progress, cancellationToken).ConfigureAwait(false);
    }

    public async Task<UpdateApplyResult> InstallPackagesAsync(
        IReadOnlyList<CodecPackageRelease> packages,
        IProgress<UpdateDownloadProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        await _applyGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        var runId = DateTime.Now.ToString("yyyyMMdd-HHmmss");
        var staging = Path.Combine(_paths.StagingRoot, "update-" + runId);
        var backupRoot = Path.Combine(_paths.InstallRoot, ".update-backup", runId);
        var log = new List<string>();
        var replaced = new List<(string Target, string Backup, InstalledFileState? Previous)>();
        var created = new List<string>();
        var reRegisterOld = new List<string>();

        try
        {
            var work = BuildFileWork(packages);
            if (work.Count == 0)
            {
                log.Add("All selected files are already current.");
                return new UpdateApplyResult(true, false, "Everything is up to date.", log, DateTimeOffset.Now);
            }

            Directory.CreateDirectory(staging);
            log.Add($"Staging {work.Count} file(s) in {staging}.");
            Log($"Preparing {work.Count} file(s).");

            var downloaded = 0;
            long totalBytes = work.Sum(w => w.File.SizeBytes);
            long downloadedBytes = 0;

            foreach (var item in work)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var fileName = Path.GetFileName(item.File.TargetPath);
                var stagingPath = Path.Combine(staging, item.Package.Id, fileName);
                Directory.CreateDirectory(Path.GetDirectoryName(stagingPath)!);

                await DownloadFileAsync(
                    item.File,
                    stagingPath,
                    (received, total) =>
                    {
                        var aggregate = downloadedBytes + received;
                        progress?.Report(new UpdateDownloadProgress(
                            item.Package.Id, fileName, aggregate, totalBytes, downloaded, work.Count));
                        DownloadProgress?.Invoke(this, new UpdateDownloadProgress(
                            item.Package.Id, fileName, aggregate, totalBytes, downloaded, work.Count));
                    },
                    cancellationToken).ConfigureAwait(false);

                downloadedBytes += item.File.SizeBytes;
                var actual = await FileHash.Sha256Async(stagingPath, cancellationToken).ConfigureAwait(false);
                if (!FileHash.EqualsHex(actual, item.File.Sha256))
                {
                    throw new InvalidDataException(
                        $"SHA-256 mismatch for {fileName}. Expected {item.File.Sha256}, got {actual}.");
                }

                if (new FileInfo(stagingPath).Length != item.File.SizeBytes)
                {
                    throw new InvalidDataException($"Size mismatch for {fileName}.");
                }

                downloaded++;
                log.Add($"Verified {fileName} ({item.File.SizeBytes:N0} bytes).");
            }

            var operations = new List<ElevatedOperation>();

            foreach (var item in work.Where(w => w.PreviousRegistered && File.Exists(w.Target)))
            {
                operations.Add(new ElevatedOperation
                {
                    Type = "unregister-filter",
                    Parameters = new Dictionary<string, string?> { ["path"] = item.Target }
                });
                reRegisterOld.Add(item.Target);
            }

            foreach (var item in work)
            {
                var stagingPath = Path.Combine(staging, item.Package.Id, Path.GetFileName(item.File.TargetPath));
                if (File.Exists(item.Target))
                {
                    var backup = Path.Combine(backupRoot, item.File.TargetPath.Replace('/', '\\'));
                    operations.Add(new ElevatedOperation
                    {
                        Type = "replace-file",
                        Parameters = new Dictionary<string, string?>
                        {
                            ["source"] = stagingPath,
                            ["target"] = item.Target,
                            ["backup"] = backup
                        }
                    });
                    var previous = item.Previous;
                    replaced.Add((item.Target, backup, previous));
                }
                else
                {
                    operations.Add(new ElevatedOperation
                    {
                        Type = "copy-file",
                        Parameters = new Dictionary<string, string?>
                        {
                            ["source"] = stagingPath,
                            ["target"] = item.Target,
                            ["overwrite"] = "false"
                        }
                    });
                    created.Add(item.Target);
                }
            }

            foreach (var item in work.Where(w => w.File.Register && IsCodecDomain(w.Target)))
            {
                operations.Add(new ElevatedOperation
                {
                    Type = "register-filter",
                    Parameters = new Dictionary<string, string?> { ["path"] = item.Target }
                });
            }

            Log($"Applying {operations.Count} privileged operation(s).");
            var result = await _elevation.ExecuteAsync("Apply Mobdea codec update", operations, cancellationToken)
                .ConfigureAwait(false);

            if (!result.Success)
            {
                log.Add($"Elevated apply failed: {result.Error}");
                await RollbackAsync(replaced, created, reRegisterOld, log, cancellationToken).ConfigureAwait(false);
                return new UpdateApplyResult(false, false,
                    $"Update failed and was rolled back where possible: {result.Error}", log, DateTimeOffset.Now);
            }

            foreach (var item in work)
            {
                await _state.RecordFileAsync(
                    item.Package.Id,
                    item.Package.Version,
                    item.Target,
                    item.File.Sha256,
                    item.File.SizeBytes,
                    item.File.Register && IsCodecDomain(item.Target),
                    cancellationToken).ConfigureAwait(false);
            }

            await UpdatePackageVersionsAsync(packages, cancellationToken).ConfigureAwait(false);

            log.Add($"Update {runId} completed successfully.");
            Log($"Update {runId} completed: {work.Count} file(s).");
            return new UpdateApplyResult(true, false,
                $"Updated {work.Count} file(s) across {packages.Count} package(s).", log, DateTimeOffset.Now);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _log.Error("Updater", ex);
            log.Add(ex.ToString());
            if (replaced.Count > 0 || created.Count > 0)
            {
                await RollbackAsync(replaced, created, reRegisterOld, log, CancellationToken.None).ConfigureAwait(false);
            }
            return new UpdateApplyResult(false, false, ex.Message, log, DateTimeOffset.Now);
        }
        finally
        {
            try
            {
                if (Directory.Exists(staging))
                {
                    Directory.Delete(staging, recursive: true);
                }
            }
            catch { }
            _applyGate.Release();
        }
    }

    public async Task<UpdateApplyResult> UninstallPackagesAsync(
        IEnumerable<string> packageIds,
        IReadOnlyList<string> filesToRemove,
        IProgress<string>? logProgress = null,
        CancellationToken cancellationToken = default)
    {
        var log = new List<string>();
        var operations = new List<ElevatedOperation>();

        foreach (var file in filesToRemove.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var target = SafePath.CombineUnderRoot(_paths.InstallRoot, file);
            if (!SafePath.IsUnderRoot(_paths.InstallRoot, target)) continue;
            if (File.Exists(target))
            {
                if (IsFilterBinary(target))
                {
                    operations.Add(new ElevatedOperation
                    {
                        Type = "unregister-filter",
                        Parameters = new Dictionary<string, string?> { ["path"] = target }
                    });
                }

                operations.Add(new ElevatedOperation
                {
                    Type = "delete-file",
                    Parameters = new Dictionary<string, string?> { ["path"] = target }
                });
            }
        }

        var result = await _elevation.ExecuteAsync("Remove Mobdea codecs", operations, cancellationToken)
            .ConfigureAwait(false);
        log.AddRange(result.Log.Select(l => l.Message));
        logProgress?.Report(string.Join(Environment.NewLine, log));
        if (!result.Success)
        {
            return new UpdateApplyResult(false, false, result.Error ?? "Uninstall failed.", log, DateTimeOffset.Now);
        }

        var state = _state.Current;
        foreach (var id in packageIds)
        {
            state.Packages.Remove(id);
        }
        await _state.SaveAsync(state, cancellationToken).ConfigureAwait(false);

        return new UpdateApplyResult(true, false, "Codec components removed.", log, DateTimeOffset.Now);
    }

    private async Task RollbackAsync(
        List<(string Target, string Backup, InstalledFileState? Previous)> replaced,
        List<string> created,
        List<string> reRegisterOld,
        List<string> log,
        CancellationToken cancellationToken)
    {
        try
        {
            var operations = new List<ElevatedOperation>();
            foreach (var item in replaced.Where(r => File.Exists(r.Backup)))
            {
                operations.Add(new ElevatedOperation
                {
                    Type = "copy-file",
                    Parameters = new Dictionary<string, string?>
                    {
                        ["source"] = item.Backup,
                        ["target"] = item.Target,
                        ["overwrite"] = "true"
                    }
                });
            }

            foreach (var file in created.Where(File.Exists))
            {
                operations.Add(new ElevatedOperation
                {
                    Type = "delete-file",
                    Parameters = new Dictionary<string, string?> { ["path"] = file }
                });
            }

            foreach (var file in reRegisterOld)
            {
                operations.Add(new ElevatedOperation
                {
                    Type = "register-filter",
                    Parameters = new Dictionary<string, string?> { ["path"] = file }
                });
            }

            if (operations.Count == 0) return;
            var result = await _elevation.ExecuteAsync("Rollback codec update", operations, cancellationToken)
                .ConfigureAwait(false);
            log.Add(result.Success ? "Rollback completed." : $"Rollback incomplete: {result.Error}");
        }
        catch (Exception ex)
        {
            log.Add($"Rollback failed: {ex.Message}");
            _log.Error("UpdaterRollback", ex);
        }
    }

    private List<FileWork> BuildFileWork(IReadOnlyList<CodecPackageRelease> packages)
    {
        var state = _state.Current;
        var results = new List<FileWork>();
        var targets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var package in packages)
        {
            state.Packages.TryGetValue(package.Id, out var installed);
            foreach (var file in package.Files.Where(f =>
                         f.Architecture is "x64" or "any" && !f.Optional))
            {
                var target = SafePath.CombineUnderRoot(_paths.InstallRoot, file.TargetPath);
                if (!IsAllowedUpdateDomain(target))
                {
                    throw new InvalidOperationException(
                        $"Manifest target '{file.TargetPath}' is outside the permitted codec, player and tool directories.");
                }

                if (!targets.Add(target))
                {
                    throw new InvalidOperationException($"Manifest target collision at '{file.TargetPath}'.");
                }

                var currentFile = installed?.Files.GetValueOrDefault(file.TargetPath);
                var needsWrite = !File.Exists(target) ||
                                 currentFile is null ||
                                 !FileHash.EqualsHex(currentFile.Sha256, file.Sha256) ||
                                 new FileInfo(target).Length != file.SizeBytes;

                if (!needsWrite)
                {
                    continue;
                }

                results.Add(new FileWork(
                    package,
                    file,
                    target,
                    currentFile?.Registered == true,
                    currentFile));
            }
        }

        return results;
    }

    private List<PackageUpdate> BuildUpdateList(CodecManifest manifest, bool includeNewPackages)
    {
        var updates = new List<PackageUpdate>();
        var state = _state.Current;

        foreach (var package in manifest.Packages)
        {
            var currentVersion = state.Packages.TryGetValue(package.Id, out var installedState) ? installedState.Version : null;
            if (currentVersion is null && !includeNewPackages)
            {
                continue;
            }

            var changed = package.Files
                .Where(f => f.Architecture is "x64" or "any" && !f.Optional)
                .Where(f =>
                {
                    if (!state.Packages.TryGetValue(package.Id, out var installed)) return true;
                    var target = SafePath.CombineUnderRoot(_paths.InstallRoot, f.TargetPath);
                    var file = installed.Files.GetValueOrDefault(f.TargetPath);
                    return !File.Exists(target) || file is null ||
                           !FileHash.EqualsHex(file.Sha256, f.Sha256) ||
                           new FileInfo(target).Length != f.SizeBytes;
                })
                .ToArray();

            var newer = SemVersion.IsNewer(package.Version, currentVersion);
            if (!newer && changed.Length == 0)
            {
                continue;
            }

            updates.Add(new PackageUpdate(
                package.Id,
                package.Name,
                currentVersion,
                package.Version,
                changed.Length,
                changed.Sum(f => f.SizeBytes),
                package.ReleaseNotesUrl,
                currentVersion is null));
        }

        return updates;
    }

    private async Task DownloadFileAsync(
        CodecFileRelease file,
        string destination,
        Action<long, long?> onProgress,
        CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        var temp = destination + ".part";
        Exception? lastError = null;

        for (var attempt = 1; attempt <= 3; attempt++)
        {
            try
            {
                using var response = await _http.GetAsync(file.Url, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
                    .ConfigureAwait(false);
                response.EnsureSuccessStatusCode();

                var finalUri = response.RequestMessage?.RequestUri;
                if (finalUri is null || finalUri.Scheme != Uri.UriSchemeHttps)
                {
                    throw new InvalidOperationException("Codec download redirected to a non-HTTPS URL.");
                }

                if (response.Content.Headers.ContentLength is { } length && length > MaxSingleFileBytes)
                {
                    throw new InvalidOperationException("Codec file exceeds the maximum download size.");
                }

                await using var source = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
                await using var target = new FileStream(
                    temp, FileMode.Create, FileAccess.Write, FileShare.None, 128 * 1024,
                    FileOptions.Asynchronous | FileOptions.SequentialScan);

                using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                var buffer = new byte[128 * 1024];
                long received = 0;
                int read;
                while ((read = await source.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
                {
                    received += read;
                    if (received > MaxSingleFileBytes)
                    {
                        throw new InvalidOperationException("Codec file exceeded the maximum download size.");
                    }

                    hash.AppendData(buffer, 0, read);
                    await target.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                    onProgress(received, response.Content.Headers.ContentLength);
                }

                await target.FlushAsync(cancellationToken).ConfigureAwait(false);
                var actualHash = Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant();
                if (!FileHash.EqualsHex(actualHash, file.Sha256))
                {
                    throw new InvalidDataException(
                        $"Downloaded SHA-256 does not match the manifest for {Path.GetFileName(file.TargetPath)}.");
                }

                if (File.Exists(destination)) File.Delete(destination);
                File.Move(temp, destination);
                return;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                lastError = ex;
                _log.Warn("Updater", $"Download attempt {attempt} failed for {file.TargetPath}: {ex.Message}");
                try
                {
                    if (File.Exists(temp)) File.Delete(temp);
                }
                catch { }

                if (attempt < 3)
                {
                    await Task.Delay(TimeSpan.FromSeconds(attempt * 2), cancellationToken).ConfigureAwait(false);
                }
            }
        }

        throw new IOException($"Could not download {file.TargetPath}: {lastError?.Message}", lastError);
    }

    private async Task UpdatePackageVersionsAsync(
        IReadOnlyList<CodecPackageRelease> packages,
        CancellationToken cancellationToken)
    {
        var state = _state.Current;
        foreach (var package in packages)
        {
            if (!state.Packages.TryGetValue(package.Id, out var installed))
            {
                installed = new InstalledPackageState
                {
                    Id = package.Id,
                    Version = package.Version,
                    InstalledAt = DateTimeOffset.Now
                };
                state.Packages[package.Id] = installed;
            }

            installed.Version = package.Version;
        }

        await _state.SaveAsync(state, cancellationToken).ConfigureAwait(false);
    }

    private ManifestSignatureOptions BuildSignatureOptions(AppSettings settings)
    {
        var key = settings.ManifestPublicKeyPem;
        if (string.IsNullOrWhiteSpace(key) && File.Exists(_paths.TrustedManifestKeyFile))
        {
            key = File.ReadAllText(_paths.TrustedManifestKeyFile);
        }

        return new ManifestSignatureOptions(settings.RequireManifestSignature, key);
    }

    private bool IsAllowedUpdateDomain(string target)
    {
        string[] roots =
        [
            _paths.CodecsRoot,
            _paths.PlayerRoot,
            Path.Combine(_paths.InstallRoot, "MediaInfo"),
            Path.Combine(_paths.InstallRoot, "Tools")
        ];
        return roots.Any(root => SafePath.IsUnderRoot(root, target));
    }

    private bool IsCodecDomain(string target) => SafePath.IsUnderRoot(_paths.CodecsRoot, target);

    private static bool IsFilterBinary(string path)
    {
        var ext = Path.GetExtension(path);
        return ext.Equals(".ax", StringComparison.OrdinalIgnoreCase) ||
               ext.Equals(".dll", StringComparison.OrdinalIgnoreCase);
    }

    private void Log(string message) => LogMessage?.Invoke(this, message);

    private sealed record FileWork(
        CodecPackageRelease Package,
        CodecFileRelease File,
        string Target,
        bool PreviousRegistered,
        InstalledFileState? Previous);
}

