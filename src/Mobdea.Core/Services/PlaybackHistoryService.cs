using System.Collections.Concurrent;
using System.Text.Json;
using Mobdea.Core.Infrastructure;

namespace Mobdea.Core.Services;

public sealed record PlaybackHistoryEntry(
    double PositionSeconds,
    double DurationSeconds,
    DateTimeOffset LastPlayedUtc);

public sealed record PlaybackHistoryRecord(string Target, PlaybackHistoryEntry Entry);

/// <summary>
/// Per-user resume history. Reads and writes are serialized and the JSON file is
/// replaced atomically, so independent player windows can save concurrently
/// without losing each other's timestamps.
/// </summary>
public sealed class PlaybackHistoryService
{
    private const double MinimumResumeSeconds = 5;
    private const double EndGuardSeconds = 10;

    private static readonly ConcurrentDictionary<string, SemaphoreSlim> FileGates =
        new(StringComparer.OrdinalIgnoreCase);

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };

    private readonly string _historyPath;
    private readonly string _lockPath;
    private readonly Log? _log;

    public PlaybackHistoryService(AppPaths paths, Log? log = null)
        : this(paths.PlaybackHistoryFile, log)
    {
    }

    public PlaybackHistoryService(string historyPath, Log? log = null)
    {
        _historyPath = Path.GetFullPath(historyPath);
        _lockPath = _historyPath + ".lock";
        _log = log;
    }

    public string HistoryPath => _historyPath;

    public async Task<PlaybackHistoryEntry?> GetAsync(string target, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(target)) return null;
        var gate = GetGate();
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await using var fileLock = await AcquireFileLockAsync(cancellationToken).ConfigureAwait(false);
            var entries = await ReadUnlockedAsync(cancellationToken).ConfigureAwait(false);
            return entries.TryGetValue(NormalizeKey(target), out var entry) ? entry : null;
        }
        finally
        {
            gate.Release();
        }
    }

    public async Task<PlaybackHistoryRecord?> GetMostRecentAsync(CancellationToken cancellationToken = default)
    {
        var gate = GetGate();
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await using var fileLock = await AcquireFileLockAsync(cancellationToken).ConfigureAwait(false);
            var entries = await ReadUnlockedAsync(cancellationToken).ConfigureAwait(false);
            var latest = entries
                .OrderByDescending(pair => pair.Value.LastPlayedUtc)
                .FirstOrDefault();
            return latest.Key is null ? null : new PlaybackHistoryRecord(latest.Key, latest.Value);
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>
    /// Returns a resume position only when it is useful: beyond the intro and
    /// before the final ten seconds.
    /// </summary>
    public async Task<double?> GetResumablePositionAsync(
        string target, double durationSeconds = 0, CancellationToken cancellationToken = default)
    {
        var entry = await GetAsync(target, cancellationToken).ConfigureAwait(false);
        if (entry is null) return null;

        var duration = durationSeconds > 0 ? durationSeconds : entry.DurationSeconds;
        if (entry.PositionSeconds <= MinimumResumeSeconds) return null;
        if (duration > 0 && entry.PositionSeconds >= duration - EndGuardSeconds) return null;
        return entry.PositionSeconds;
    }

    public Task SavePositionAsync(
        string target,
        double positionSeconds,
        double durationSeconds,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(target))
        {
            return Task.CompletedTask;
        }

        var reset = positionSeconds <= MinimumResumeSeconds ||
                    (durationSeconds > 0 && positionSeconds >= durationSeconds - EndGuardSeconds);
        return reset
            ? RemoveAsync(target, cancellationToken)
            : SetAsync(target, positionSeconds, durationSeconds, cancellationToken);
    }

    public Task ClearAsync(string target, CancellationToken cancellationToken = default) =>
        string.IsNullOrWhiteSpace(target) ? Task.CompletedTask : RemoveAsync(target, cancellationToken);

    private async Task SetAsync(
        string target, double positionSeconds, double durationSeconds, CancellationToken cancellationToken)
    {
        var gate = GetGate();
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await using var fileLock = await AcquireFileLockAsync(cancellationToken).ConfigureAwait(false);
            var entries = await ReadUnlockedAsync(cancellationToken).ConfigureAwait(false);
            entries[NormalizeKey(target)] = new PlaybackHistoryEntry(
                Math.Max(0, positionSeconds),
                Math.Max(0, durationSeconds),
                DateTimeOffset.UtcNow);
            await WriteUnlockedAsync(entries, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            gate.Release();
        }
    }

    private async Task RemoveAsync(string target, CancellationToken cancellationToken)
    {
        var gate = GetGate();
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await using var fileLock = await AcquireFileLockAsync(cancellationToken).ConfigureAwait(false);
            var entries = await ReadUnlockedAsync(cancellationToken).ConfigureAwait(false);
            if (entries.Remove(NormalizeKey(target)))
            {
                await WriteUnlockedAsync(entries, cancellationToken).ConfigureAwait(false);
            }
        }
        finally
        {
            gate.Release();
        }
    }

    private async Task<FileStream> AcquireFileLockAsync(CancellationToken cancellationToken)
    {
        var directory = Path.GetDirectoryName(_lockPath);
        if (!string.IsNullOrWhiteSpace(directory))
        {
            Directory.CreateDirectory(directory);
        }

        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                return new FileStream(
                    _lockPath,
                    FileMode.OpenOrCreate,
                    FileAccess.ReadWrite,
                    FileShare.None,
                    bufferSize: 1,
                    FileOptions.None);
            }
            catch (IOException)
            {
                await Task.Delay(25, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    private SemaphoreSlim GetGate() =>
        FileGates.GetOrAdd(_historyPath, _ => new SemaphoreSlim(1, 1));

    private async Task<Dictionary<string, PlaybackHistoryEntry>> ReadUnlockedAsync(
        CancellationToken cancellationToken)
    {
        try
        {
            if (!File.Exists(_historyPath))
            {
                return new Dictionary<string, PlaybackHistoryEntry>(StringComparer.OrdinalIgnoreCase);
            }

            await using var stream = new FileStream(
                _historyPath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.Read,
                bufferSize: 16 * 1024,
                FileOptions.Asynchronous | FileOptions.SequentialScan);
            var entries = await JsonSerializer.DeserializeAsync<Dictionary<string, PlaybackHistoryEntry>>(
                stream, JsonOptions, cancellationToken).ConfigureAwait(false);
            return entries is null
                ? new Dictionary<string, PlaybackHistoryEntry>(StringComparer.OrdinalIgnoreCase)
                : new Dictionary<string, PlaybackHistoryEntry>(entries, StringComparer.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log?.Warn("PlaybackHistory", $"Could not read {_historyPath}: {ex.Message}");
            return new Dictionary<string, PlaybackHistoryEntry>(StringComparer.OrdinalIgnoreCase);
        }
    }

    private async Task WriteUnlockedAsync(
        Dictionary<string, PlaybackHistoryEntry> entries, CancellationToken cancellationToken)
    {
        var directory = Path.GetDirectoryName(_historyPath);
        if (!string.IsNullOrWhiteSpace(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var temporary = _historyPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            await using (var stream = new FileStream(
                             temporary,
                             FileMode.CreateNew,
                             FileAccess.Write,
                             FileShare.None,
                             bufferSize: 16 * 1024,
                             FileOptions.Asynchronous | FileOptions.SequentialScan))
            {
                await JsonSerializer.SerializeAsync(stream, entries, JsonOptions, cancellationToken)
                    .ConfigureAwait(false);
                await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
            }

            File.Move(temporary, _historyPath, overwrite: true);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log?.Warn("PlaybackHistory", $"Could not write {_historyPath}: {ex.Message}");
        }
        finally
        {
            try
            {
                if (File.Exists(temporary)) File.Delete(temporary);
            }
            catch
            {
                // Best-effort temp cleanup.
            }
        }
    }

    private static string NormalizeKey(string target)
    {
        if (Uri.TryCreate(target, UriKind.Absolute, out var uri) &&
            (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps))
        {
            return uri.AbsoluteUri;
        }

        try
        {
            return Path.GetFullPath(target);
        }
        catch
        {
            return target.Trim();
        }
    }
}
