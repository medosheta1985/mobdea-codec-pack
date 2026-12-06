using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Text;
using System.Windows.Input;
using Mobdea.App.Localization;
using Mobdea.App.Services;
using Mobdea.Core.Infrastructure;
using Mobdea.Core.Models;
using Mobdea.Core.Services;

namespace Mobdea.App.ViewModels;

public sealed class PackageVersionViewModel : ObservableObject
{
    public PackageVersionViewModel(string id, string name, string? installed, string? latest, bool updateAvailable)
    {
        Id = id;
        Name = name;
        InstalledVersion = installed ?? "—";
        LatestVersion = latest ?? "—";
        UpdateAvailable = updateAvailable;
    }

    public string Id { get; }
    public string Name { get; }
    public string InstalledVersion { get; }
    public string LatestVersion { get; }
    public bool UpdateAvailable { get; }

    public string StatusText => UpdateAvailable
        ? LocalizationService.Instance["Updates.Ready"]
        : InstalledVersion == "—"
            ? LocalizationService.Instance["Common.NotInstalled"]
            : LocalizationService.Instance["Updates.UpToDate"];

    public void RaiseLocalized() => OnPropertyChanged(nameof(StatusText));
}

public sealed class UpdateCardViewModel : ObservableObject
{
    public UpdateCardViewModel(PackageUpdate update, CodecPackageRelease? package)
    {
        Update = update;
        Package = package;
    }

    public PackageUpdate Update { get; }
    public CodecPackageRelease? Package { get; }
    public string Name => Update.Name;
    public string Transition => Update.VersionTransition;
    public string FileSummary => $"{Update.FileCount} file(s) · {GpuDetectionService.FormatBytes(Update.DownloadBytes)}";
    public bool HasNotes => !string.IsNullOrWhiteSpace(Package?.Changelog) ||
                            !string.IsNullOrWhiteSpace(Update.ReleaseNotesUrl);
}

public sealed class UpdaterViewModel : ObservableObject, IRefreshable
{
    private readonly AppServices _services;
    private readonly CodecUpdaterService _updater;
    private readonly CodecManifestService _manifestService;
    private readonly InstallationStateStore _state;
    private readonly SettingsService _settings;
    private readonly UpdateSchedulerService _scheduler;
    private readonly Log _log;

    private UpdateCheckResult? _check;
    private UpdateCardViewModel? _selectedUpdate;
    private bool _isChecking;
    private bool _isApplying;
    private string _status = "";
    private string _lastError = "";
    private string _manifestUrl;
    private string _selectedChannel;
    private bool _requireSignature;
    private bool _autoCheck;
    private UpdatePolicy _policy;
    private double _progress;
    private string _progressText = "";
    private string _applyLog = "";
    private bool _taskInstalled;
    private DateTimeOffset? _lastChecked;

    public UpdaterViewModel(AppServices services)
    {
        _services = services;
        _updater = services.Updater;
        _manifestService = services.Manifest;
        _state = services.State;
        _settings = services.Settings;
        _scheduler = services.Scheduler;
        _log = services.Log;

        var current = _settings.Current;
        _manifestUrl = current.ManifestUrl;
        _selectedChannel = current.UpdateChannel;
        _requireSignature = current.RequireManifestSignature;
        _autoCheck = current.AutoCheckUpdates;
        _policy = current.UpdatePolicy;
        _lastChecked = current.LastUpdateCheck;

        CheckCommand = new AsyncRelayCommand(CheckAsync, () => !IsChecking && !IsApplying);
        ApplyCommand = new AsyncRelayCommand(ApplyAsync, () => !IsChecking && !IsApplying && HasUpdates);
        EnableTaskCommand = new AsyncRelayCommand(EnableTaskAsync);
        DisableTaskCommand = new AsyncRelayCommand(DisableTaskAsync);
        OpenManifestFolderCommand = new RelayCommand(() => OpenFolder(_services.Paths.DataRoot));
        OpenKeyFolderCommand = new RelayCommand(() => OpenFolder(Path.GetDirectoryName(_services.Paths.TrustedManifestKeyFile)!));
        OpenReleaseNotesCommand = new RelayCommand(OpenReleaseNotes);
        RefreshCommand = new AsyncRelayCommand(RefreshAsync);

        LocalizationService.Instance.LanguageChanged += (_, _) => RaiseLocalized();
    }

    public ObservableCollection<PackageVersionViewModel> Packages { get; } = [];
    public ObservableCollection<UpdateCardViewModel> AvailableUpdates { get; } = [];

    public bool IsChecking
    {
        get => _isChecking;
        private set
        {
            if (SetProperty(ref _isChecking, value))
            {
                (CheckCommand as AsyncRelayCommand)?.RaiseCanExecuteChanged();
                (ApplyCommand as AsyncRelayCommand)?.RaiseCanExecuteChanged();
            }
        }
    }

