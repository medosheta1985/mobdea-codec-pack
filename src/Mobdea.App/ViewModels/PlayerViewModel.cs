using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using Microsoft.Win32;
using Mobdea.App.Localization;
using Mobdea.App.Services;
using Mobdea.Core.Infrastructure;
using Mobdea.Core.Models;
using Mobdea.Core.Playback;
using Mobdea.Core.Services;

namespace Mobdea.App.ViewModels;

public sealed class PlaylistItem : ObservableObject
{
    public PlaylistItem(string path, bool isNetwork)
    {
        Path = path;
        IsNetwork = isNetwork;
    }

    public string Path { get; }
    public bool IsNetwork { get; }
    public string Title => IsNetwork ? Path : System.IO.Path.GetFileName(Path);
    public string Subtitle => IsNetwork
        ? LocalizationService.Instance["Player.Network"]
        : LocalizationService.Instance["Player.LocalFile"];
    public void RaiseLocalized()
    {
        OnPropertyChanged(nameof(Subtitle));
        OnPropertyChanged(nameof(Title));
    }

    public string Glyph => IsNetwork ? "M4 12a8 8 0 1 0 16 0a8 8 0 1 0 -16 0M12 2a15 15 0 0 1 0 20M12 2a15 15 0 0 0 0 20M2 12h20" : "M4 5h16v14H4zM10 9l5 3-5 3z";
}

public sealed class PlayerViewModel : ObservableObject
{
    private readonly AppServices _services;
    private readonly INavigationService _navigation;
    private readonly MediaInfoService _mediaInfo;
    private readonly PlayerEngineFactory _engineFactory;
    private readonly PlaybackHistoryService _history;
    private readonly Log _log;
    private readonly SettingsService _settings;
    private readonly DispatcherTimer _historyTimer;
    private readonly DispatcherTimer _subtitlePositionTimer;

    private MpvPlaybackEngine? _engine;
    private IntPtr _videoHost;
    private bool _isEngineAvailable;
    private string _engineMessage = "";
    private string _currentTitle = "";
    private readonly SemaphoreSlim _engineGate = new(1, 1);
    private IntPtr _attachedHost;
    private PlaybackResumeState? _pendingResume;
    private PlaybackResumeState? _detachedState;
    private bool _autoplayPending;
    private string _currentPath = "";
    private bool _isPlaying;
    private bool _isPaused;
    private bool _hasMedia;
    private double _position;
    private double _duration;
    private double _volume = 100;
    private double _speed = 1.0;
    private bool _updatingPosition;
    private double _audioDelayMs;
    private double _subtitleDelayMs;
    private double? _abStart;
    private double? _abEnd;
    private bool _hasAbLoop;
    private bool _isInfoOpen;
    private bool _isInspecting;
    private MediaInspection? _inspection;
    private string _infoError = "";
    private bool _isNetworkDialogOpen;
    private string _networkUrl = "";
    private bool _isSeeking;
    private PlaylistItem? _selectedPlaylistItem;
    private string _stateText = "";
    private bool _isImmersive;
    private bool _isPlaylistVisible;
    private double? _historyResumePosition;
    private bool _historySeekCancelled;
    private bool _isMutedByOtherWindow;
    private bool _muteOthersEnabled;
    private bool _isRebindingEngine = true;
    private DateTime _lastEngineAvailableUtc = DateTime.MinValue;
    private bool _isHudVisible;
    private double _preferredSubtitlePosition = 100;
    private double _currentSubtitlePosition = 100;
    private double _subtitlePositionFrom;
    private double _subtitlePositionTo;
    private DateTime _subtitlePositionStartedAt;

    private const double HudSubtitlePosition = 82;
    private static readonly TimeSpan SubtitlePositionAnimationDuration = TimeSpan.FromMilliseconds(180);

    public PlayerViewModel(AppServices services, INavigationService navigation)
    {
        _services = services;
        _navigation = navigation;
        _mediaInfo = services.MediaInfo;
        _engineFactory = services.PlayerEngines;
        _history = services.History;
        _log = services.Log;
        _settings = services.Settings;
        _preferredSubtitlePosition = Math.Clamp(_settings.Current.PlayerSubtitlePosition, 0, 100);
        _currentSubtitlePosition = _preferredSubtitlePosition;

        _subtitlePositionTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(16)
        };
        _subtitlePositionTimer.Tick += SubtitlePositionTimer_OnTick;

