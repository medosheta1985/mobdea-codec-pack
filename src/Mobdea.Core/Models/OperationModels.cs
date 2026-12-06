namespace Mobdea.Core.Models;

/// <summary>
/// Serializable request consumed by Mobdea.Elevated. Never include secrets:
/// the request is written to a user-readable temp file and deleted afterwards.
/// </summary>
public sealed class ElevatedRequest
{
    public int SchemaVersion { get; init; } = 1;
    public string Title { get; init; } = "Mobdea elevated operation";
    public string? RequestId { get; init; }
    public IReadOnlyList<ElevatedOperation> Operations { get; init; } = [];
}

public sealed class ElevatedOperation
{
    public required string Type { get; init; }
    public Dictionary<string, string?> Parameters { get; init; } = new(StringComparer.OrdinalIgnoreCase);
}

public sealed class ElevatedResult
{
    public bool Success { get; init; }
    public int ExitCode { get; init; }
    public string? Error { get; init; }
    public DateTimeOffset CompletedAt { get; init; } = DateTimeOffset.Now;
    public List<ElevatedLogEntry> Log { get; init; } = [];
}

public sealed record ElevatedLogEntry(DateTimeOffset At, string Level, string Message);