    public bool IsApplying
    {
        get => _isApplying;
        private set
        {
            if (SetProperty(ref _isApplying, value))
            {
                (CheckCommand as AsyncRelayCommand)?.RaiseCanExecuteChanged();
                (ApplyCommand as AsyncRelayCommand)?.RaiseCanExecuteChanged();
            }
        }
    }

    public bool HasUpdates => AvailableUpdates.Count > 0;
    public bool HasPackages => Packages.Count > 0;
    public string UpdateCountText => string.Format(
        LocalizationService.Instance["Updates.Count"], AvailableUpdates.Count);

    public string Status
    {
        get => _status;
        private set => SetProperty(ref _status, value);
    }

    public string LastError
    {
        get => _lastError;
        private set
        {
            if (SetProperty(ref _lastError, value))
            {
                OnPropertyChanged(nameof(HasError));
            }
        }
    }

    public bool HasError => !string.IsNullOrWhiteSpace(LastError);

    public string ManifestUrl
    {
        get => _manifestUrl;
        set => SetProperty(ref _manifestUrl, value);
    }

    public string SelectedChannel
    {
        get => _selectedChannel;
        set
        {
            if (!SetProperty(ref _selectedChannel, value)) return;
            OnPropertyChanged(nameof(IsStable));
            OnPropertyChanged(nameof(IsBeta));
            _ = _settings.UpdateAsync(s => s.UpdateChannel = value);
        }
    }

    public bool IsStable
    {
        get => string.Equals(SelectedChannel, "stable", StringComparison.OrdinalIgnoreCase);
        set
        {
            if (value && !IsStable)
            {
                SelectedChannel = "stable";
                OnPropertyChanged(nameof(IsStable));
                OnPropertyChanged(nameof(IsBeta));
            }
        }
    }

    public bool IsBeta
    {
        get => string.Equals(SelectedChannel, "beta", StringComparison.OrdinalIgnoreCase);
        set
        {
            if (value && !IsBeta)
            {
                SelectedChannel = "beta";
                OnPropertyChanged(nameof(IsStable));
                OnPropertyChanged(nameof(IsBeta));
            }
        }
    }

    public bool RequireSignature
    {
        get => _requireSignature;
        set
        {
            if (!SetProperty(ref _requireSignature, value)) return;
            _ = _settings.UpdateAsync(s => s.RequireManifestSignature = value);
        }
    }

    public bool AutoCheck
    {
        get => _autoCheck;
        set
        {
            if (!SetProperty(ref _autoCheck, value)) return;
            _ = _settings.UpdateAsync(s => s.AutoCheckUpdates = value);
        }
    }

    public UpdatePolicy Policy
    {
        get => _policy;
        set
        {
            if (!SetProperty(ref _policy, value)) return;
            _ = _settings.UpdateAsync(s => s.UpdatePolicy = value);
        }
    }

    public double Progress
    {
        get => _progress;
        private set => SetProperty(ref _progress, value);
    }

    public string ProgressText
    {
        get => _progressText;
        private set => SetProperty(ref _progressText, value);
    }

    public string ApplyLog
    {
        get => _applyLog;
        private set => SetProperty(ref _applyLog, value);
    }

    public bool TaskInstalled
    {
        get => _taskInstalled;
        private set
        {
            if (SetProperty(ref _taskInstalled, value)) OnPropertyChanged(nameof(TaskStatusText));
        }
    }

    public string TaskStatusText => TaskInstalled
        ? LocalizationService.Instance["Updates.TaskOn"]
        : LocalizationService.Instance["Updates.TaskOff"];

    public DateTimeOffset? LastChecked
    {
        get => _lastChecked;
        private set
        {
            if (SetProperty(ref _lastChecked, value))
            {
                OnPropertyChanged(nameof(LastCheckedText));
            }
        }
    }

    public string LastCheckedText => LastChecked is { } checkedAt
        ? checkedAt.LocalDateTime.ToString("g")
        : LocalizationService.Instance["Updates.Never"];

    public UpdateCardViewModel? SelectedUpdate
    {
        get => _selectedUpdate;
        set
        {
            if (!SetProperty(ref _selectedUpdate, value)) return;
            OnPropertyChanged(nameof(SelectedChangelog));
            OnPropertyChanged(nameof(HasChangelog));
            OnPropertyChanged(nameof(SelectedUpdateTitle));
            OnPropertyChanged(nameof(HasSelectedUpdate));
        }
    }

    public string SelectedChangelog =>
        SelectedUpdate?.Package?.Changelog ??
        SelectedUpdate?.Package?.ReleaseNotesUrl ??
        LocalizationService.Instance["Updates.NoChangelog"];

