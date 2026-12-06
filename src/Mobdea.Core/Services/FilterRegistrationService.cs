using Microsoft.Win32;
using Mobdea.Core.Infrastructure;
using Mobdea.Core.Models;

namespace Mobdea.Core.Services;

public sealed record DirectShowFilterDefinition(
    string Id,
    string DisplayNameKey,
    string FileName,
    Guid? Clsid,
    bool Required);

public sealed record DirectShowFilterStatus(
    DirectShowFilterDefinition Definition,
    string ExpectedPath,
    bool FileExists,
    bool Registered,
    string? RegisteredPath);

/// <summary>
/// Registration and verification for DirectShow codec binaries. Registration is
/// performed by the elevated helper; verification always reads HKCR back.
/// </summary>
public sealed class FilterRegistrationService
{
    public static readonly IReadOnlyList<DirectShowFilterDefinition> KnownFilters =
    [
        new("lav-splitter", "Codec.LavSplitter.Name", "LAVSplitter.ax",
            Guid.Parse("171252A0-8820-4AFE-9DF8-5C92B2D66B04"), true),
        new("lav-video", "Codec.LavVideo.Name", "LAVVideo.ax",
            Guid.Parse("EE30215D-164F-4A92-A4EB-9D4C13390F9F"), true),
        new("lav-audio", "Codec.LavAudio.Name", "LAVAudio.ax",
            Guid.Parse("E8E73B6B-4CB3-44A4-BE99-4F7BCB96E491"), true),
        new("mpc-video-renderer", "Codec.MpcRenderer.Name", "MpcVideoRenderer64.ax", null, false)
    ];

    private readonly AppPaths _paths;
    private readonly Log _log;
    private readonly ElevationService _elevation;

    public FilterRegistrationService(AppPaths paths, Log log, ElevationService elevation)
    {
        _paths = paths;
        _log = log;
        _elevation = elevation;
    }

    public string FilterDirectory => Path.Combine(_paths.CodecsRoot, "x64");

    public IReadOnlyList<DirectShowFilterStatus> Inspect()
    {
        var results = new List<DirectShowFilterStatus>();
        foreach (var definition in KnownFilters)
        {
            var path = Path.Combine(FilterDirectory, definition.FileName);
            var (registered, registeredPath) = definition.Clsid is null
                ? (false, null)
                : InspectClsid(definition.Clsid.Value);
            results.Add(new DirectShowFilterStatus(
                definition, path, File.Exists(path), registered, registeredPath));
        }
        return results;
    }

    public async Task<ElevatedResult> RegisterAsync(
        IEnumerable<string> files,
        CancellationToken cancellationToken = default)
    {
        var operations = files
            .Where(File.Exists)
            .Where(IsFilterBinary)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(file => new ElevatedOperation
            {
                Type = "register-filter",
                Parameters = new Dictionary<string, string?> { ["path"] = file }
            })
            .ToArray();

        return await _elevation.ExecuteAsync("Register DirectShow filters", operations, cancellationToken)
            .ConfigureAwait(false);
    }

    public async Task<ElevatedResult> UnregisterAsync(
        IEnumerable<string> files,
        CancellationToken cancellationToken = default)
    {
        var operations = files
            .Where(File.Exists)
            .Where(IsFilterBinary)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(file => new ElevatedOperation
            {
                Type = "unregister-filter",
                Parameters = new Dictionary<string, string?> { ["path"] = file }
            })
            .ToArray();

        return await _elevation.ExecuteAsync("Unregister DirectShow filters", operations, cancellationToken)
            .ConfigureAwait(false);
    }

    public async Task<(bool Registered, string? Path)> EnsureRegisteredAsync(
        string file,
        CancellationToken cancellationToken = default)
    {
        var definition = KnownFilters.FirstOrDefault(f =>
            string.Equals(f.FileName, Path.GetFileName(file), StringComparison.OrdinalIgnoreCase));
        if (definition?.Clsid is { } clsid)
        {
            var (registered, path) = InspectClsid(clsid);
            if (registered && path is not null &&
                string.Equals(Path.GetFullPath(path), Path.GetFullPath(file), StringComparison.OrdinalIgnoreCase))
            {
                return (true, path);
            }
        }

        var result = await RegisterAsync([file], cancellationToken).ConfigureAwait(false);
        if (!result.Success)
        {
            _log.Warn("DirectShow", $"Registration failed for {file}: {result.Error}");
            return (false, null);
        }

        if (definition?.Clsid is { } verifyClsid)
        {
            return InspectClsid(verifyClsid);
        }

        return (File.Exists(file), file);
    }

    public static (bool Registered, string? Path) InspectClsid(Guid clsid)
    {
        try
        {
            using var key = Registry.ClassesRoot.OpenSubKey(
                $@"CLSID\{{{clsid.ToString().ToUpperInvariant()}}}\InprocServer32");
            var value = key?.GetValue(null) as string;
            return (!string.IsNullOrWhiteSpace(value), value);
        }
        catch
        {
            return (false, null);
        }
    }

    private static bool IsFilterBinary(string file)
    {
        var extension = Path.GetExtension(file);
        return extension.Equals(".ax", StringComparison.OrdinalIgnoreCase) ||
               extension.Equals(".dll", StringComparison.OrdinalIgnoreCase);
    }
}
