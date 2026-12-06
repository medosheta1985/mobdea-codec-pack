using System.Globalization;
using System.Runtime.InteropServices;
using Mobdea.Core.Infrastructure;
using Mobdea.Core.Models;
using Mobdea.Core.Services;

namespace Mobdea.Core.Playback;

/// <summary>
/// libmpv playback engine hosted in a native child window. No UI types leak into
/// this assembly; the WPF layer owns the HWND and HUD.
/// </summary>
public sealed class MpvPlaybackEngine : IPlaybackEngine
{
    private const ulong IdTimePos = 1;
    private const ulong IdDuration = 2;
    private const ulong IdPause = 3;
    private const ulong IdVolume = 4;
    private const ulong IdSpeed = 5;
    private const ulong IdAudioDelay = 6;
    private const ulong IdSubDelay = 7;

    private readonly AppPaths _paths;
    private readonly Log _log;
    private readonly SettingsService _settings;
    private readonly object _gate = new();

    private MpvNative? _native;
    private IntPtr _context;
    private IntPtr _videoHost;
    private CancellationTokenSource? _eventLoopCts;
    private Task? _eventLoop;
    private volatile bool _disposed;
    private bool _paused;
    private double _position;
    private double _duration;
    private double _startSeconds;
    private PlaybackState _state = PlaybackState.Idle;

    public MpvPlaybackEngine(AppPaths paths, Log log, SettingsService settings)
    {
        _paths = paths;
        _log = log;
        _settings = settings;
    }

    public bool IsAvailable => _native is not null && _context != IntPtr.Zero;
    public string? UnavailableReason { get; private set; }
    public PlaybackState State => _state;
    public double PositionSeconds => _position;
    public double DurationSeconds => _duration;

    public event EventHandler<PlaybackStateChangedEventArgs>? StateChanged;
    public event EventHandler<PlaybackPositionEventArgs>? PositionChanged;
    public event EventHandler<MediaLoadedEventArgs>? MediaLoaded;
    public event EventHandler<PlaybackErrorEventArgs>? PlaybackError;

    public Task InitializeAsync(IntPtr videoHost, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (videoHost == IntPtr.Zero)
        {
            throw new ArgumentException("A valid video host HWND is required.", nameof(videoHost));
        }

        lock (_gate)
        {
            if (_context != IntPtr.Zero && _videoHost == videoHost)
            {
                return Task.CompletedTask;
            }

            if (_context != IntPtr.Zero)
            {
                DestroyContextLocked();
            }

            if (!MpvNative.TryLoad(_paths.MpvLibrary, out var native, out var error) || native is null)
            {
                UnavailableReason = error;
                SetState(PlaybackState.Error, error);
                throw new InvalidOperationException(error);
            }

            _native = native;
            _context = native.Create();
            if (_context == IntPtr.Zero)
            {
                UnavailableReason = "mpv_create returned null.";
                throw new InvalidOperationException(UnavailableReason);
            }

            _videoHost = videoHost;
            ConfigureOptions(native, _context, videoHost);
            var init = native.Initialize(_context);
            if (init < 0)
            {
                var message = native.ErrorString(init);
                native.TerminateDestroy(_context);
                _context = IntPtr.Zero;
                _native = null;
                UnavailableReason = message;
                SetState(PlaybackState.Error, message);
                throw new InvalidOperationException($"libmpv initialization failed: {message}");
            }

            native.RequestLogMessages(_context, "warn");
            native.ObserveProperty(_context, IdTimePos, "time-pos", MpvNative.FormatDouble);
            native.ObserveProperty(_context, IdDuration, "duration", MpvNative.FormatDouble);
            native.ObserveProperty(_context, IdPause, "pause", MpvNative.FormatFlag);
            native.ObserveProperty(_context, IdVolume, "volume", MpvNative.FormatDouble);
            native.ObserveProperty(_context, IdSpeed, "speed", MpvNative.FormatDouble);
            native.ObserveProperty(_context, IdAudioDelay, "audio-delay", MpvNative.FormatDouble);
            native.ObserveProperty(_context, IdSubDelay, "sub-delay", MpvNative.FormatDouble);

            _eventLoopCts = new CancellationTokenSource();
            _eventLoop = Task.Factory.StartNew(
                () => EventLoop(native, _context, _eventLoopCts.Token),
                CancellationToken.None,
                TaskCreationOptions.LongRunning,
                TaskScheduler.Default);

            UnavailableReason = null;
            SetState(PlaybackState.Idle);
            _log.Info("Player", "libmpv engine initialized.");
        }

        return Task.CompletedTask;
    }

