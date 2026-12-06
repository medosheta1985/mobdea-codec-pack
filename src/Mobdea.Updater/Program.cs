using Mobdea.Core.Infrastructure;
using Mobdea.Core.Models;
using Mobdea.Core.Services;

namespace Mobdea.Updater;

internal static class Program
{
    private static async Task<int> Main(string[] args)
    {
        var silent = args.Contains("--silent", StringComparer.OrdinalIgnoreCase);
        var checkOnly = args.Contains("--check", StringComparer.OrdinalIgnoreCase);
        var force = args.Contains("--force", StringComparer.OrdinalIgnoreCase);

        var paths = new AppPaths(AppContext.BaseDirectory);
        paths.EnsureUserDirectories();
        using var log = new Log(Path.Combine(paths.LogsRoot, "updater.log"));
        var settings = new SettingsService(paths, log);
        await settings.LoadAsync().ConfigureAwait(false);

        var manifestUrl = GetArg(args, "--manifest-url");
        if (!string.IsNullOrWhiteSpace(manifestUrl))
        {
            await settings.UpdateAsync(s => s.ManifestUrl = manifestUrl).ConfigureAwait(false);
        }

        var state = new InstallationStateStore(paths, log);
        await state.LoadAsync().ConfigureAwait(false);
        var elevation = new ElevationService(paths, log);
        var manifestService = new CodecManifestService(paths, log);
        var filters = new FilterRegistrationService(paths, log, elevation);
        var updater = new CodecUpdaterService(paths, log, settings, state, manifestService, elevation, filters);

        try
        {
            if (silent && settings.Current.UpdatePolicy == UpdatePolicy.ManualOnly && !force)
            {
                log.Info("Updater", "Silent run skipped: update policy is manual.");
                return 0;
            }

            var check = await updater.CheckForUpdatesAsync().ConfigureAwait(false);
            if (!check.Succeeded)
            {
                log.Error("Updater", check.Error ?? "Update check failed.");
                Console.Error.WriteLine(check.Error);
                return 3;
            }

            if (!check.HasUpdates)
            {
                log.Info("Updater", "Everything is up to date.");
                if (!silent) Console.WriteLine("Everything is up to date.");
                return 0;
            }

            foreach (var update in check.Updates)
            {
                log.Info("Updater", $"{update.Name} {update.VersionTransition} ({update.DownloadBytes:N0} bytes)");
                if (!silent)
                {
                    Console.WriteLine($"{update.Name}: {update.VersionTransition} · {update.DownloadBytes:N0} bytes");
                }
            }

            if (checkOnly)
            {
                return 2;
            }

            if (silent && settings.Current.UpdatePolicy != UpdatePolicy.SilentBackground && !force)
            {
                log.Info("Updater", "Update found; notification policy leaves installation to the UI.");
                return 2;
            }

            var progress = new Progress<UpdateDownloadProgress>(p =>
            {
                if (!silent && p.Fraction is { } fraction)
                {
                    Console.WriteLine($"{p.FileName}: {fraction:P0} ({p.FileIndex + 1}/{p.FileCount})");
                }
            });

            var result = await updater.ApplyUpdatesAsync(check, progress).ConfigureAwait(false);
            foreach (var line in result.Log)
            {
                log.Info("Updater", line);
            }

            if (!silent)
            {
                Console.WriteLine(result.Message);
            }

            return result.Success ? 0 : 4;
        }
        catch (Exception ex)
        {
            log.Error("Updater", ex);
            if (!silent) Console.Error.WriteLine(ex.Message);
            return 5;
        }
    }

    private static string? GetArg(string[] args, string name)
    {
        for (var i = 0; i < args.Length - 1; i++)
        {
            if (string.Equals(args[i], name, StringComparison.OrdinalIgnoreCase))
            {
                return args[i + 1];
            }
        }
        return null;
    }
}
