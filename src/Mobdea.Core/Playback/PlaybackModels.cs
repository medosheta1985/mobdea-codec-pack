namespace Mobdea.Core.Playback;

public enum PlaybackState
{
    Idle,
    Loading,
    Playing,
    Paused,
    Stopped,
    Error
}

public sealed class PlaybackStateChangedEventArgs(PlaybackState state, string? message = null) : EventArgs
{
    public PlaybackState State { get; } = state;
    public string? Message { get; } = message;
}

public sealed class PlaybackPositionEventArgs(double positionSeconds, double durationSeconds) : EventArgs
{
    public double PositionSeconds { get; } = positionSeconds;
    public double DurationSeconds { get; } = durationSeconds;
}

public sealed class MediaLoadedEventArgs(string title, double durationSeconds) : EventArgs
{
    public string Title { get; } = title;
    public double DurationSeconds { get; } = durationSeconds;
}

public sealed class PlaybackErrorEventArgs(string message, int code = 0) : EventArgs
{
    public string Message { get; } = message;
    public int Code { get; } = code;
}

public interface IPlaybackEngine : IAsyncDisposable
{
    bool IsAvailable { get; }
    string? UnavailableReason { get; }
    PlaybackState State { get; }
    double PositionSeconds { get; }
    double DurationSeconds { get; }

    event EventHandler<PlaybackStateChangedEventArgs>? StateChanged;
    event EventHandler<PlaybackPositionEventArgs>? PositionChanged;
    event EventHandler<MediaLoadedEventArgs>? MediaLoaded;
    event EventHandler<PlaybackErrorEventArgs>? PlaybackError;

    Task InitializeAsync(IntPtr videoHost, CancellationToken cancellationToken = default);
    Task LoadAsync(string target, bool startPaused = false, double startSeconds = 0, CancellationToken cancellationToken = default);
    void Play();
    void Pause();
    void TogglePause();
    void Stop();
    void Seek(double seconds);
    void SeekRelative(double deltaSeconds);
    void SetSpeed(double speed);
    void StepFrame();
    void StepFrameBack();
    void SetAudioDelay(double seconds);
    void SetSubtitleDelay(double seconds);
    void SetSubtitlePosition(double position);
    void SetVolume(int volume);
    void SetAbLoop(double? startSeconds, double? endSeconds);
    Task<string?> TakeScreenshotAsync(string path, CancellationToken cancellationToken = default);
}