    public Task LoadAsync(string target, bool startPaused = false, double startSeconds = 0, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        EnsureInitializedOrThrow();
        if (string.IsNullOrWhiteSpace(target))
        {
            throw new ArgumentException("Playback target is empty.", nameof(target));
        }

        var normalized = NormalizeTarget(target);
        var resumeAt = Math.Max(0, startSeconds);
        lock (_gate)
        {
            var native = _native ?? throw new InvalidOperationException("Player engine is not initialized.");
            native.SetPropertyString(_context, "pause", startPaused ? "yes" : "no");
            _paused = startPaused;
            _position = resumeAt;
            _duration = 0;
            _startSeconds = resumeAt;
            SetState(PlaybackState.Loading);

            // Avoid the file-local start option: libmpv versions disagree on
            // its integer/float spelling. Load normally and seek exactly from
            // MediaLoaded after the file is ready.
            var result = native.Command(_context, "loadfile", normalized, "replace");
            if (result < 0)
            {
                var message = native.ErrorString(result);
                _startSeconds = 0;
                SetState(PlaybackState.Error, message);
                PlaybackError?.Invoke(this, new PlaybackErrorEventArgs(message, result));
                throw new InvalidOperationException($"mpv loadfile failed: {message}");
            }
            _log.Info("Player", $"Loading {MaskUrl(normalized)}" + (resumeAt > 0.01 ? $" at {resumeAt:0.###}s" : ""));
        }

        return Task.CompletedTask;
    }

    public void Play()
    {
        if (!TryEnsureInitialized()) return;
        _native!.SetPropertyString(_context, "pause", "no");
        _paused = false;
        SetState(PlaybackState.Playing);
    }

    public void Pause()
    {
        if (!TryEnsureInitialized()) return;
        _native!.SetPropertyString(_context, "pause", "yes");
        _paused = true;
        SetState(PlaybackState.Paused);
    }

    public void TogglePause()
    {
        if (_paused) Play();
        else Pause();
    }

    public void Stop()
    {
        if (!TryEnsureInitialized()) return;
        _native!.Command(_context, "stop");
        _paused = false;
        _position = 0;
        SetState(PlaybackState.Stopped);
        PositionChanged?.Invoke(this, new PlaybackPositionEventArgs(0, _duration));
    }

    public void Seek(double seconds)
    {
        if (!TryEnsureInitialized()) return;
        var target = Math.Max(0, _duration > 0 ? Math.Min(seconds, _duration) : seconds);
        _native!.Command(_context, "seek", target.ToString("0.###", CultureInfo.InvariantCulture), "absolute+exact");
        _position = target;
        PositionChanged?.Invoke(this, new PlaybackPositionEventArgs(_position, _duration));
    }

    public void SeekRelative(double deltaSeconds)
    {
        if (!TryEnsureInitialized()) return;
        _native!.Command(_context, "seek", deltaSeconds.ToString("0.###", CultureInfo.InvariantCulture), "relative");
    }

    public void SetSpeed(double speed)
    {
        if (!TryEnsureInitialized()) return;
        speed = Math.Clamp(speed, 0.25, 4.0);
        _native!.SetPropertyString(_context, "speed", speed.ToString("0.##", CultureInfo.InvariantCulture));
    }

    public void StepFrame()
    {
        if (!TryEnsureInitialized()) return;
        if (!_paused) Pause();
        _native!.Command(_context, "frame-step");
    }

    public void StepFrameBack()
    {
        if (!TryEnsureInitialized()) return;
        if (!_paused) Pause();
        _native!.Command(_context, "frame-back-step");
    }

    public void SetAudioDelay(double seconds)
    {
        if (!TryEnsureInitialized()) return;
        seconds = Math.Clamp(seconds, -10, 10);
        _native!.SetPropertyString(_context, "audio-delay", seconds.ToString("0.###", CultureInfo.InvariantCulture));
    }

    public void SetSubtitleDelay(double seconds)
    {
        if (!TryEnsureInitialized()) return;
        seconds = Math.Clamp(seconds, -10, 10);
        _native!.SetPropertyString(_context, "sub-delay", seconds.ToString("0.###", CultureInfo.InvariantCulture));
    }

    public void SetSubtitlePosition(double position)
    {
        if (!TryEnsureInitialized()) return;
        position = Math.Clamp(position, 0, 100);
        _native!.SetPropertyString(_context, "sub-pos", position.ToString("0.###", CultureInfo.InvariantCulture));
    }

    public void SetVolume(int volume)
    {
        if (!TryEnsureInitialized()) return;
        volume = Math.Clamp(volume, 0, 130);
        _native!.SetPropertyString(_context, "volume", volume.ToString(CultureInfo.InvariantCulture));
    }

    public void SetAbLoop(double? startSeconds, double? endSeconds)
    {
        if (!TryEnsureInitialized()) return;
        var native = _native!;
        native.SetPropertyString(_context, "ab-loop-a",
            startSeconds is null ? "no" : startSeconds.Value.ToString("0.###", CultureInfo.InvariantCulture));
        native.SetPropertyString(_context, "ab-loop-b",
            endSeconds is null ? "no" : endSeconds.Value.ToString("0.###", CultureInfo.InvariantCulture));
    }

