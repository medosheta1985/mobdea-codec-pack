using Mobdea.Core.Infrastructure;
using Mobdea.Core.Models;

namespace Mobdea.Core.Services;

/// <summary>
/// Coordinates component selection, manifest resolution and package application.
/// The updater owns byte-level download, verification and swap semantics.
/// </summary>
public sealed class CodecInstallService
{
    private readonly CodecManifestService _manifestService;
    private readonly CodecUpdaterService _updater;
    private readonly InstallationStateStore _state;
    private readonly SettingsService _settings;
    private readonly Log _log;

    public CodecInstallService(
        CodecManifestService manifestService,
        CodecUpdaterService updater,
        InstallationStateStore state,
        SettingsService settings,
        Log log)
    {
        _manifestService = manifestService;
        _updater = updater;
        _state = state;
        _settings = settings;
        _log = log;
    }

    public async Task<CodecManifest> ResolveManifestAsync(
        bool allowCached,
        CancellationToken cancellationToken = default)
    {
        var settings = _settings.Current;
        var key = settings.ManifestPublicKeyPem;
        if (string.IsNullOrWhiteSpace(key) && File.Exists(AppPathsTrustedKey))
        {
            key = await File.ReadAllTextAsync(AppPathsTrustedKey, cancellationToken).ConfigureAwait(false);
        }

        var signatureOptions = new ManifestSignatureOptions(settings.RequireManifestSignature, key);
        try
        {
            return await _manifestService.FetchAsync(
                settings.ManifestUrl,
                signatureOptions,
                cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (allowCached && ex is not OperationCanceledException)
        {
            _log.Warn("Install", $"Live manifest unavailable: {ex.Message}");
            var cached = await _manifestService.ReadCachedAsync(signatureOptions, cancellationToken).ConfigureAwait(false);
            if (cached is null)
            {
                throw new InvalidOperationException(
                    "No verified offline manifest is cached. Connect to the internet or place a signed codecs_manifest.json in the cache.", ex);
            }
            return cached;
        }
    }

    public async Task<UpdateApplyResult> InstallSelectionAsync(
        IEnumerable<string> componentIds,
        IProgress<UpdateDownloadProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var selected = new HashSet<string>(componentIds, StringComparer.OrdinalIgnoreCase);
        var packageIds = CodecCatalog.GetPackageIds(selected);
        var manifest = await ResolveManifestAsync(allowCached: true, cancellationToken).ConfigureAwait(false);
        var packages = manifest.Packages
            .Where(p => packageIds.Contains(p.Id, StringComparer.OrdinalIgnoreCase))
            .ToArray();

        if (packages.Length == 0)
        {
            return UpdateApplyResult.Failed(
                "No downloadable packages matched the selected components. The manifest may not list them yet.");
        }

        var missing = packageIds.Except(packages.Select(p => p.Id), StringComparer.OrdinalIgnoreCase).ToArray();
        if (missing.Length > 0)
        {
            _log.Warn("Install", "Packages missing from manifest: " + string.Join(", ", missing));
        }

        var result = await _updater.InstallPackagesAsync(packages, progress, cancellationToken).ConfigureAwait(false);
        if (result.Success)
        {
            await _settings.UpdateAsync(s =>
            {
                s.EnabledComponents = new HashSet<string>(selected, StringComparer.OrdinalIgnoreCase);
            }, cancellationToken).ConfigureAwait(false);
        }

        return result;
    }

    public async Task<UpdateApplyResult> RemoveDeselectedPackagesAsync(
        IEnumerable<string> selectedComponents,
        CancellationToken cancellationToken = default)
    {
        var keepPackages = new HashSet<string>(
            CodecCatalog.GetPackageIds(selectedComponents), StringComparer.OrdinalIgnoreCase);
        var installed = _state.Current;
        var removePackages = installed.Packages.Keys
            .Where(id => !keepPackages.Contains(id))
            .ToArray();

        if (removePackages.Length == 0)
        {
            return new UpdateApplyResult(true, false, "No obsolete packages to remove.", [], DateTimeOffset.Now);
        }

        var files = removePackages
            .SelectMany(id => installed.Packages[id].Files.Keys)
            .ToArray();

        return await _updater.UninstallPackagesAsync(removePackages, files, cancellationToken: cancellationToken)
            .ConfigureAwait(false);
    }

    private string AppPathsTrustedKey => Path.Combine(
        Path.GetDirectoryName(typeof(CodecInstallService).Assembly.Location) ?? AppContext.BaseDirectory,
        "Manifest", "manifest_public_key.pem");
}
