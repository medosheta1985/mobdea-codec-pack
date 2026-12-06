using System.Runtime.InteropServices;
using System.Diagnostics;
using Microsoft.Win32;
using Mobdea.Core.Infrastructure;
using Mobdea.Core.Models;

namespace Mobdea.Core.Services;

/// <summary>
/// Per-user file association registration. Windows 10+ protects the final
/// UserChoice hash, so we register the app and its ProgId as an available
/// handler and never attempt to bypass the OS default-app consent.
/// </summary>
public sealed class FileAssociationService
{
    private readonly AppPaths _paths;
    private readonly Log _log;

    public FileAssociationService(AppPaths paths, Log log)
    {
        _paths = paths;
        _log = log;
    }

    public IReadOnlyList<string> GetRegisteredExtensions()
    {
        var result = new List<string>();
        foreach (var association in FileAssociationCatalog.All)
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey($@"Software\Classes\{association.Extension}");
                if (string.Equals(key?.GetValue(null) as string, FileAssociationCatalog.ProgId,
                        StringComparison.OrdinalIgnoreCase))
                {
                    result.Add(association.Extension);
                }
            }
            catch { }
        }
        return result;
    }

    public Task RegisterAsync(IEnumerable<string> extensions, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var selected = new HashSet<string>(extensions, StringComparer.OrdinalIgnoreCase);
        var player = _paths.PlayerExecutable;
        if (!File.Exists(player))
        {
            throw new FileNotFoundException("Mobdea.exe was not found; file associations require the player.", player);
        }

        var command = $"\"{player}\" \"%1\"";
        using (var progId = Registry.CurrentUser.CreateSubKey($@"Software\Classes\{FileAssociationCatalog.ProgId}", writable: true))
        {
            progId.SetValue(null, "Mobdea Media File");
            progId.SetValue("FriendlyTypeName", "Mobdea Media File");
            using var icon = progId.CreateSubKey("DefaultIcon");
            icon.SetValue(null, $"\"{player}\",0");
            using var shell = progId.CreateSubKey(@"shell\open");
            shell.SetValue(null, "Play with Mobdea");
            using var openCommand = shell.CreateSubKey("command");
            openCommand.SetValue(null, command);
        }

        using (var app = Registry.CurrentUser.CreateSubKey(@"Software\Classes\Applications\Mobdea.exe", writable: true))
        {
            app.SetValue("FriendlyAppName", "Mobdea Player");
            app.SetValue("ApplicationCompany", "Mobdea");
            app.SetValue("ApplicationName", "Mobdea Player");
            using var supported = app.CreateSubKey("SupportedTypes", writable: true);
            using var appShell = app.CreateSubKey(@"shell\open\command", writable: true);
            appShell.SetValue(null, command);

            foreach (var extension in selected)
            {
                supported.SetValue(extension, "");
            }
        }

        using (var capabilities = Registry.CurrentUser.CreateSubKey(@"Software\Mobdea\Capabilities", writable: true))
        {
            capabilities.SetValue("ApplicationName", "Mobdea Player");
            capabilities.SetValue("ApplicationDescription", "Ultra-fast player included with Mobdea Codec Pack");
            using var associations = capabilities.CreateSubKey("FileAssociations", writable: true);
            foreach (var association in FileAssociationCatalog.All.Where(a => selected.Contains(a.Extension)))
            {
                associations.SetValue(association.Extension, FileAssociationCatalog.ProgId);
            }
        }

        using (var registered = Registry.CurrentUser.CreateSubKey(@"Software\RegisteredApplications", writable: true))
        {
            registered.SetValue("Mobdea Codec Pack", @"Software\Mobdea\Capabilities");
        }

        foreach (var association in FileAssociationCatalog.All.Where(a => selected.Contains(a.Extension)))
        {
            var extPath = $@"Software\Classes\{association.Extension}";
            using var ext = Registry.CurrentUser.CreateSubKey(extPath, writable: true);
            var currentDefault = ext.GetValue(null) as string;
            if (string.IsNullOrWhiteSpace(currentDefault))
            {
                ext.SetValue(null, FileAssociationCatalog.ProgId);
            }

            if (!string.IsNullOrWhiteSpace(association.ContentType) &&
                string.IsNullOrWhiteSpace(ext.GetValue("Content Type") as string))
            {
                ext.SetValue("Content Type", association.ContentType);
            }

            using var openWith = ext.CreateSubKey("OpenWithProgids", writable: true);
            openWith.SetValue(FileAssociationCatalog.ProgId, Array.Empty<byte>(), RegistryValueKind.Binary);
        }

        ShellNotifications.NotifyAssociationsChanged();
        _log.Info("Associations", $"Registered {selected.Count} extension(s) as an available Mobdea handler.");
        return Task.CompletedTask;
    }

    public Task UnregisterAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            Registry.CurrentUser.DeleteSubKeyTree($@"Software\Classes\{FileAssociationCatalog.ProgId}", throwOnMissingSubKey: false);
            Registry.CurrentUser.DeleteSubKeyTree(@"Software\Classes\Applications\Mobdea.exe", throwOnMissingSubKey: false);
            Registry.CurrentUser.DeleteSubKeyTree(@"Software\Mobdea\Capabilities", throwOnMissingSubKey: false);

            using (var registered = Registry.CurrentUser.OpenSubKey(@"Software\RegisteredApplications", writable: true))
            {
                registered?.DeleteValue("Mobdea Codec Pack", throwOnMissingValue: false);
            }

            foreach (var association in FileAssociationCatalog.All)
            {
                using var ext = Registry.CurrentUser.OpenSubKey($@"Software\Classes\{association.Extension}", writable: true);
                if (ext is null) continue;
                if (string.Equals(ext.GetValue(null) as string, FileAssociationCatalog.ProgId,
                        StringComparison.OrdinalIgnoreCase))
                {
                    ext.DeleteValue("", throwOnMissingValue: false);
                }
                using var openWith = ext.OpenSubKey("OpenWithProgids", writable: true);
                openWith?.DeleteValue(FileAssociationCatalog.ProgId, throwOnMissingValue: false);
            }

            ShellNotifications.NotifyAssociationsChanged();
            _log.Info("Associations", "Mobdea file association registrations removed.");
        }
        catch (Exception ex)
        {
            _log.Error("Associations", ex);
            throw;
        }

        return Task.CompletedTask;
    }
}