        _historyTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromSeconds(5)
        };
        _historyTimer.Tick += async (_, _) =>
        {
            if (!HasMedia || !IsPlaying) return;
            await SaveHistoryAsync().ConfigureAwait(true);
        };
        _historyTimer.Start();

        // A transient host rebind can briefly clear CanExecute; keep the button
        // clickable and let TogglePause be null-safe instead of looking dead.
        PlayPauseCommand = new RelayCommand(TogglePause);
        // Stop must not depend on a transient HasMedia/engine state; StopPlayback
        // is null-safe and is used during host rebinds and media teardown.
        StopCommand = new RelayCommand(StopPlayback);
        NextCommand = new RelayCommand(PlayNext, () => Playlist.Count > 1 || HasMedia);
        PreviousCommand = new RelayCommand(PlayPrevious, () => Playlist.Count > 1 || HasMedia);
        OpenFileCommand = new RelayCommand(OpenFiles);
        ShowNetworkDialogCommand = new RelayCommand(() => IsNetworkDialogOpen = true);
        CloseNetworkDialogCommand = new RelayCommand(() => IsNetworkDialogOpen = false);
        PlayNetworkCommand = new AsyncRelayCommand(PlayNetworkAsync);
        StepForwardCommand = new RelayCommand(StepForward, () => HasMedia);
        StepBackCommand = new RelayCommand(StepBack, () => HasMedia);
        MarkACommand = new RelayCommand(MarkA, () => HasMedia);
        MarkBCommand = new RelayCommand(MarkB, () => HasMedia);
        ClearAbCommand = new RelayCommand(ClearAb, () => HasAbLoop);
        ToggleInfoCommand = new AsyncRelayCommand(ToggleInfoAsync, () => HasMedia);
        CloseInfoCommand = new RelayCommand(() => IsInfoOpen = false);
        ScreenshotCommand = new AsyncRelayCommand(TakeScreenshotAsync, () => HasMedia);
        FullscreenCommand = new RelayCommand(() => FullscreenRequested?.Invoke(this, EventArgs.Empty));
        OpenCodecManagerCommand = new RelayCommand(() => _navigation.Navigate(PageKey.Codecs));
        BackToDashboardCommand = new RelayCommand(() => _navigation.Navigate(PageKey.Dashboard));
        OpenNewPlayerWindowCommand = new RelayCommand(
            () => _services.PlayerWindows?.OpenNewPlayerWindow(),
            () => _services.PlayerWindows is not null);
        ToggleMuteOthersCommand = new RelayCommand(ToggleMuteOthers,
            () => _services.PlayerWindows is not null);
        PlayItemCommand = new RelayCommand<PlaylistItem>(item =>
        {
            if (item is not null) _ = PlayItemAsync(item);
        });
        RemoveItemCommand = new RelayCommand<PlaylistItem>(RemoveItem);
        ClearPlaylistCommand = new RelayCommand(ClearPlaylist);
        IncreaseSpeedCommand = new RelayCommand(() => Speed = Math.Min(4.0, Math.Round(Speed + 0.25, 2)), () => HasMedia);
        TogglePlaylistCommand = new RelayCommand(() => IsPlaylistVisible = !IsPlaylistVisible);
        IncreaseAudioDelayCommand = new RelayCommand(() => AudioDelayMs += 50);
        DecreaseAudioDelayCommand = new RelayCommand(() => AudioDelayMs -= 50);
        IncreaseSubtitleDelayCommand = new RelayCommand(() => SubtitleDelayMs += 50);
        DecreaseSubtitleDelayCommand = new RelayCommand(() => SubtitleDelayMs -= 50);
        DecreaseSpeedCommand = new RelayCommand(() => Speed = Math.Max(0.25, Math.Round(Speed - 0.25, 2)), () => HasMedia);

        Playlist.CollectionChanged += (_, _) =>
        {
            OnPropertyChanged(nameof(PlaylistCountText));
            CommandManager.InvalidateRequerySuggested();
        };
        LocalizationService.Instance.LanguageChanged += (_, _) => RaiseLocalized();
        _stateText = LocalizationService.Instance["Player.Stopped"];
    }

    public ObservableCollection<PlaylistItem> Playlist { get; } = [];
    public string PlaylistCountText => string.Format(
        LocalizationService.Instance["Player.ItemCount"], Playlist.Count);

    public event EventHandler? FullscreenRequested;
    public event EventHandler? ImmersiveChanged;
    public event EventHandler? HudToggleRequested;

    public bool IsEngineAvailable
    {
        get => _isEngineAvailable;
        private set
        {
            if (!SetProperty(ref _isEngineAvailable, value)) return;
            if (value)
            {
                _lastEngineAvailableUtc = DateTime.UtcNow;
            }
            OnPropertyChanged(nameof(ShowNoEngine));
            OnPropertyChanged(nameof(ShowVideoSurface));
            OnPropertyChanged(nameof(ShowEmptyState));
        }
    }

    public string EngineMessage
    {
        get => _engineMessage;
        private set
        {
            if (SetProperty(ref _engineMessage, value)) OnPropertyChanged(nameof(ShowNoEngine));
        }
    }

    public bool ShowNoEngine =>
        !IsEngineAvailable &&
        !_isRebindingEngine &&
        (DateTime.UtcNow - _lastEngineAvailableUtc) > TimeSpan.FromSeconds(1.5);

    public string CurrentTitle
    {
        get => _currentTitle;
        private set => SetProperty(ref _currentTitle, value);
    }

    public string CurrentPath
    {
        get => _currentPath;
        private set => SetProperty(ref _currentPath, value);
    }

    public bool IsPlaying
    {
        get => _isPlaying;
        private set => SetProperty(ref _isPlaying, value);
    }

    public bool IsPaused
    {
        get => _isPaused;
        private set => SetProperty(ref _isPaused, value);
    }

    public bool HasMedia
    {
        get => _hasMedia;
        private set
        {
            if (SetProperty(ref _hasMedia, value))
            {
                OnPropertyChanged(nameof(ShowVideoSurface));
                OnPropertyChanged(nameof(ShowEmptyState));
                CommandManager.InvalidateRequerySuggested();
            }
        }
    }

    public double Position
    {
        get => _position;
        set
        {
            if (!SetProperty(ref _position, value)) return;
            if (!_updatingPosition && _engine is not null && _isSeeking)
            {
                _engine.Seek(value);
            }
        }
    }

    public double Duration
    {
        get => _duration;
        private set => SetProperty(ref _duration, value);
    }

    public double Volume
    {
        get => _volume;
        set
        {
            var clamped = Math.Clamp(value, 0, 130);
            if (!SetProperty(ref _volume, clamped)) return;
            ApplyEffectiveVolume();
        }
    }

    public double Speed
    {
        get => _speed;
        set
        {
            var clamped = Math.Clamp(Math.Round(value, 2), 0.25, 4.0);
            if (!SetProperty(ref _speed, clamped)) return;
            _engine?.SetSpeed(clamped);
            OnPropertyChanged(nameof(SpeedDisplay));
        }
    }

    public string SpeedDisplay => $"{Speed:0.##}×";

    public double AudioDelayMs
    {
        get => _audioDelayMs;
        set
        {
            var clamped = Math.Clamp(Math.Round(value), -5000, 5000);
            if (!SetProperty(ref _audioDelayMs, clamped)) return;
            _engine?.SetAudioDelay(clamped / 1000d);
            OnPropertyChanged(nameof(AudioDelayDisplay));
        }
    }

    public string AudioDelayDisplay => $"{(AudioDelayMs >= 0 ? "+" : "")}{AudioDelayMs:0} ms";

    public double SubtitleDelayMs
    {
        get => _subtitleDelayMs;
        set
        {
            var clamped = Math.Clamp(Math.Round(value), -5000, 5000);
            if (!SetProperty(ref _subtitleDelayMs, clamped)) return;
            _engine?.SetSubtitleDelay(clamped / 1000d);
            OnPropertyChanged(nameof(SubtitleDelayDisplay));
        }
    }

    public string SubtitleDelayDisplay => $"{(SubtitleDelayMs >= 0 ? "+" : "")}{SubtitleDelayMs:0} ms";

    public bool HasAbLoop
    {
        get => _hasAbLoop;
        private set
        {
            if (SetProperty(ref _hasAbLoop, value))
            {
                CommandManager.InvalidateRequerySuggested();
            }
        }
    }

    public double? AbStart
    {
        get => _abStart;
        private set
        {
            if (SetProperty(ref _abStart, value))
            {
                OnPropertyChanged(nameof(AbRangeText));
            }
        }
    }

    public double? AbEnd
    {
        get => _abEnd;
        private set
        {
            if (SetProperty(ref _abEnd, value))
            {
                OnPropertyChanged(nameof(AbRangeText));
            }
        }
    }

    public string AbRangeText => AbStart is null
        ? ""
        : $"{FormatTime(AbStart.Value)} – {(AbEnd is null ? "…" : FormatTime(AbEnd.Value))}";

    public string StateText
    {
        get => _stateText;
        private set => SetProperty(ref _stateText, value);
    }

    public bool IsInfoOpen
    {
        get => _isInfoOpen;
        set
        {
            if (!SetProperty(ref _isInfoOpen, value)) return;
            OnPropertyChanged(nameof(IsOverlayOpen));
            OnPropertyChanged(nameof(ShowVideoSurface));
            OnPropertyChanged(nameof(ShowEmptyState));
        }
    }

    public bool IsInspecting
    {
        get => _isInspecting;
        private set => SetProperty(ref _isInspecting, value);
    }

    public MediaInspection? Inspection
    {
        get => _inspection;
        private set
        {
            if (SetProperty(ref _inspection, value))
            {
                OnPropertyChanged(nameof(HasInspection));
            }
        }
    }

    public bool HasInspection => Inspection is not null;
    public bool HasInfoError => !string.IsNullOrWhiteSpace(InfoError);

    public string InfoError
    {
        get => _infoError;
        private set
        {
            if (SetProperty(ref _infoError, value))
            {
                OnPropertyChanged(nameof(HasInfoError));
            }
        }
    }

    public bool IsNetworkDialogOpen
    {
        get => _isNetworkDialogOpen;
        set
        {
            if (!SetProperty(ref _isNetworkDialogOpen, value)) return;
            OnPropertyChanged(nameof(IsOverlayOpen));
            OnPropertyChanged(nameof(ShowVideoSurface));
            OnPropertyChanged(nameof(ShowEmptyState));
        }
    }

    public string NetworkUrl
    {
        get => _networkUrl;
        set => SetProperty(ref _networkUrl, value);
    }

    public PlaylistItem? SelectedPlaylistItem
    {
        get => _selectedPlaylistItem;
        set
        {
            if (SetProperty(ref _selectedPlaylistItem, value) && value is not null)
            {
                _ = PlayItemAsync(value);
            }
        }
    }

    public bool IsImmersive
    {
        get => _isImmersive;
        set
        {
            if (!SetProperty(ref _isImmersive, value)) return;
            OnPropertyChanged(nameof(ShowPlaylist));
            ImmersiveChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public bool IsPlaylistVisible
    {
        get => _isPlaylistVisible;
        set
        {
            if (!SetProperty(ref _isPlaylistVisible, value)) return;
            OnPropertyChanged(nameof(ShowPlaylist));
        }
    }

    // The HUD's playlist button must remain functional in fullscreen; toggling
    // it intentionally docks the playlist on the right.
    public bool ShowPlaylist => IsPlaylistVisible;
    public bool IsOverlayOpen => IsInfoOpen || IsNetworkDialogOpen;
    public bool ShowVideoSurface => IsEngineAvailable && HasMedia && !IsOverlayOpen;
    public bool ShowEmptyState => IsEngineAvailable && !HasMedia && !IsOverlayOpen;

    public string HudTimeout
    {
        get
        {
            var seconds = _settings.Current.PlayerHudTimeoutSeconds;
            return seconds == 0 ? LocalizationService.Instance["Common.Never"] : $"{seconds} s";
        }
    }

    public int HudTimeoutSecondsForTimer => Math.Max(1, _settings.Current.PlayerHudTimeoutSeconds);
    public bool AutoHideHud => _settings.Current.PlayerAutoHideHud;

    public bool YtDlpAvailable => File.Exists(_services.Paths.YtDlpExecutable);

    public ICommand PlayPauseCommand { get; }
    public ICommand StopCommand { get; }
    public ICommand NextCommand { get; }
    public ICommand PreviousCommand { get; }
    public ICommand OpenFileCommand { get; }
    public ICommand ShowNetworkDialogCommand { get; }
    public ICommand CloseNetworkDialogCommand { get; }
    public ICommand PlayNetworkCommand { get; }
    public ICommand StepForwardCommand { get; }
    public ICommand StepBackCommand { get; }
    public ICommand MarkACommand { get; }
    public ICommand MarkBCommand { get; }
    public ICommand ClearAbCommand { get; }
    public ICommand ToggleInfoCommand { get; }
    public ICommand CloseInfoCommand { get; }
    public ICommand ScreenshotCommand { get; }
    public ICommand FullscreenCommand { get; }
    public ICommand OpenCodecManagerCommand { get; }
    public ICommand BackToDashboardCommand { get; }
    public ICommand OpenNewPlayerWindowCommand { get; }
    public ICommand ToggleMuteOthersCommand { get; }

    public bool MuteOthersEnabled
    {
        get => _muteOthersEnabled;
        private set => SetProperty(ref _muteOthersEnabled, value);
    }

    public bool IsMutedByOtherWindow
    {
        get => _isMutedByOtherWindow;
        private set
        {
            if (SetProperty(ref _isMutedByOtherWindow, value))
            {
                ApplyEffectiveVolume();
                OnPropertyChanged(nameof(MutedStatusText));
            }
        }
    }

    public string MutedStatusText => IsMutedByOtherWindow
        ? LocalizationService.Instance["Player.MutedByOther"]
        : "";

    public void SetMutedByOtherWindow(bool muted) => IsMutedByOtherWindow = muted;

    public void SetMuteOthersState(bool enabled) => MuteOthersEnabled = enabled;

    /// <summary>
    /// The floating HUD occupies the bottom of the video. Lift libmpv subtitles
    /// only while it is visible, then animate back to the user's preference.
    /// </summary>
    public void SetHudVisible(bool visible)
    {
        if (_isHudVisible == visible) return;
        _isHudVisible = visible;
        AnimateSubtitlePosition(visible
            ? Math.Min(_preferredSubtitlePosition, HudSubtitlePosition)
            : _preferredSubtitlePosition);
    }

    private void AnimateSubtitlePosition(double target)
    {
        target = Math.Clamp(target, 0, 100);
        if (_engine is null || !HasMedia)
        {
            _currentSubtitlePosition = target;
            return;
        }

        if (Math.Abs(_currentSubtitlePosition - target) < 0.25)
        {
            _engine.SetSubtitlePosition(target);
            _currentSubtitlePosition = target;
            return;
        }

        _subtitlePositionFrom = _currentSubtitlePosition;
        _subtitlePositionTo = target;
        _subtitlePositionStartedAt = DateTime.UtcNow;
        _subtitlePositionTimer.Start();
    }

    private void SubtitlePositionTimer_OnTick(object? sender, EventArgs e)
    {
        if (_engine is null) return;

        var elapsed = (DateTime.UtcNow - _subtitlePositionStartedAt).TotalMilliseconds;
        var progress = Math.Clamp(elapsed / SubtitlePositionAnimationDuration.TotalMilliseconds, 0, 1);
        if (progress >= 1)
        {
            _subtitlePositionTimer.Stop();
            _engine.SetSubtitlePosition(_subtitlePositionTo);
            _currentSubtitlePosition = _subtitlePositionTo;
            return;
        }

        // Smoothstep avoids a visible jump when the HUD opens or closes.
        var eased = progress * progress * (3 - 2 * progress);
        var value = _subtitlePositionFrom + (_subtitlePositionTo - _subtitlePositionFrom) * eased;
        _engine.SetSubtitlePosition(value);
        _currentSubtitlePosition = value;
    }

    private void ApplySubtitlePositionImmediately()
    {
        _subtitlePositionTimer.Stop();
        _currentSubtitlePosition = _isHudVisible
            ? Math.Min(_preferredSubtitlePosition, HudSubtitlePosition)
            : _preferredSubtitlePosition;
        _engine?.SetSubtitlePosition(_currentSubtitlePosition);
    }

    private void ToggleMuteOthers()
    {
        MuteOthersEnabled = !MuteOthersEnabled;
        _services.PlayerWindows?.SetMuteOthers(this, MuteOthersEnabled);
    }

    private void ApplyEffectiveVolume()
    {
        _engine?.SetVolume(IsMutedByOtherWindow ? 0 : (int)Volume);
    }
    public ICommand PlayItemCommand { get; }
    public ICommand RemoveItemCommand { get; }
    public ICommand ClearPlaylistCommand { get; }
    public ICommand IncreaseSpeedCommand { get; }
    public ICommand DecreaseSpeedCommand { get; }
    public ICommand TogglePlaylistCommand { get; }
    public ICommand IncreaseAudioDelayCommand { get; }
    public ICommand DecreaseAudioDelayCommand { get; }
    public ICommand IncreaseSubtitleDelayCommand { get; }
    public ICommand DecreaseSubtitleDelayCommand { get; }

    public async Task AttachAsync(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return;

        // The view can race (Loaded + HandleCreated) and fullscreen layout
        // changes can fire another attach request. Only one transition may own
        // the libmpv context at a time.
        await _engineGate.WaitAsync().ConfigureAwait(true);
        try
        {
            // Same host and a live context: fullscreen changed the WPF layout,
            // not the actual video HWND. Never detach/reload in this case.
            if (_engine is not null && IsEngineAvailable && _attachedHost == hwnd)
            {
                _videoHost = hwnd;
                return;
            }

            var hadEngine = _engine is not null && IsEngineAvailable;
            _isRebindingEngine = true;
            OnPropertyChanged(nameof(ShowNoEngine));
            var resume = hadEngine
                ? CaptureResumeState() ?? _detachedState
                : _detachedState ?? CaptureResumeState();

            if (_autoplayPending)
            {
                if (IsResumableTarget(CurrentPath))
                {
                    resume = new PlaybackResumeState(
                        CurrentPath,
                        _historyResumePosition ?? 0,
                        true,
                        Volume,
                        Speed,
                        AudioDelayMs,
                        SubtitleDelayMs,
                        AbStart,
                        AbEnd);
                    _historyResumePosition = null;
                }
                _autoplayPending = false;
            }

            await DetachCoreAsync(keepPlaylist: true, preserveAvailability: hadEngine).ConfigureAwait(true);

            _videoHost = hwnd;
            _attachedHost = IntPtr.Zero;
            _pendingResume = null;

            var engine = _engineFactory.Create();
            _engine = engine;
            HookEngine(engine);
            await engine.InitializeAsync(hwnd).ConfigureAwait(true);

            _attachedHost = hwnd;
            IsEngineAvailable = true;
            EngineMessage = "";
            IsPaused = true;
            StateText = LocalizationService.Instance["Common.Ready"];

            // Reapply non-positional player state before the media is loaded.
            engine.SetVolume(IsMutedByOtherWindow ? 0 : (int)Volume);
            engine.SetSpeed(Speed);
            engine.SetAudioDelay(AudioDelayMs / 1000d);
            engine.SetSubtitleDelay(SubtitleDelayMs / 1000d);
            ApplySubtitlePositionImmediately();
            _isRebindingEngine = false;
            OnPropertyChanged(nameof(ShowNoEngine));

            if (resume is not null && IsResumableTarget(resume.Target))
            {
                _pendingResume = resume;
                _detachedState = null;
                await engine.LoadAsync(
                    resume.Target,
                    startPaused: true,
                    startSeconds: resume.Position).ConfigureAwait(true);
            }
            else
            {
                _detachedState = null;
            }
        }
        catch (Exception ex)
        {
            _log.Error("PlayerVM", ex);
            _isRebindingEngine = false;
            _lastEngineAvailableUtc = DateTime.MinValue;
            IsEngineAvailable = false;
            OnPropertyChanged(nameof(ShowNoEngine));
            _attachedHost = IntPtr.Zero;
            _pendingResume = null;
            EngineMessage = ex.Message;
            StateText = LocalizationService.Instance["Player.Error"];
            if (_engine is not null)
            {
                UnhookEngine(_engine);
                await _engine.DisposeAsync().ConfigureAwait(true);
                _engine = null;
            }
        }
        finally
        {
            _engineGate.Release();
        }
    }

    public async Task DetachAsync(bool keepPlaylist = true)
    {
        await _engineGate.WaitAsync().ConfigureAwait(true);
        try
        {
            await DetachCoreAsync(keepPlaylist).ConfigureAwait(true);
        }
        finally
        {
            _engineGate.Release();
        }
    }

    private async Task DetachCoreAsync(bool keepPlaylist, bool preserveAvailability = false)
    {
        // Persist before the libmpv context is destroyed, regardless of whether
        // detach was caused by navigation, a host reset or window shutdown.
        await SaveHistoryAsync().ConfigureAwait(true);
        _pendingResume = null;
        _subtitlePositionTimer.Stop();
        if (_engine is not null)
        {
            // Capture while the engine is still alive. A second DetachAsync
            // call (navigation + view unload can both request it) must not
            // overwrite the saved state with IsPlaying=false.
            _detachedState = CaptureResumeState() ?? _detachedState;
        }
        _attachedHost = IntPtr.Zero;

        if (_engine is not null)
        {
            UnhookEngine(_engine);
            await _engine.DisposeAsync().ConfigureAwait(true);
            _engine = null;
        }

        // A host rebind keeps the video surface and commands alive instead of
        // flashing the "Player engine not installed" overlay/black screen.
        if (!preserveAvailability)
        {
            IsEngineAvailable = false;
            IsPlaying = false;
        }
        if (!keepPlaylist)
        {
            Playlist.Clear();
        }
    }

    private PlaybackResumeState? CaptureResumeState()
    {
        if (!HasMedia || string.IsNullOrWhiteSpace(CurrentPath)) return null;

        return new PlaybackResumeState(
            CurrentPath,
            Math.Max(0, Position),
            IsPlaying,
            Volume,
            Speed,
            AudioDelayMs,
            SubtitleDelayMs,
            AbStart,
            AbEnd);
    }

    private static bool IsResumableTarget(string target)
    {
        if (File.Exists(target)) return true;
        return Uri.TryCreate(target, UriKind.Absolute, out var uri) &&
               (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);
    }

    private sealed record PlaybackResumeState(
        string Target,
        double Position,
        bool WasPlaying,
        double Volume,
        double Speed,
        double AudioDelayMs,
        double SubtitleDelayMs,
        double? AbStart,
        double? AbEnd);

    public async Task AddFilesAsync(IEnumerable<string> files, bool autoplay = true)
    {
        var added = new List<PlaylistItem>();
        foreach (var file in files.Where(File.Exists).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var item = new PlaylistItem(Path.GetFullPath(file), false);
            Playlist.Add(item);
            added.Add(item);
        }

        if (added.Count > 0)
        {
            SelectedPlaylistItem = added[0];
            if (autoplay)
            {
                await PlayItemAsync(added[0]).ConfigureAwait(true);
            }
        }
    }

    public async Task AddNetworkUrlAsync(string url)
    {
        if (string.IsNullOrWhiteSpace(url)) return;
        var item = new PlaylistItem(url.Trim(), true);
        Playlist.Add(item);
        await PlayItemAsync(item).ConfigureAwait(true);
    }

    public async Task PlayItemAsync(PlaylistItem item)
    {
        if (!Playlist.Contains(item)) Playlist.Add(item);
        _selectedPlaylistItem = item;
        OnPropertyChanged(nameof(SelectedPlaylistItem));
        _pendingResume = null;
        _detachedState = null;
        _autoplayPending = false;
        _historySeekCancelled = false;
        _historyResumePosition = null;
        CurrentPath = item.Path;
        CurrentTitle = item.Title;

        try
        {
            _historyResumePosition = await _history
                .GetResumablePositionAsync(item.Path)
                .ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            _log.Warn("PlaybackHistory", $"Resume lookup failed: {ex.Message}");
        }

        if (_engine is null || !IsEngineAvailable)
        {
            // The player view may not have created its native host yet (e.g.
            // --open at startup). AttachAsync will load this target once the
            // engine is ready instead of dropping the file.
            _autoplayPending = true;
            HasMedia = false;
            return;
        }

        try
        {
            _updatingPosition = true;
            Position = 0;
            Duration = 0;
            _updatingPosition = false;
            await _engine.LoadAsync(item.Path).ConfigureAwait(true);
            HasMedia = true;
            IsPaused = false;
            IsPlaying = true;
            StateText = LocalizationService.Instance["Player.Loading"];
        }
        catch (Exception ex)
        {
            _log.Error("PlayerVM", ex);
            EngineMessage = ex.Message;
            StateText = LocalizationService.Instance["Player.Error"];
            _services.Toasts.Error(LocalizationService.Instance["Player.Error"], ex.Message);
        }
    }

    public void TogglePause()
    {
        if (_engine is null || !HasMedia ||
            _engine.State is PlaybackState.Idle or PlaybackState.Stopped)
        {
            _ = PlayCurrentOrLastAsync();
            return;
        }

        // Use the engine state rather than a mirrored IsPaused flag; the flag can
        // be stale after a fullscreen host rebind or an external pause event.
        if (_engine.State == PlaybackState.Playing)
        {
            _engine.Pause();
            IsPlaying = false;
            IsPaused = true;
        }
        else
        {
            _engine.Play();
            IsPlaying = true;
            IsPaused = false;
        }
        _ = SaveHistoryAsync();
    }

    private async Task PlayCurrentOrLastAsync()
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(CurrentPath) && IsResumableTarget(CurrentPath))
            {
                var current = Playlist.FirstOrDefault(item =>
                                  string.Equals(item.Path, CurrentPath, StringComparison.OrdinalIgnoreCase))
                              ?? new PlaylistItem(CurrentPath, IsNetworkTarget(CurrentPath));
                await PlayItemAsync(current).ConfigureAwait(true);
                return;
            }

            var playlistItem = _selectedPlaylistItem ?? Playlist.LastOrDefault();
            if (playlistItem is not null)
            {
                await PlayItemAsync(playlistItem).ConfigureAwait(true);
                return;
            }

            var recent = await _history.GetMostRecentAsync().ConfigureAwait(true);
            if (recent is not null && IsResumableTarget(recent.Target))
            {
                await PlayItemAsync(new PlaylistItem(recent.Target, IsNetworkTarget(recent.Target)))
                    .ConfigureAwait(true);
                return;
            }

            OpenFiles();
        }
        catch (Exception ex)
        {
            _log.Warn("Player", $"Could not resume last video: {ex.Message}");
        }
    }

    private static bool IsNetworkTarget(string target) =>
        Uri.TryCreate(target, UriKind.Absolute, out var uri) &&
        (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);

    public void StopPlayback()
    {
        _engine?.Stop();
        _pendingResume = null;
        _detachedState = null;
        IsPlaying = false;
        IsPaused = false;
        StateText = LocalizationService.Instance["Player.Stopped"];
        _ = SaveHistoryAsync();
    }

    public void SeekBy(double seconds)
    {
        if (_engine is null) return;
        _historySeekCancelled = true;
        _engine.SeekRelative(seconds);
    }

    public void SetSeeking(bool seeking)
    {
        _isSeeking = seeking;
        if (seeking)
        {
            _historySeekCancelled = true;
        }
        else if (_engine is not null)
        {
            _engine.Seek(Position);
        }
    }

    private void ApplyHistoryResume(double durationSeconds)
    {
        var saved = _historyResumePosition;
        _historyResumePosition = null;
        if (saved is null || _historySeekCancelled) return;
        if (durationSeconds <= 0 || saved <= 5 || saved >= durationSeconds - 10) return;

        _updatingPosition = true;
        Position = saved.Value;
        _updatingPosition = false;
        _engine?.Seek(saved.Value);
    }

    private async Task SaveHistoryAsync()
    {
        if (string.IsNullOrWhiteSpace(CurrentPath) || !HasMedia) return;
        try
        {
            await _history.SavePositionAsync(CurrentPath, Position, Duration).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            _log.Warn("PlaybackHistory", $"Save failed: {ex.Message}");
        }
    }

    public Task SaveHistoryNowAsync() => SaveHistoryAsync();

    public void StepForward()
    {
        _historySeekCancelled = true;
        _engine?.StepFrame();
        IsPaused = true;
        IsPlaying = false;
    }

    public void StepBack()
    {
        if (_engine is null) return;
        _historySeekCancelled = true;
        _engine.StepFrameBack();
        IsPaused = true;
        IsPlaying = false;
    }

    public void MarkA()
    {
        AbStart = Position;
        if (AbEnd is not null && AbStart >= AbEnd)
        {
            AbEnd = null;
        }
        ApplyAbLoop();
    }

    public void MarkB()
    {
        AbEnd = Position;
        if (AbStart is null) AbStart = 0;
        ApplyAbLoop();
    }

    public void ClearAb()
    {
        AbStart = null;
        AbEnd = null;
        HasAbLoop = false;
        _engine?.SetAbLoop(null, null);
    }

    private void ApplyAbLoop(bool notify = true)
    {
        if (AbStart is null || AbEnd is null || AbEnd <= AbStart)
        {
            HasAbLoop = false;
            _engine?.SetAbLoop(null, null);
            return;
        }

        HasAbLoop = true;
        _engine?.SetAbLoop(AbStart, AbEnd);
        if (notify)
        {
            _services.Toasts.Info(LocalizationService.Instance["Player.AbLoop"], AbRangeText);
        }
    }

    public void ToggleImmersive()
    {
        // Route through MainWindow so the debounced fullscreen transition owns
        // the window/layout change instead of mutating shell state directly.
        FullscreenRequested?.Invoke(this, EventArgs.Empty);
    }

    public void RequestHudToggle() => HudToggleRequested?.Invoke(this, EventArgs.Empty);

    public void OpenFiles()
    {
        var dialog = new OpenFileDialog
        {
            Multiselect = true,
            CheckFileExists = true,
            Title = LocalizationService.Instance["Player.Open"],
            Filter = "Media files|*.mkv;*.mp4;*.m4v;*.mov;*.avi;*.wmv;*.webm;*.flv;*.ts;*.m2ts;*.mpg;*.mpeg;*.ogv;*.mp3;*.flac;*.aac;*.m4a;*.opus;*.ogg;*.wav;*.wma;*.dts;*.ac3|All files|*.*"
        };
        if (dialog.ShowDialog() == true)
        {
            _ = AddFilesAsync(dialog.FileNames);
        }
    }

    public async Task PlayNetworkAsync()
    {
        if (string.IsNullOrWhiteSpace(NetworkUrl))
        {
            _services.Toasts.Warning(LocalizationService.Instance["Player.NetworkTitle"],
                LocalizationService.Instance["Player.UrlRequired"]);
            return;
        }

        var url = NetworkUrl.Trim();
        IsNetworkDialogOpen = false;
        await AddNetworkUrlAsync(url).ConfigureAwait(true);
    }

    private async Task ToggleInfoAsync()
    {
        if (IsInfoOpen)
        {
            IsInfoOpen = false;
            return;
        }

        IsInfoOpen = true;
        if (Inspection?.FilePath == CurrentPath) return;
        await InspectCurrentAsync().ConfigureAwait(true);
    }

    public async Task InspectCurrentAsync()
    {
        if (string.IsNullOrWhiteSpace(CurrentPath))
        {
            InfoError = LocalizationService.Instance["Player.NoEngineBody"];
            return;
        }

        if (!File.Exists(CurrentPath))
        {
            InfoError = LocalizationService.Instance["Player.NotAvailable"];
            Inspection = null;
            return;
        }

        IsInspecting = true;
        InfoError = "";
        try
        {
            var result = await _mediaInfo.InspectAsync(CurrentPath).ConfigureAwait(true);
            Inspection = result;
            InfoError = result.Error ?? "";
        }
        catch (Exception ex)
        {
            InfoError = ex.Message;
        }
        finally
        {
            IsInspecting = false;
        }
    }

    private async Task TakeScreenshotAsync()
    {
        if (_engine is null) return;
        try
        {
            var folder = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "Mobdea");
            Directory.CreateDirectory(folder);
            var path = Path.Combine(folder, $"Mobdea_{DateTime.Now:yyyyMMdd_HHmmss}.png");
            var result = await _engine.TakeScreenshotAsync(path).ConfigureAwait(true);
            if (result is not null)
            {
                _services.Toasts.Success(LocalizationService.Instance["Player.Screenshot"],
                    LocalizationService.Instance["Player.ScreenshotSaved"] + " " + path);
            }
        }
        catch (Exception ex)
        {
            _log.Error("PlayerVM", ex);
            _services.Toasts.Error(LocalizationService.Instance["Player.Screenshot"], ex.Message);
        }
    }

    private static readonly HashSet<string> SiblingMediaExtensions =
        new(StringComparer.OrdinalIgnoreCase)
        {
            ".mp4", ".mkv", ".avi", ".mov", ".wmv", ".webm", ".m4v", ".flv",
            ".mpg", ".mpeg", ".ts", ".m2ts", ".3gp", ".ogv", ".rmvb"
        };

    private void EnsureSiblingPlaylist()
    {
        if (Playlist.Count > 1 || string.IsNullOrWhiteSpace(CurrentPath) || !File.Exists(CurrentPath))
        {
            return;
        }

        try
        {
            var directory = Path.GetDirectoryName(CurrentPath);
            if (string.IsNullOrWhiteSpace(directory) || !Directory.Exists(directory)) return;

            var current = Path.GetFullPath(CurrentPath);
            foreach (var file in Directory.EnumerateFiles(directory)
                         .Where(path => SiblingMediaExtensions.Contains(Path.GetExtension(path)))
                         .Where(path => !string.Equals(Path.GetFullPath(path), current, StringComparison.OrdinalIgnoreCase))
                         .OrderBy(Path.GetFileName, StringComparer.CurrentCultureIgnoreCase)
                         .Take(200))
            {
                var item = new PlaylistItem(Path.GetFullPath(file), false);
                if (Playlist.All(existing => !string.Equals(existing.Path, item.Path, StringComparison.OrdinalIgnoreCase)))
                {
                    Playlist.Add(item);
                }
            }
        }
        catch (Exception ex)
        {
            _log.Warn("Player", $"Could not enumerate sibling media: {ex.Message}");
        }
    }

    public void PlayNext()
    {
        EnsureSiblingPlaylist();
        if (Playlist.Count == 0) return;
        var index = _selectedPlaylistItem is null ? -1 : Playlist.IndexOf(_selectedPlaylistItem);
        var next = Playlist[(index + 1 + Playlist.Count) % Playlist.Count];
        _ = PlayItemAsync(next);
    }

    public void PlayPrevious()
    {
        EnsureSiblingPlaylist();
        if (Playlist.Count == 0) return;
        var index = _selectedPlaylistItem is null ? 0 : Playlist.IndexOf(_selectedPlaylistItem);
        var previous = Playlist[(index - 1 + Playlist.Count) % Playlist.Count];
        _ = PlayItemAsync(previous);
    }

    private void RemoveItem(PlaylistItem? item)
    {
        if (item is null) return;
        Playlist.Remove(item);
        if (ReferenceEquals(item, _selectedPlaylistItem))
        {
            StopPlayback();
            HasMedia = false;
            CurrentTitle = "";
        }
    }

    private void ClearPlaylist()
    {
        StopPlayback();
        Playlist.Clear();
        _selectedPlaylistItem = null;
        OnPropertyChanged(nameof(SelectedPlaylistItem));
        HasMedia = false;
        CurrentTitle = "";
    }

    private void HookEngine(MpvPlaybackEngine engine)
    {
        engine.StateChanged += OnEngineStateChanged;
        engine.PositionChanged += OnEnginePositionChanged;
        engine.MediaLoaded += OnMediaLoaded;
        engine.PlaybackError += OnPlaybackError;
    }

    private void UnhookEngine(MpvPlaybackEngine engine)
    {
        engine.StateChanged -= OnEngineStateChanged;
        engine.PositionChanged -= OnEnginePositionChanged;
        engine.MediaLoaded -= OnMediaLoaded;
        engine.PlaybackError -= OnPlaybackError;
    }

    private void OnEngineStateChanged(object? sender, PlaybackStateChangedEventArgs e) =>
        Dispatch(() =>
        {
            switch (e.State)
            {
                case PlaybackState.Playing:
                    IsPlaying = true;
                    IsPaused = false;
                    StateText = LocalizationService.Instance["Player.Playing"];
                    break;
                case PlaybackState.Paused:
                    IsPlaying = false;
                    IsPaused = true;
                    StateText = LocalizationService.Instance["Player.Paused"];
                    break;
                case PlaybackState.Loading:
                    StateText = LocalizationService.Instance["Player.Loading"];
                    break;
                case PlaybackState.Stopped:
                    IsPlaying = false;
                    StateText = LocalizationService.Instance["Player.Stopped"];
                    break;
                case PlaybackState.Error:
                    IsPlaying = false;
                    StateText = LocalizationService.Instance["Player.Error"];
                    if (!string.IsNullOrWhiteSpace(e.Message))
                    {
                        EngineMessage = e.Message;
                    }
                    break;
            }

            if (e.State is PlaybackState.Paused or PlaybackState.Stopped)
            {
                _ = SaveHistoryAsync();
            }
        });

    private void OnEnginePositionChanged(object? sender, PlaybackPositionEventArgs e) =>
        Dispatch(() =>
        {
            _updatingPosition = true;
            Position = e.PositionSeconds;
            Duration = e.DurationSeconds;
            _updatingPosition = false;
        });

    private void OnMediaLoaded(object? sender, MediaLoadedEventArgs e) =>
        Dispatch(() =>
        {
            CurrentTitle = e.Title;
            Duration = e.DurationSeconds;
            HasMedia = true;
            ApplySubtitlePositionImmediately();

            var resume = _pendingResume;
            _pendingResume = null;
            if (resume is null)
            {
                ApplyHistoryResume(e.DurationSeconds);
                return;
            }

            // The host was recreated (fullscreen/device reset). The media was
            // loaded paused at the saved time; finish the exact restore here.
            _updatingPosition = true;
            Position = resume.Position;
            _updatingPosition = false;

            if (resume.Position > 0.05)
            {
                _engine?.Seek(resume.Position);
            }

            if (resume.AbStart is not null)
            {
                AbStart = resume.AbStart;
                AbEnd = resume.AbEnd;
                ApplyAbLoop(notify: false);
            }

            if (resume.WasPlaying) _engine?.Play();
            else _engine?.Pause();
        });

    private void OnPlaybackError(object? sender, PlaybackErrorEventArgs e) =>
        Dispatch(() =>
        {
            // Host rebinds can surface a transient "not initialized" error
            // while the replacement context is starting. Do not toast that.
            if (_isRebindingEngine) return;
            EngineMessage = e.Message;
            StateText = LocalizationService.Instance["Player.Error"];
            _services.Toasts.Error(LocalizationService.Instance["Player.Error"], e.Message);
        });

    private static void Dispatch(Action action)
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null || dispatcher.CheckAccess())
        {
            action();
        }
        else
        {
            dispatcher.BeginInvoke(action);
        }
    }

    private static string FormatTime(double seconds)
    {
        var span = TimeSpan.FromSeconds(Math.Max(0, seconds));
        return span.TotalHours >= 1 ? span.ToString(@"h\:mm\:ss") : span.ToString(@"mm\:ss");
    }

    private void RaiseLocalized()
    {
        StateText = IsPlaying
            ? LocalizationService.Instance["Player.Playing"]
            : IsPaused
                ? LocalizationService.Instance["Player.Paused"]
                : HasMedia
                    ? LocalizationService.Instance["Player.Stopped"]
                    : LocalizationService.Instance["Common.Ready"];
        OnPropertyChanged(nameof(HudTimeout));
        OnPropertyChanged(nameof(MutedStatusText));
        OnPropertyChanged(nameof(PlaylistCountText));
        foreach (var item in Playlist) item.RaiseLocalized();
    }
}


