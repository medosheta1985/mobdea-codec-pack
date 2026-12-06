using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Mobdea.Core.Infrastructure;
using Mobdea.Core.Models;

namespace Mobdea.Core.Services;

public sealed class ManifestValidationException(string message) : Exception(message);

/// <summary>
/// Fetches, authenticates and validates the remote manifest. The manifest is
/// never deserialized before its detached RSA signature is checked (when
/// signature enforcement is enabled), and every file entry is validated before
/// it can reach the installer.
/// </summary>
public sealed class CodecManifestService
{
    private const int MaxManifestBytes = 4 * 1024 * 1024;
    private const int MaxSignatureBytes = 16 * 1024;
    public const string DefaultUserAgent = "Mobdea-CodecPack/1.0 (+https://github.com/mobdea/mobdea-codec-pack)";

    private readonly AppPaths _paths;
    private readonly Log _log;
    private readonly HttpClient _http;

    public CodecManifestService(AppPaths paths, Log log, HttpClient? http = null)
    {
        _paths = paths;
        _log = log;
        _http = http ?? CreateHttpClient();
    }

    public static HttpClient CreateHttpClient()
    {
        var handler = new SocketsHttpHandler
        {
            AutomaticDecompression = DecompressionMethods.All,
            ConnectTimeout = TimeSpan.FromSeconds(20),
            PooledConnectionLifetime = TimeSpan.FromMinutes(10),
            AllowAutoRedirect = true,
            MaxAutomaticRedirections = 5
        };
        var client = new HttpClient(handler) { Timeout = TimeSpan.FromMinutes(3) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd(DefaultUserAgent);
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        return client;
    }

    public async Task<CodecManifest> FetchAsync(
        string manifestUrl,
        ManifestSignatureOptions signature,
        CancellationToken cancellationToken = default)
    {
        if (!Uri.TryCreate(manifestUrl, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttps &&
             !(uri.Scheme == Uri.UriSchemeHttp && uri.IsLoopback)))
        {
            throw new ManifestValidationException("Manifest URL must use HTTPS (HTTP is allowed only for loopback development).");
        }

        var bytes = await GetBytesLimitedAsync(uri, MaxManifestBytes, cancellationToken).ConfigureAwait(false);
        byte[]? signatureBytes = null;

        if (signature.Required)
        {
            if (string.IsNullOrWhiteSpace(signature.PublicKeyPem))
            {
                throw new ManifestValidationException(
                    "Manifest signature enforcement is enabled but no trusted public key is configured.");
            }

            var signatureUri = new Uri(uri.AbsoluteUri + ".sig");
            signatureBytes = await GetBytesLimitedAsync(signatureUri, MaxSignatureBytes, cancellationToken)
                .ConfigureAwait(false);
            VerifySignature(bytes, signatureBytes, signature.PublicKeyPem);
        }

        CodecManifest? manifest;
        try
        {
            manifest = JsonSerializer.Deserialize<CodecManifest>(bytes, JsonDefaults.Manifest);
        }
        catch (JsonException ex)
        {
            throw new ManifestValidationException($"Manifest JSON is invalid: {ex.Message}");
        }

        if (manifest is null)
        {
            throw new ManifestValidationException("Manifest is empty.");
        }

        Validate(manifest);
        await CacheAsync(bytes, signatureBytes, cancellationToken).ConfigureAwait(false);
        _log.Info("Manifest", $"Loaded channel '{manifest.Channel}' with {manifest.Packages.Count} package(s).");
        return manifest;
    }

    public async Task<CodecManifest?> ReadCachedAsync(
        ManifestSignatureOptions? signature = null,
        CancellationToken cancellationToken = default)
    {
        try
        {
            if (!File.Exists(_paths.ManifestCacheFile)) return null;

            if (signature?.Required == true)
            {
                if (string.IsNullOrWhiteSpace(signature.PublicKeyPem) ||
                    !File.Exists(_paths.ManifestCacheFile + ".sig"))
                {
                    _log.Warn("Manifest", "Cached manifest has no verifiable signature; refusing offline fallback.");
                    return null;
                }

                var cachedBytes = await File.ReadAllBytesAsync(_paths.ManifestCacheFile, cancellationToken).ConfigureAwait(false);
                var cachedSignature = await File.ReadAllBytesAsync(_paths.ManifestCacheFile + ".sig", cancellationToken).ConfigureAwait(false);
                VerifySignature(cachedBytes, cachedSignature, signature.PublicKeyPem);
            }

            await using var stream = File.OpenRead(_paths.ManifestCacheFile);
            var manifest = await JsonSerializer.DeserializeAsync<CodecManifest>(stream, JsonDefaults.Manifest, cancellationToken)
                .ConfigureAwait(false);
            if (manifest is not null)
            {
                Validate(manifest);
            }
            return manifest;
        }
        catch (Exception ex)
        {
            _log.Warn("Manifest", $"Cached manifest is unusable: {ex.Message}");
            return null;
        }
    }

    public static void Validate(CodecManifest manifest)
    {
        if (manifest.SchemaVersion != 1)
        {
            throw new ManifestValidationException($"Unsupported manifest schema {manifest.SchemaVersion}.");
        }

        var managerVersion = typeof(CodecManifestService).Assembly.GetName().Version?.ToString(3) ?? "1.0.0";
        if (SemVersion.TryParse(manifest.ManagerMinimumVersion, out var minimum) &&
            SemVersion.TryParse(managerVersion, out var current) &&
            current.CompareTo(minimum) < 0)
        {
            throw new ManifestValidationException(
                $"This manifest requires Mobdea Manager {minimum} or newer (running {current}).");
        }

        var packageIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var targetPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var package in manifest.Packages)
        {
            if (string.IsNullOrWhiteSpace(package.Id) || package.Id.Length > 80 ||
                !package.Id.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.'))
            {
                throw new ManifestValidationException("A package has an invalid id.");
            }

            if (!packageIds.Add(package.Id))
            {
                throw new ManifestValidationException($"Duplicate package id '{package.Id}'.");
            }

            if (string.IsNullOrWhiteSpace(package.Version))
            {
                throw new ManifestValidationException($"Package '{package.Id}' has no version.");
            }

            foreach (var file in package.Files)
            {
                if (string.IsNullOrWhiteSpace(file.TargetPath) || string.IsNullOrWhiteSpace(file.Url))
                {
                    throw new ManifestValidationException($"Package '{package.Id}' contains an incomplete file entry.");
                }

                if (!FileHash.IsSha256(file.Sha256))
                {
                    throw new ManifestValidationException(
                        $"Package '{package.Id}' file '{file.TargetPath}' has an invalid SHA-256.");
                }

                if (!Uri.TryCreate(file.Url, UriKind.Absolute, out var fileUri) || fileUri.Scheme != Uri.UriSchemeHttps)
                {
                    throw new ManifestValidationException(
                        $"Package '{package.Id}' file '{file.TargetPath}' must use an HTTPS download URL.");
                }

                var normalizedTarget = file.TargetPath.Replace('\\', '/');
                if (!targetPaths.Add(normalizedTarget))
                {
                    throw new ManifestValidationException($"Duplicate target path '{file.TargetPath}'.");
                }

                try
                {
                    _ = SafePath.CombineUnderRoot(@"C:\MobdeaRoot", file.TargetPath); // traversal check only
                }
                catch (ArgumentException ex)
                {
                    throw new ManifestValidationException(
                        $"Package '{package.Id}' has an unsafe target path: {ex.Message}");
                }

                if (file.Register)
                {
                    var ext = Path.GetExtension(file.TargetPath);
                    if (!ext.Equals(".ax", StringComparison.OrdinalIgnoreCase) &&
                        !ext.Equals(".dll", StringComparison.OrdinalIgnoreCase))
                    {
                        throw new ManifestValidationException(
                            $"File '{file.TargetPath}' cannot be registered: only .ax and .dll are allowed.");
                    }
                }

                if (file.Architecture is not ("x64" or "x86" or "any"))
                {
                    throw new ManifestValidationException(
                        $"File '{file.TargetPath}' declares unsupported architecture '{file.Architecture}'.");
                }

                if (file.SizeBytes is <= 0 or > 1_500_000_000)
                {
                    throw new ManifestValidationException(
                        $"File '{file.TargetPath}' has an implausible size ({file.SizeBytes} bytes).");
                }
            }
        }
    }

    private async Task<byte[]> GetBytesLimitedAsync(Uri uri, int maxBytes, CancellationToken cancellationToken)
    {
        using var response = await _http.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
            .ConfigureAwait(false);
        response.EnsureSuccessStatusCode();

        var finalUri = response.RequestMessage?.RequestUri;
        if (finalUri is null ||
            (finalUri.Scheme != Uri.UriSchemeHttps && !(finalUri.Scheme == Uri.UriSchemeHttp && finalUri.IsLoopback)))
        {
            throw new ManifestValidationException("Manifest request redirected to a non-HTTPS URL.");
        }

        if (response.Content.Headers.ContentLength is { } length && length > maxBytes)
        {
            throw new ManifestValidationException($"Response from {uri.Host} exceeds the {maxBytes} byte limit.");
        }

        await using var source = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        using var buffer = new MemoryStream();
        var chunk = new byte[16 * 1024];
        int read;
        while ((read = await source.ReadAsync(chunk, cancellationToken).ConfigureAwait(false)) > 0)
        {
            if (buffer.Length + read > maxBytes)
            {
                throw new ManifestValidationException("Manifest response exceeded the size limit.");
            }
            buffer.Write(chunk, 0, read);
        }

        return buffer.ToArray();
    }

    private async Task CacheAsync(byte[] manifestBytes, byte[]? signatureBytes, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_paths.ManifestCacheFile)!);
        var temp = _paths.ManifestCacheFile + ".tmp";
        await File.WriteAllBytesAsync(temp, manifestBytes, cancellationToken).ConfigureAwait(false);
        if (File.Exists(_paths.ManifestCacheFile))
        {
            File.Replace(temp, _paths.ManifestCacheFile, null, ignoreMetadataErrors: true);
        }
        else
        {
            File.Move(temp, _paths.ManifestCacheFile);
        }

        var signaturePath = _paths.ManifestCacheFile + ".sig";
        if (signatureBytes is not null)
        {
            await File.WriteAllBytesAsync(signaturePath, signatureBytes, cancellationToken).ConfigureAwait(false);
        }
        else
        {
            try
            {
                if (File.Exists(signaturePath)) File.Delete(signaturePath);
            }
            catch { }
        }
    }

    private static void VerifySignature(byte[] manifestBytes, byte[] signatureBytes, string publicKeyPem)
    {
        var signatureText = Encoding.UTF8.GetString(signatureBytes).Trim();
        byte[] signature;
        try
        {
            signature = Convert.FromBase64String(signatureText);
        }
        catch (FormatException)
        {
            throw new ManifestValidationException("Manifest signature is not valid base64.");
        }

        using var rsa = RSA.Create();
        try
        {
            rsa.ImportFromPem(publicKeyPem);
        }
        catch (Exception ex)
        {
            throw new ManifestValidationException($"Trusted manifest public key is invalid: {ex.Message}");
        }

        if (!rsa.VerifyData(manifestBytes, signature, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1))
        {
            throw new ManifestValidationException("Manifest signature verification failed. The manifest was rejected.");
        }
    }
}
