using System.ComponentModel;
using System.Diagnostics;
using System.Security.Principal;
using System.Text.Json;
using Mobdea.Core.Infrastructure;
using Mobdea.Core.Models;

namespace Mobdea.Core.Services;

/// <summary>
/// Executes privileged operations in-process when already elevated, otherwise
/// launches Mobdea.Elevated.exe through the standard UAC consent flow.
/// All request/response files contain paths and operation names only.
/// </summary>
public sealed class ElevationService
{
    private readonly AppPaths _paths;
    private readonly Log _log;
    private readonly ElevatedOperationExecutor _executor;

    public ElevationService(AppPaths paths, Log log)
    {
        _paths = paths;
        _log = log;
        _executor = new ElevatedOperationExecutor(paths, log);
    }

    public static bool IsAdministrator
    {
        get
        {
            try
            {
                using var identity = WindowsIdentity.GetCurrent();
                return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
            }
            catch
            {
                return false;
            }
        }
    }

    public async Task<ElevatedResult> ExecuteAsync(
        string title,
        IReadOnlyList<ElevatedOperation> operations,
        CancellationToken cancellationToken = default)
    {
        if (operations.Count == 0)
        {
            return new ElevatedResult { Success = true, ExitCode = 0 };
        }

        if (IsAdministrator)
        {
            return await _executor.ExecuteAsync(new ElevatedRequest { Title = title, Operations = operations }, cancellationToken)
                .ConfigureAwait(false);
        }

        if (!File.Exists(_paths.ElevatedExecutable))
        {
            return new ElevatedResult
            {
                Success = false,
                ExitCode = -2,
                Error = $"Elevation helper not found: {_paths.ElevatedExecutable}"
            };
        }

        _paths.EnsureUserDirectories();
        var requestId = Guid.NewGuid().ToString("N");
        var requestPath = Path.Combine(_paths.ElevationRoot, $"request-{requestId}.json");
        var resultPath = Path.Combine(_paths.ElevationRoot, $"result-{requestId}.json");

        var request = new ElevatedRequest
        {
            Title = title,
            RequestId = requestId,
            Operations = operations
        };

        await File.WriteAllTextAsync(
            requestPath,
            JsonSerializer.Serialize(request, JsonDefaults.State),
            cancellationToken).ConfigureAwait(false);

        try
        {
            var startInfo = new ProcessStartInfo
            {
                FileName = _paths.ElevatedExecutable,
                Arguments = $"--request \"{requestPath}\" --result \"{resultPath}\"",
                UseShellExecute = true,
                Verb = "runas",
                WindowStyle = ProcessWindowStyle.Hidden,
                WorkingDirectory = _paths.InstallRoot
            };

            using var process = Process.Start(startInfo);
            if (process is null)
            {
                return new ElevatedResult { Success = false, ExitCode = -1, Error = "UAC launch failed." };
            }

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromMinutes(10));
            try
            {
                await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                try
                {
                    if (!process.HasExited) process.Kill(entireProcessTree: true);
                }
                catch { }
                return new ElevatedResult { Success = false, ExitCode = -1, Error = "Elevated operation was cancelled or timed out." };
            }

            if (!File.Exists(resultPath))
            {
                return new ElevatedResult
                {
                    Success = false,
                    ExitCode = process.ExitCode,
                    Error = $"The elevated helper exited with code {process.ExitCode} without a result."
                };
            }

            var result = JsonSerializer.Deserialize<ElevatedResult>(
                await File.ReadAllTextAsync(resultPath, cancellationToken).ConfigureAwait(false),
                JsonDefaults.State);

            return result ?? new ElevatedResult { Success = false, Error = "Elevated result could not be parsed." };
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            return new ElevatedResult { Success = false, ExitCode = 1223, Error = "UAC consent was declined." };
        }
        catch (Exception ex)
        {
            _log.Error("Elevation", ex);
            return new ElevatedResult { Success = false, ExitCode = -1, Error = ex.Message };
        }
        finally
        {
            try
            {
                if (File.Exists(requestPath)) File.Delete(requestPath);
                if (File.Exists(resultPath)) File.Delete(resultPath);
            }
            catch { }
        }
    }
}
