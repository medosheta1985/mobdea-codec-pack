using System.Diagnostics;
using System.Text;

namespace Mobdea.Core.Infrastructure;

public sealed record ProcessResult(int ExitCode, string StandardOutput, string StandardError, bool TimedOut)
{
    public bool Success => !TimedOut && ExitCode == 0;

    public string Combined
    {
        get
        {
            var builder = new StringBuilder();
            if (!string.IsNullOrWhiteSpace(StandardOutput)) builder.Append(StandardOutput.Trim());
            if (!string.IsNullOrWhiteSpace(StandardError))
            {
                if (builder.Length > 0) builder.AppendLine();
                builder.Append(StandardError.Trim());
            }
            return builder.ToString();
        }
    }
}

public static class ProcessRunner
{
    public static async Task<ProcessResult> RunAsync(
        string fileName,
        IEnumerable<string> arguments,
        TimeSpan? timeout = null,
        string? workingDirectory = null,
        CancellationToken cancellationToken = default)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = fileName,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = workingDirectory ?? Environment.CurrentDirectory,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };

        foreach (var argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        using var process = new Process { StartInfo = startInfo, EnableRaisingEvents = true };
        if (!process.Start())
        {
            return new ProcessResult(-1, "", $"Could not start {fileName}.", false);
        }

        var stdout = process.StandardOutput.ReadToEndAsync(cancellationToken);
        var stderr = process.StandardError.ReadToEndAsync(cancellationToken);
        var timeoutValue = timeout ?? TimeSpan.FromMinutes(2);
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(timeoutValue);

        var timedOut = false;
        try
        {
            await process.WaitForExitAsync(timeoutCts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            timedOut = !cancellationToken.IsCancellationRequested;
            try
            {
                if (!process.HasExited)
                {
                    process.Kill(entireProcessTree: true);
                    await process.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
                }
            }
            catch
            {
                // Best effort cleanup.
            }
        }

        string outText;
        string errText;
        try
        {
            outText = await stdout.ConfigureAwait(false);
            errText = await stderr.ConfigureAwait(false);
        }
        catch
        {
            outText = "";
            errText = "";
        }

        if (timedOut)
        {
            errText = string.IsNullOrWhiteSpace(errText)
                ? $"Process timed out after {timeoutValue.TotalSeconds:0}s."
                : $"{errText}{Environment.NewLine}Process timed out after {timeoutValue.TotalSeconds:0}s.";
        }

        var exitCode = timedOut ? -1 : process.ExitCode;
        return new ProcessResult(exitCode, outText, errText, timedOut);
    }
}
