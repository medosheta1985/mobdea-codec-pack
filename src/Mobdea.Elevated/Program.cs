using System.Text.Json;
using Mobdea.Core.Infrastructure;
using Mobdea.Core.Models;
using Mobdea.Core.Services;

namespace Mobdea.Elevated;

internal static class Program
{
    private static async Task<int> Main(string[] args)
    {
        var requestPath = GetArg(args, "--request");
        var resultPath = GetArg(args, "--result");
        if (string.IsNullOrWhiteSpace(requestPath) || string.IsNullOrWhiteSpace(resultPath))
        {
            return 64;
        }

        var paths = new AppPaths(AppContext.BaseDirectory);
        paths.EnsureUserDirectories();
        using var log = new Log(Path.Combine(paths.LogsRoot, "elevated.log"));

        try
        {
            var requestFile = Path.GetFullPath(requestPath);
            if (!File.Exists(requestFile) || new FileInfo(requestFile).Length > 1024 * 1024)
            {
                return 65;
            }

            var request = JsonSerializer.Deserialize<ElevatedRequest>(
                await File.ReadAllTextAsync(requestFile).ConfigureAwait(false),
                JsonDefaults.State);

            if (request is null || request.Operations.Count == 0)
            {
                return 65;
            }

            log.Info("Elevated", $"Request {request.RequestId}: {request.Title}");
            var executor = new ElevatedOperationExecutor(paths, log);
            var result = await executor.ExecuteAsync(request).ConfigureAwait(false);

            var resultFile = Path.GetFullPath(resultPath);
            Directory.CreateDirectory(Path.GetDirectoryName(resultFile)!);
            var temp = resultFile + ".tmp";
            await File.WriteAllTextAsync(temp, JsonSerializer.Serialize(result, JsonDefaults.State))
                .ConfigureAwait(false);
            File.Move(temp, resultFile, overwrite: true);

            return result.Success ? 0 : 1;
        }
        catch (Exception ex)
        {
            log.Error("Elevated", ex);
            try
            {
                var result = new ElevatedResult
                {
                    Success = false,
                    ExitCode = 1,
                    Error = ex.Message
                };
                var resultFile = Path.GetFullPath(resultPath);
                Directory.CreateDirectory(Path.GetDirectoryName(resultFile)!);
                await File.WriteAllTextAsync(
                    resultFile, JsonSerializer.Serialize(result, JsonDefaults.State)).ConfigureAwait(false);
            }
            catch { }
            return 1;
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