    public string SelectedUpdateTitle => SelectedUpdate?.Transition ?? "";
    public bool HasChangelog => SelectedUpdate?.HasNotes == true;
    public bool HasSelectedUpdate => SelectedUpdate is not null;

    public string ManifestKeyPath => _services.Paths.TrustedManifestKeyFile;
    public bool KeyPresent => File.Exists(ManifestKeyPath);

    public ICommand CheckCommand { get; }
    public ICommand ApplyCommand { get; }
    public ICommand EnableTaskCommand { get; }
    public ICommand DisableTaskCommand { get; }
    public ICommand OpenManifestFolderCommand { get; }
    public ICommand OpenKeyFolderCommand { get; }
    public ICommand OpenReleaseNotesCommand { get; }
    public ICommand RefreshCommand { get; }

    public async Task RefreshAsync()
    {
        await _state.LoadAsync().ConfigureAwait(true);
        TaskInstalled = await _scheduler.IsInstalledAsync().ConfigureAwait(true);
        LastChecked = _settings.Current.LastUpdateCheck;
        if (_check is not null)
        {
            BuildRows(_check.Manifest, _check.Updates);
            return;
        }

        var cached = await _manifestService.ReadCachedAsync().ConfigureAwait(true);
        _check = cached is null ? null : new UpdateCheckResult(DateTimeOffset.Now,
            new Uri(_settings.Current.ManifestUrl), cached, []);
        BuildRows(cached, []);
    }

    /// <summary>Shares the startup background check with the update page.</summary>
    public void AdoptCheckResult(UpdateCheckResult result)
    {
        _check = result;
        LastChecked = result.CheckedAt;
        LastError = result.Error ?? "";
        AvailableUpdates.Clear();
        foreach (var update in result.Updates)
        {
            var package = result.Manifest.Packages.FirstOrDefault(p =>
                string.Equals(p.Id, update.PackageId, StringComparison.OrdinalIgnoreCase));
            AvailableUpdates.Add(new UpdateCardViewModel(update, package));
        }
        SelectedUpdate = AvailableUpdates.FirstOrDefault();
        BuildRows(result.Manifest, result.Updates);
        OnPropertyChanged(nameof(HasUpdates));
        OnPropertyChanged(nameof(UpdateCountText));
        (ApplyCommand as AsyncRelayCommand)?.RaiseCanExecuteChanged();
    }

    private async Task CheckAsync()
    {
        IsChecking = true;
        LastError = "";
        Status = LocalizationService.Instance["Updates.Checking"];
        try
        {
            await _settings.UpdateAsync(s =>
            {
                s.ManifestUrl = ManifestUrl;
                s.UpdateChannel = SelectedChannel;
                s.RequireManifestSignature = RequireSignature;
            }).ConfigureAwait(true);

            _check = await _updater.CheckForUpdatesAsync().ConfigureAwait(true);
            LastChecked = _check.CheckedAt;
            if (!_check.Succeeded)
            {
                LastError = _check.Error ?? LocalizationService.Instance["Updates.CheckFailed"];
                Status = _check.Error?.Contains("cached", StringComparison.OrdinalIgnoreCase) == true
                    ? LocalizationService.Instance["Updates.Offline"]
                    : LocalizationService.Instance["Updates.CheckFailed"];
            }
            else
            {
                Status = _check.HasUpdates
                    ? UpdateCountText
                    : LocalizationService.Instance["Updates.NoUpdates"];
            }

            AvailableUpdates.Clear();
            OnPropertyChanged(nameof(UpdateCountText));
            foreach (var update in _check.Updates)
            {
                var package = _check.Manifest.Packages.FirstOrDefault(p =>
                    string.Equals(p.Id, update.PackageId, StringComparison.OrdinalIgnoreCase));
                AvailableUpdates.Add(new UpdateCardViewModel(update, package));
            }
            SelectedUpdate = AvailableUpdates.FirstOrDefault();
            OnPropertyChanged(nameof(HasUpdates));
            OnPropertyChanged(nameof(UpdateCountText));
            (ApplyCommand as AsyncRelayCommand)?.RaiseCanExecuteChanged();
            BuildRows(_check.Manifest, _check.Updates);
            if (_check.HasUpdates)
            {
                _services.Toasts.Info(
                    LocalizationService.Instance["Shell.Toast.UpdateTitle"],
                    string.Format(LocalizationService.Instance["Shell.Toast.UpdateBody"], _check.Updates.Count));
            }
        }
        catch (Exception ex)
        {
            _log.Error("UpdaterVM", ex);
            LastError = ex.Message;
            Status = LocalizationService.Instance["Updates.CheckFailed"];
        }
        finally
        {
            IsChecking = false;
        }
    }

