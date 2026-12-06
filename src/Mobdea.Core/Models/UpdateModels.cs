namespace Mobdea.Core.Models;

public enum UpdatePolicy
{
    SilentBackground,
    NotifyBeforeInstall,
    ManualOnly
}

public enum UpdateSeverity
{
    Normal,
    Security,
    Critical
}

public sealed record PackageUpdate(
    string PackageId,
    string Name,
    string? FromVersion,
    string Version,
    int FileCount,
    long DownloadBytes,
    string? ReleaseNotesUrl,
    bool IsNewInstall,
    UpdateSeverity Severity = UpdateSeverity.Normal)
{
    public string VersionTransition => IsNewInstall ? Version : $"{FromVersion} → {Version}";
}

public sealed record UpdateCheckResult(
    DateTimeOffset CheckedAt,
    Uri ManifestUri,
    CodecManifest Manifest,
    IReadOnlyList<PackageUpdate> Updates,
    string? Error = null)
{
    public bool Succeeded => Error is null;
    public bool HasUpdates => Updates.Count > 0;
    public long TotalDownloadBytes => Updates.Sum(u => u.DownloadBytes);
}

public sealed record UpdateDownloadProgress(
    string PackageId,
    string FileName,
    long BytesReceived,
    long? TotalBytes,
    int FileIndex,
    int FileCount)
{
    public double? Fraction => TotalBytes is > 0 ? (double)BytesReceived / TotalBytes.Value : null;
}

public sealed record UpdateApplyResult(
    bool Success,
    bool RebootRequired,
    string Message,
    IReadOnlyList<string> Log,
    DateTimeOffset CompletedAt)
{
    public static UpdateApplyResult Failed(string message, IReadOnlyList<string>? log = null) =>
        new(false, false, message, log ?? [], DateTimeOffset.Now);
}

public sealed record ManifestSignatureOptions(
    bool Required,
    string? PublicKeyPem,
    string? KeyId = null);