    public async Task<string?> TakeScreenshotAsync(string path, CancellationToken cancellationToken = default)
    {
        if (!TryEnsureInitialized()) return null;
        _native!.Command(_context, "screenshot-to-file", path, "video");
        for (var i = 0; i < 30; i++)
        {
            if (File.Exists(path) && new FileInfo(path).Length > 0)
            {
                return path;
            }
            await Task.Delay(100, cancellationToken).ConfigureAwait(false);
        }
        return null;
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed) return;
        _disposed = true;
        Task? loop;
        CancellationTokenSource? cts;
        lock (_gate)
        {
            if (_context == IntPtr.Zero)
            {
                _native?.Dispose();
                _native = null;
                return;
            }

            cts = _eventLoopCts;
            loop = _eventLoop;
            try
            {
                _native?.Command(_context, "quit");
            }
            catch { }
        }

        cts?.Cancel();
        if (loop is not null)
        {
            try
            {
                await Task.WhenAny(loop, Task.Delay(2000)).ConfigureAwait(false);
            }
            catch { }
        }

        lock (_gate)
        {
            DestroyContextLocked();
        }

        _log.Info("Player", "libmpv engine disposed.");
    }

    private void ConfigureOptions(MpvNative native, IntPtr context, IntPtr hwnd)
    {
        var settings = _settings.Current;
        var options = new Dictionary<string, string>
        {
            ["wid"] = hwnd.ToInt64().ToString(CultureInfo.InvariantCulture),
            ["vo"] = "gpu",
            ["gpu-api"] = "d3d11",
            ["gpu-context"] = "d3d11",
            ["hwdec"] = MapHardwareDecoder(settings.PlayerHardwareDecoder),
            ["keep-open"] = "yes",
            ["idle"] = "yes",
            ["osc"] = "no",
            ["osd-level"] = "1",
            ["input-default-bindings"] = "no",
            ["input-vo-keyboard"] = "no",
            ["terminal"] = "no",
            ["config"] = "no",
            ["load-scripts"] = "no",
            ["ytdl"] = File.Exists(_paths.YtDlpExecutable) ? "yes" : "no",
            ["ytdl-format"] = "bv*+ba/b",
            ["sub-auto"] = "fuzzy",
            ["audio-file-auto"] = "fuzzy",
            ["volume-max"] = "130",
            ["volume"] = "100",
            ["target-colorspace-hint"] = settings.PlayerPreferHdrPassthrough ? "yes" : "no",
            ["screenshot-directory"] = _paths.DataRoot
        };

        if (!File.Exists(_paths.YtDlpExecutable))
        {
            options.Remove("ytdl-format");
        }

        foreach (var (name, value) in options)
        {
            var result = native.SetOptionString(context, name, value);
            if (result < 0)
            {
                _log.Warn("Player", $"mpv option {name}={value} rejected: {native.ErrorString(result)}");
            }
        }
    }

    private static string MapHardwareDecoder(string value) => value.ToLowerInvariant() switch
    {
        "d3d11native" or "d3d11" => "d3d11va",
        "d3d11copyback" or "d3d11-copy" => "d3d11va-copy",
        "dxva2native" or "dxva2" => "dxva2",
        "dxva2copyback" or "dxva2-copy" => "dxva2-copy",
        "nvidiacuda" or "nvdec" => "nvdec",
        "intelquicksync" or "qsv" => "auto-safe",
        "none" or "software" => "no",
        _ => "auto-safe"
    };

    private void EventLoop(MpvNative native, IntPtr context, CancellationToken cancellationToken)
    {
        try
        {
            while (!cancellationToken.IsCancellationRequested && _context != IntPtr.Zero)
            {
                var mpvEvent = native.WaitEvent(context, 0.1);
                if (mpvEvent.EventId == MpvNative.EventNone) continue;

                switch (mpvEvent.EventId)
                {
                    case MpvNative.EventShutdown:
                        return;
                    case MpvNative.EventStartFile:
                        _position = _startSeconds;
                        _duration = 0;
                        SetState(PlaybackState.Loading);
                        break;
                    case MpvNative.EventFileLoaded:
                        var title = native.GetPropertyString(context, "media-title") ??
                                    native.GetPropertyString(context, "filename") ?? "Media";
                        var duration = native.GetPropertyString(context, "duration");
                        if (double.TryParse(duration, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed))
                        {
                            _duration = parsed;
                        }
                        SetState(_paused ? PlaybackState.Paused : PlaybackState.Playing);
                        _startSeconds = 0;
                        MediaLoaded?.Invoke(this, new MediaLoadedEventArgs(title, _duration));
                        break;
                    case MpvNative.EventEndFile:
                        var endFile = Marshal.PtrToStructure<MpvNative.MpvEventEndFile>(mpvEvent.Data);
                        if (endFile.Error < 0)
                        {
                            var message = native.ErrorString(endFile.Error);
                            SetState(PlaybackState.Error, message);
                            PlaybackError?.Invoke(this, new PlaybackErrorEventArgs(message, endFile.Error));
                        }
                        else
                        {
                            SetState(PlaybackState.Stopped);
                        }
                        break;
                    case MpvNative.EventSeek:
                    case MpvNative.EventPlaybackRestart:
                        break;
                    case MpvNative.EventPropertyChange:
                        HandleProperty(native, mpvEvent);
                        break;
                    case MpvNative.EventLogMessage:
                        HandleLog(native, mpvEvent);
                        break;
                    case MpvNative.EventQueueOverflow:
                        _log.Warn("Player", "mpv event queue overflowed; some telemetry was dropped.");
                        break;
                }
            }
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            _log.Error("Player", ex);
            SetState(PlaybackState.Error, ex.Message);
        }
    }

    private void HandleProperty(MpvNative native, MpvNative.MpvEvent mpvEvent)
    {
        var property = MpvNative.ReadProperty(mpvEvent.Data);
        if (property.Data == IntPtr.Zero) return;

        try
        {
            switch (mpvEvent.ReplyUserData)
            {
                case IdTimePos:
                    _position = Marshal.PtrToStructure<double>(property.Data);
                    PositionChanged?.Invoke(this, new PlaybackPositionEventArgs(_position, _duration));
                    break;
                case IdDuration:
                    _duration = Marshal.PtrToStructure<double>(property.Data);
                    PositionChanged?.Invoke(this, new PlaybackPositionEventArgs(_position, _duration));
                    break;
                case IdPause:
                    var paused = Marshal.ReadInt32(property.Data) != 0;
                    if (paused != _paused)
                    {
                        _paused = paused;
                        if (_state is PlaybackState.Playing or PlaybackState.Paused)
                        {
                            SetState(paused ? PlaybackState.Paused : PlaybackState.Playing);
                        }
                    }
                    break;
                case IdVolume:
                case IdSpeed:
                case IdAudioDelay:
                case IdSubDelay:
                    break;
            }
        }
        catch (Exception ex)
        {
            _log.Warn("Player", $"Could not read observed mpv property: {ex.Message}");
        }
    }

    private void HandleLog(MpvNative native, MpvNative.MpvEvent mpvEvent)
    {
        if (mpvEvent.Data == IntPtr.Zero) return;
        try
        {
            var entry = Marshal.PtrToStructure<MpvNative.MpvEventLogMessage>(mpvEvent.Data);
            var prefix = entry.Prefix == IntPtr.Zero ? "mpv" : Marshal.PtrToStringUTF8(entry.Prefix) ?? "mpv";
            var text = entry.Text == IntPtr.Zero ? "" : Marshal.PtrToStringUTF8(entry.Text) ?? "";
            if (!string.IsNullOrWhiteSpace(text))
            {
                _log.Warn($"Player/{prefix}", text.Trim());
            }
        }
        catch { }
    }

    private void SetState(PlaybackState state, string? message = null)
    {
        _state = state;
        StateChanged?.Invoke(this, new PlaybackStateChangedEventArgs(state, message));
    }

    private void EnsureInitializedOrThrow()
    {
        if (_context == IntPtr.Zero)
        {
            throw new InvalidOperationException(UnavailableReason ?? "Player engine is not initialized.");
        }
    }

    private bool TryEnsureInitialized()
    {
        if (_context != IntPtr.Zero) return true;
        PlaybackError?.Invoke(this, new PlaybackErrorEventArgs(
            UnavailableReason ?? "Player engine is not initialized."));
        return false;
    }

    private void DestroyContextLocked()
    {
        if (_context != IntPtr.Zero && _native is not null)
        {
            try
            {
                _native.TerminateDestroy(_context);
            }
            catch { }
        }

        _context = IntPtr.Zero;
        _native?.Dispose();
        _native = null;
        _eventLoopCts?.Dispose();
        _eventLoopCts = null;
        _eventLoop = null;
        _videoHost = IntPtr.Zero;
    }

    private static string NormalizeTarget(string target)
    {
        if (Uri.TryCreate(target, UriKind.Absolute, out var uri) &&
            (uri.Scheme is "http" or "https" or "rtsp" or "rtmp" or "ytdl"))
        {
            return target;
        }

        return File.Exists(target) ? Path.GetFullPath(target) : target;
    }

    private static string MaskUrl(string target)
    {
        if (!Uri.TryCreate(target, UriKind.Absolute, out var uri)) return target;
        return uri.GetLeftPart(UriPartial.Path);
    }
}


