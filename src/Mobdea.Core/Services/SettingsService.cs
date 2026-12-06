using Mobdea.Core.Infrastructure;
using Mobdea.Core.Models;

namespace Mobdea.Core.Services;

public sealed class SettingsService
{
    private readonly AppPaths _paths;
    private readonly Log _log;
    private readonly SemaphoreSlim _writeGate = new(1, 1);
    private AppSettings _current;

    public SettingsService(AppPaths paths, Log log)
    {
        _paths = paths;
        _log = log;
        _current = AppSettings.CreateDefault();
    }

    public AppSettings Current => _current;
    public event EventHandler<AppSettings>? Changed;

    public async Task<AppSettings> LoadAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            var loaded = await JsonFileStore.ReadAsync<AppSettings>(
                _paths.SettingsFile, JsonDefaults.State, cancellationToken).ConfigureAwait(false);

            if (loaded is not null)
            {
                _current = Normalize(loaded);
            }
        }
        catch (Exception ex)
        {
            _log.Error("Settings", ex);
            _current = AppSettings.CreateDefault();
        }

        return _current;
    }

    public async Task SaveAsync(AppSettings settings, CancellationToken cancellationToken = default)
    {
        _current = Normalize(settings);
        await _writeGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await JsonFileStore.WriteAtomicAsync(
                _paths.SettingsFile, _current, JsonDefaults.State, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _writeGate.Release();
        }

        Changed?.Invoke(this, _current);
    }

    public async Task UpdateAsync(Action<AppSettings> mutate, CancellationToken cancellationToken = default)
    {
        var copy = _current.Clone();
        mutate(copy);
        await SaveAsync(copy, cancellationToken).ConfigureAwait(false);
    }

    private static AppSettings Normalize(AppSettings settings)
    {
        if (string.IsNullOrWhiteSpace(settings.Language))
        {
            settings.Language = "ar";
        }

        if (settings.UpdateCheckIntervalHours is < 1 or > 720)
        {
            settings.UpdateCheckIntervalHours = 24;
        }

        if (settings.PlayerHudTimeoutSeconds is < 0 or > 30)
        {
            settings.PlayerHudTimeoutSeconds = 3;
        }

        if (double.IsNaN(settings.PlayerSubtitlePosition) ||
            settings.PlayerSubtitlePosition is < 0 or > 100)
        {
            settings.PlayerSubtitlePosition = 100;
        }

        if (settings.EnabledComponents.Count == 0)
        {
            settings.EnabledComponents = new HashSet<string>(
                CodecCatalog.StandardComponentIds, StringComparer.OrdinalIgnoreCase);
        }

        return settings;
    }
}