/// <summary>
/// Registers thumbnail/property handlers (Icaros) that ship as .dll files in
/// Codecs\Thumbnails. Registration itself is elevated; this class only builds
/// the operations and tells Explorer to refresh.
/// </summary>
public sealed class ThumbnailProviderService
{
    private readonly AppPaths _paths;
    private readonly Log _log;
    private readonly ElevationService _elevation;

    public ThumbnailProviderService(AppPaths paths, Log log, ElevationService elevation)
    {
        _paths = paths;
        _log = log;
        _elevation = elevation;
    }

    // Only shell-extension entry points may be registered. Icaros ships FFmpeg
    // dependency DLLs in the same folder; blindly regsvr32-ing every DLL is
    // noisy and can fail the whole operation.
    private static readonly string[] KnownHandlerNames =
    [
        "IcarosThumbnailProvider.dll",
        "IcarosPropertyHandler.dll",
        "IcarosShellProp64.dll"
    ];

    public string ThumbnailDirectory => Path.Combine(_paths.CodecsRoot, "Thumbnails");
    public string IcarosConfigPath => Path.Combine(_paths.InstallRoot, "Tools", "Icaros", "IcarosConfig.exe");

    public IReadOnlyList<string> FindHandlers() =>
        Directory.Exists(ThumbnailDirectory)
            ? KnownHandlerNames
                .Select(name => Path.Combine(ThumbnailDirectory, name))
                .Where(File.Exists)
                .ToArray()
            : [];

    public void OpenIcarosConfig()
    {
        if (!File.Exists(IcarosConfigPath))
        {
            throw new FileNotFoundException("The bundled Icaros configuration utility is missing.", IcarosConfigPath);
        }

        Process.Start(new ProcessStartInfo
        {
            FileName = IcarosConfigPath,
            WorkingDirectory = Path.GetDirectoryName(IcarosConfigPath)!,
            UseShellExecute = true,
            Verb = "runas"
        });
    }

    public async Task<ElevatedResult> SetEnabledAsync(bool enabled, CancellationToken cancellationToken = default)
    {
        var handlers = FindHandlers();
        if (handlers.Count == 0)
        {
            return new ElevatedResult
            {
                Success = false,
                Error = "No thumbnail provider binaries are installed. Enable the Icaros component first."
            };
        }

        var operations = handlers.Select(file => new ElevatedOperation
        {
            Type = enabled ? "register-filter" : "unregister-filter",
            Parameters = new Dictionary<string, string?> { ["path"] = file }
        }).ToList();

        operations.Add(new ElevatedOperation { Type = "clear-thumbnail-cache" });

        var result = await _elevation.ExecuteAsync(
            enabled ? "Enable Explorer thumbnails" : "Disable Explorer thumbnails",
            operations, cancellationToken).ConfigureAwait(false);

        if (result.Success)
        {
            _log.Info("Thumbnails", enabled ? "Thumbnail providers registered." : "Thumbnail providers unregistered.");
            ShellNotifications.NotifyAssociationsChanged();
        }

        return result;
    }
}

internal static class ShellNotifications
{
    private const uint ShcneAssocChanged = 0x08000000;
    private const uint ShcneUpdateItem = 0x00002000;

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern void SHChangeNotify(uint eventId, uint flags, IntPtr item1, IntPtr item2);

    public static void NotifyAssociationsChanged()
    {
        try
        {
            SHChangeNotify(ShcneAssocChanged, 0x0000, IntPtr.Zero, IntPtr.Zero);
            SHChangeNotify(ShcneUpdateItem, 0x0000, IntPtr.Zero, IntPtr.Zero);
        }
        catch
        {
            // Explorer refresh is advisory.
        }
    }
}
