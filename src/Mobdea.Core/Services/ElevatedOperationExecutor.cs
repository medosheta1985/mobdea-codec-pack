using System.Diagnostics;
using System.Globalization;
using Microsoft.Win32;
using Mobdea.Core.Infrastructure;
using Mobdea.Core.Models;

namespace Mobdea.Core.Services;

/// <summary>
/// Executes a constrained allowlist of privileged operations. This type is
/// shared by the app (when already elevated) and Mobdea.Elevated.exe.
/// File destinations, registry keys, services and task names are validated.
/// </summary>
public sealed class ElevatedOperationExecutor
{
    private static readonly string[] RegistryKeyAllowlist =
    [
        @"SOFTWARE\Mobdea",
        @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\MobdeaCodecPack",
        @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\{8C2D1E20-9F51-4A62-9C5D-31DE8B2D6F11}_is1",
        @"SOFTWARE\LAV",
        @"SOFTWARE\RegisteredApplications"
    ];

    private static readonly string[] ServiceAllowlist =
    [
        "Audiosrv", "AudioEndpointBuilder", "ShellHWDetection"
    ];

    private readonly AppPaths _paths;
    private readonly Log _log;
    private readonly string _installRoot;

    public ElevatedOperationExecutor(AppPaths paths, Log log)
    {
        _paths = paths;
        _log = log;
        _installRoot = Path.GetFullPath(paths.InstallRoot)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
    }

    public async Task<ElevatedResult> ExecuteAsync(ElevatedRequest request, CancellationToken cancellationToken = default)
    {
        var result = new ElevatedResult { Success = true };
        var isElevated = ElevationService.IsAdministrator;
        result.Log.Add(Entry("Info", $"Starting '{request.Title}' (elevated={isElevated})."));

        if (!isElevated)
        {
            return new ElevatedResult
            {
                Success = false,
                ExitCode = 5,
                Error = "Administrator privileges are required.",
                Log = result.Log
            };
        }

        foreach (var operation in request.Operations)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                await ExecuteOneAsync(operation, result.Log, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                _log.Error("ElevatedOp", ex);
                result.Log.Add(Entry("Error", $"{operation.Type}: {ex.Message}"));
                return new ElevatedResult
                {
                    Success = false,
                    ExitCode = 1,
                    Error = $"{operation.Type}: {ex.Message}",
                    Log = result.Log
                };
            }
        }