    private async Task ApplyAsync()
    {
        if (_check is null || !HasUpdates) return;
        IsApplying = true;
        ApplyLog = "";
        Progress = 0;
        ProgressText = LocalizationService.Instance["Updates.Applying"];
        var builder = new StringBuilder();
        try
        {
            var progress = new Progress<UpdateDownloadProgress>(p =>
            {
                Progress = p.Fraction is { } fraction ? fraction * 100 : Progress;
                ProgressText = string.Format(LocalizationService.Instance["Updates.Progress"], p.FileName);
                builder.AppendLine($"{p.FileName}: {p.BytesReceived:N0}/{p.TotalBytes:N0}");
                ApplyLog = builder.ToString();
            });

            var result = await _updater.ApplyUpdatesAsync(_check, progress).ConfigureAwait(true);
            foreach (var line in result.Log) builder.AppendLine(line);
            ApplyLog = builder.ToString();
            if (result.Success)
            {
                Progress = 100;
                Status = LocalizationService.Instance["Updates.ApplySuccess"];
                _services.Toasts.Success(
                    LocalizationService.Instance["Updates.ApplySuccess"],
                    result.Message);
                await _state.LoadAsync().ConfigureAwait(true);
                await RefreshAsync().ConfigureAwait(true);
            }
            else
            {
                Status = LocalizationService.Instance["Updates.ApplyFailed"];
                LastError = result.Message;
                _services.Toasts.Error(
                    LocalizationService.Instance["Updates.ApplyFailed"],
                    result.Message);
            }
        }
        catch (Exception ex)
        {
            _log.Error("UpdaterVM", ex);
            LastError = ex.Message;
            _services.Toasts.Error(LocalizationService.Instance["Updates.ApplyFailed"], ex.Message);
        }
        finally
        {
            ApplyLog = builder.ToString();
            IsApplying = false;
        }
    }

    private void BuildRows(CodecManifest? manifest, IReadOnlyList<PackageUpdate> updates)
    {
        Packages.Clear();
        if (manifest is null)
        {
            OnPropertyChanged(nameof(HasPackages));
            return;
        }

        var state = _state.Current;
        foreach (var package in manifest.Packages)
        {
            var installed = state.Packages.TryGetValue(package.Id, out var packageState)
                ? packageState.Version
                : null;
            if (installed is null) continue;
            var update = updates.FirstOrDefault(u =>
                string.Equals(u.PackageId, package.Id, StringComparison.OrdinalIgnoreCase));
            Packages.Add(new PackageVersionViewModel(package.Id, package.Name, installed, package.Version, update is not null));
        }

        if (Packages.Count == 0)
        {
            foreach (var package in state.Packages.Values)
            {
                Packages.Add(new PackageVersionViewModel(package.Id, package.Id, package.Version, null, false));
            }
        }

        OnPropertyChanged(nameof(HasPackages));
    }

    private async Task EnableTaskAsync()
    {
        var result = await _scheduler.EnableAsync().ConfigureAwait(true);
        if (result.Success)
        {
            TaskInstalled = true;
            _services.Toasts.Success(LocalizationService.Instance["Updates.Task"], LocalizationService.Instance["Updates.TaskOn"]);
        }
        else
        {
            _services.Toasts.Error(LocalizationService.Instance["Updates.Task"], result.Error ?? "");
        }
    }

    private async Task DisableTaskAsync()
    {
        var result = await _scheduler.DisableAsync().ConfigureAwait(true);
        if (result.Success)
        {
            TaskInstalled = false;
            _services.Toasts.Success(LocalizationService.Instance["Updates.Task"], LocalizationService.Instance["Updates.TaskOff"]);
        }
        else
        {
            _services.Toasts.Error(LocalizationService.Instance["Updates.Task"], result.Error ?? "");
        }
    }

    private void OpenReleaseNotes()
    {
        var url = SelectedUpdate?.Package?.ReleaseNotesUrl ?? SelectedUpdate?.Update.ReleaseNotesUrl;
        if (string.IsNullOrWhiteSpace(url)) return;
        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch { }
    }

    private static void OpenFolder(string path)
    {
        try
        {
            Directory.CreateDirectory(path);
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{path}\"") { UseShellExecute = true });
        }
        catch { }
    }

    private void RaiseLocalized()
    {
        OnPropertyChanged(nameof(TaskStatusText));
        OnPropertyChanged(nameof(LastCheckedText));
        OnPropertyChanged(nameof(SelectedChangelog));
        OnPropertyChanged(nameof(UpdateCountText));
        foreach (var row in Packages) row.RaiseLocalized();
    }
}
