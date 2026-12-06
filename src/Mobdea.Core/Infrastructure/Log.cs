using System.Collections.Concurrent;
using System.Text;

namespace Mobdea.Core.Infrastructure;

public enum LogLevel
{
    Trace,
    Info,
    Warning,
    Error
}

public sealed record LogEntry(DateTimeOffset At, LogLevel Level, string Category, string Message);

/// <summary>
/// Small, dependency-free logger. Writes one daily file and keeps an in-memory
/// ring for the diagnostics page. Never logs binary payload contents.
/// </summary>
public sealed class Log : IDisposable
{
    private readonly object _gate = new();
    private readonly ConcurrentQueue<LogEntry> _recent = new();
    private readonly string _file;
    private bool _disposed;

    public Log(string file, int recentCapacity = 500)
    {
        _file = file;
        RecentCapacity = recentCapacity;
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
    }

    public int RecentCapacity { get; }
    public IReadOnlyList<LogEntry> Recent => _recent.ToArray();
    public event EventHandler<LogEntry>? EntryWritten;

    public static Log Null { get; } = new(Path.Combine(Path.GetTempPath(), "mobdea-null.log"), 10);

    public void Info(string category, string message) => Write(LogLevel.Info, category, message);
    public void Warn(string category, string message) => Write(LogLevel.Warning, category, message);
    public void Error(string category, string message) => Write(LogLevel.Error, category, message);
    public void Trace(string category, string message) => Write(LogLevel.Trace, category, message);

    public void Error(string category, Exception ex) =>
        Write(LogLevel.Error, category, $"{ex.GetType().Name}: {ex.Message}{Environment.NewLine}{ex.StackTrace}");

    public void Write(LogLevel level, string category, string message)
    {
        if (_disposed)
        {
            return;
        }

        var entry = new LogEntry(DateTimeOffset.Now, level, category, message);
        _recent.Enqueue(entry);
        while (_recent.Count > RecentCapacity && _recent.TryDequeue(out _)) { }

        try
        {
            var line = $"{entry.At:yyyy-MM-dd HH:mm:ss.fff} [{level,-7}] [{category}] {message}{Environment.NewLine}";
            lock (_gate)
            {
                File.AppendAllText(_file, line, Encoding.UTF8);
            }
        }
        catch
        {
            // Logging must never take the app down.
        }

        try
        {
            EntryWritten?.Invoke(this, entry);
        }
        catch
        {
            // Subscriber faults are isolated.
        }
    }

    public string Tail(int maxCharacters = 12_000)
    {
        try
        {
            lock (_gate)
            {
                if (!File.Exists(_file))
                {
                    return string.Empty;
                }

                using var stream = new FileStream(_file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                var length = (int)Math.Min(stream.Length, maxCharacters * 4L);
                stream.Seek(-length, SeekOrigin.End);
                using var reader = new StreamReader(stream, Encoding.UTF8);
                var text = reader.ReadToEnd();
                return text.Length <= maxCharacters ? text : text[^maxCharacters..];
            }
        }
        catch
        {
            return string.Empty;
        }
    }

    public void Dispose()
    {
        _disposed = true;
    }
}