        result.Log.Add(Entry("Info", "All elevated operations completed."));
        return new ElevatedResult
        {
            Success = true,
            ExitCode = 0,
            Log = result.Log,
            CompletedAt = DateTimeOffset.Now
        };
    }

    private async Task ExecuteOneAsync(
        ElevatedOperation operation,
        List<ElevatedLogEntry> log,
        CancellationToken cancellationToken)
    {
        var p = operation.Parameters;
        switch (operation.Type.ToLowerInvariant())
        {
            case "copy-file":
                CopyFile(p, log);
                break;
            case "replace-file":
                ReplaceFile(p, log);
                break;
            case "delete-file":
                DeleteFile(p, log);
                break;
            case "register-filter":
                await RegisterFilterAsync(RequireTarget(p, "path"), true, log, cancellationToken).ConfigureAwait(false);
                break;
            case "unregister-filter":
                await RegisterFilterAsync(RequireTarget(p, "path"), false, log, cancellationToken).ConfigureAwait(false);
                break;
            case "set-registry":
                SetRegistry(p, log);
                break;
            case "delete-registry-key":
                DeleteRegistryKey(p, log);
                break;
            case "restart-service":
                await RestartServiceAsync(p, log, cancellationToken).ConfigureAwait(false);
                break;
            case "create-update-task":
                await CreateOrDeleteTaskAsync(create: true, log, cancellationToken).ConfigureAwait(false);
                break;
            case "delete-update-task":
                await CreateOrDeleteTaskAsync(create: false, log, cancellationToken).ConfigureAwait(false);
                break;
            case "clear-thumbnail-cache":
                ClearThumbnailCache(log);
                break;
            default:
                throw new InvalidOperationException($"Operation '{operation.Type}' is not allowed.");
        }
    }

    private void CopyFile(Dictionary<string, string?> p, List<ElevatedLogEntry> log)
    {
        var source = Require(p, "source");
        var target = RequireTarget(p, "target");
        var overwrite = !p.TryGetValue("overwrite", out var o) || !string.Equals(o, "false", StringComparison.OrdinalIgnoreCase);

        if (!File.Exists(source))
        {
            throw new FileNotFoundException("Source file not found.", source);
        }

        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        File.Copy(source, target, overwrite);
        log.Add(Entry("Info", $"Copied {Path.GetFileName(source)} -> {target}"));
    }

    private void ReplaceFile(Dictionary<string, string?> p, List<ElevatedLogEntry> log)
    {
        var source = Require(p, "source");
        var target = RequireTarget(p, "target");
        var backup = RequireTarget(p, "backup");

        if (!File.Exists(source)) throw new FileNotFoundException("Source file not found.", source);
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        Directory.CreateDirectory(Path.GetDirectoryName(backup)!);

        if (File.Exists(target))
        {
            if (File.Exists(backup)) File.Delete(backup);
            File.Replace(source, target, backup, ignoreMetadataErrors: true);
        }
        else
        {
            File.Move(source, target);
        }

        log.Add(Entry("Info", $"Replaced {target} (backup: {backup})"));
    }

    private void DeleteFile(Dictionary<string, string?> p, List<ElevatedLogEntry> log)
    {
        var target = RequireTarget(p, "path");
        if (File.Exists(target))
        {
            File.Delete(target);
            log.Add(Entry("Info", $"Deleted {target}"));
        }
    }

    private async Task RegisterFilterAsync(
        string path,
        bool register,
        List<ElevatedLogEntry> log,
        CancellationToken cancellationToken)
    {
        if (!File.Exists(path))
        {
            throw new FileNotFoundException("Filter binary not found.", path);
        }

        var extension = Path.GetExtension(path);
        if (!extension.Equals(".ax", StringComparison.OrdinalIgnoreCase) &&
            !extension.Equals(".dll", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Only .ax and .dll filters can be registered.");
        }

        var regsvr = Path.Combine(Environment.SystemDirectory, "regsvr32.exe");
        var args = register ? new[] { "/s", path } : new[] { "/u", "/s", path };
        var result = await ProcessRunner.RunAsync(regsvr, args, TimeSpan.FromMinutes(2), cancellationToken: cancellationToken)
            .ConfigureAwait(false);

        // regsvr32 often returns 0 even when a filter rejects DllRegisterServer.
        // Callers verify the CLSID afterwards; the return code is still logged.
        if (result.ExitCode != 0 && !result.TimedOut)
        {
            throw new InvalidOperationException(
                $"regsvr32 exited with {result.ExitCode}: {result.Combined}");
        }

        log.Add(Entry("Info", $"{(register ? "Registered" : "Unregistered")} {path}"));
    }

    private void SetRegistry(Dictionary<string, string?> p, List<ElevatedLogEntry> log)
    {
        var hive = Require(p, "hive");
        var keyPath = Require(p, "key");
        var name = Require(p, "name");
        var kind = Require(p, "kind");
        var value = p.GetValueOrDefault("value") ?? "";

        if (!RegistryKeyAllowlist.Any(k =>
                keyPath.Equals(k, StringComparison.OrdinalIgnoreCase) ||
                keyPath.StartsWith(k + "\\", StringComparison.OrdinalIgnoreCase)))
        {
            throw new InvalidOperationException($"Registry key '{keyPath}' is not allowlisted.");
        }

        using var root = hive.ToUpperInvariant() switch
        {
            "HKLM" or "HKEY_LOCAL_MACHINE" => Registry.LocalMachine,
            "HKCU" or "HKEY_CURRENT_USER" => Registry.CurrentUser,
            _ => throw new InvalidOperationException("Only HKLM and HKCU are supported.")
        };

        using var key = root.CreateSubKey(keyPath, writable: true)
            ?? throw new InvalidOperationException("Registry key could not be opened.");

        switch (kind.ToLowerInvariant())
        {
            case "string":
                key.SetValue(name, value, RegistryValueKind.String);
                break;
            case "expandstring":
                key.SetValue(name, value, RegistryValueKind.ExpandString);
                break;
            case "dword":
                key.SetValue(name, int.Parse(value, CultureInfo.InvariantCulture), RegistryValueKind.DWord);
                break;
            case "qword":
                key.SetValue(name, long.Parse(value, CultureInfo.InvariantCulture), RegistryValueKind.QWord);
                break;
            case "binary":
                key.SetValue(name, Convert.FromHexString(value), RegistryValueKind.Binary);
                break;
            default:
                throw new InvalidOperationException($"Unsupported registry kind '{kind}'.");
        }

        log.Add(Entry("Info", $"Set {hive}\\{keyPath}\\{name}"));
    }

    private void DeleteRegistryKey(Dictionary<string, string?> p, List<ElevatedLogEntry> log)
    {
        var hive = Require(p, "hive");
        var keyPath = Require(p, "key");

        if (!RegistryKeyAllowlist.Any(k =>
                keyPath.Equals(k, StringComparison.OrdinalIgnoreCase) ||
                keyPath.StartsWith(k + "\\", StringComparison.OrdinalIgnoreCase)))
        {
            throw new InvalidOperationException($"Registry key '{keyPath}' is not allowlisted.");
        }

        using var root = hive.ToUpperInvariant() switch
        {
            "HKLM" or "HKEY_LOCAL_MACHINE" => Registry.LocalMachine,
            "HKCU" or "HKEY_CURRENT_USER" => Registry.CurrentUser,
            _ => throw new InvalidOperationException("Only HKLM and HKCU are supported.")
        };

        root.DeleteSubKeyTree(keyPath, throwOnMissingSubKey: false);
        log.Add(Entry("Info", $"Deleted registry tree {hive}\\{keyPath}"));
    }

    private async Task RestartServiceAsync(
        Dictionary<string, string?> p,
        List<ElevatedLogEntry> log,
        CancellationToken cancellationToken)
    {
        var service = Require(p, "name");
        if (!ServiceAllowlist.Contains(service, StringComparer.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException($"Service '{service}' is not allowlisted.");
        }

        var sc = Path.Combine(Environment.SystemDirectory, "sc.exe");
        var stop = await ProcessRunner.RunAsync(sc, ["stop", service], TimeSpan.FromSeconds(45), cancellationToken: cancellationToken)
            .ConfigureAwait(false);
        var start = await ProcessRunner.RunAsync(sc, ["start", service], TimeSpan.FromSeconds(45), cancellationToken: cancellationToken)
            .ConfigureAwait(false);
        log.Add(Entry("Info", $"Restarted service {service}. stop={stop.ExitCode}, start={start.ExitCode}"));
    }

    private async Task CreateOrDeleteTaskAsync(
        bool create,
        List<ElevatedLogEntry> log,
        CancellationToken cancellationToken)
    {
        var updater = _paths.UpdaterExecutable;
        if (create && !File.Exists(updater))
        {
            throw new FileNotFoundException("Updater executable not found.", updater);
        }

        var schtasks = Path.Combine(Environment.SystemDirectory, "schtasks.exe");
        var args = create
            ? new[]
            {
                "/Create", "/F", "/TN", @"Mobdea\CodecAutoUpdate",
                "/TR", $"\"{updater}\" --silent",
                "/SC", "DAILY", "/ST", "12:00", "/RL", "HIGHEST"
            }
            :
            ["/Delete", "/F", "/TN", @"Mobdea\CodecAutoUpdate"];

        var result = await ProcessRunner.RunAsync(schtasks, args, TimeSpan.FromSeconds(60), cancellationToken: cancellationToken)
            .ConfigureAwait(false);
        if (!result.Success && create)
        {
            throw new InvalidOperationException($"Task Scheduler update agent could not be configured: {result.Combined}");
        }

        log.Add(Entry("Info", $"{(create ? "Created" : "Deleted")} scheduled update task ({result.ExitCode})."));
    }

    private void ClearThumbnailCache(List<ElevatedLogEntry> log)
    {
        var explorerCache = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Microsoft", "Windows", "Explorer");
        if (!Directory.Exists(explorerCache))
        {
            log.Add(Entry("Info", "Thumbnail cache directory not present."));
            return;
        }

        var removed = 0;
        foreach (var pattern in new[] { "thumbcache_*.db", "iconcache_*.db" })
        {
            foreach (var file in Directory.EnumerateFiles(explorerCache, pattern, SearchOption.TopDirectoryOnly))
            {
                try
                {
                    File.Delete(file);
                    removed++;
                }
                catch { }
            }
        }

        log.Add(Entry("Info", $"Cleared {removed} thumbnail/icon cache file(s)."));
    }

    private string RequireTarget(Dictionary<string, string?> parameters, string name)
    {
        var value = Require(parameters, name);
        var target = Path.GetFullPath(value);
        if (!SafePath.IsUnderRoot(_installRoot, target))
        {
            throw new InvalidOperationException($"Destination '{target}' is outside the Mobdea install root.");
        }
        return target;
    }

    private static string Require(Dictionary<string, string?> parameters, string name)
    {
        if (!parameters.TryGetValue(name, out var value) || string.IsNullOrWhiteSpace(value))
        {
            throw new ArgumentException($"Missing parameter '{name}'.");
        }
        return value;
    }

    private static ElevatedLogEntry Entry(string level, string message) =>
        new(DateTimeOffset.Now, level, message);
}
