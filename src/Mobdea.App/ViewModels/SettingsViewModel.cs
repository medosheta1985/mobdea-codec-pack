using System.Diagnostics;
using System.Reflection;
using System.Windows;
using System.Windows.Input;
using Mobdea.App.Localization;
using Mobdea.App.Services;
using Mobdea.Core.Infrastructure;
using Mobdea.Core.Models;
using Mobdea.Core.Services;

namespace Mobdea.App.ViewModels;

public sealed class SettingsViewModel : ObservableObject, IRefreshable
{
    private readonly AppServices _services;
    private readonly SettingsService _settings;
    private readonly UpdateSchedulerService _scheduler;
    private readonly StartupRegistrationService _startup;
    private readonly Log _log;

    private string _language;
    private UpdatePolicy _updatePolicy;
    private string _manifestUrl;
    private bool _requireSignature;
    private bool _autoCheck;
    private int _updateIntervalHours;
    private bool _launchWithWindows;
    private bool _minimizeToTray;
    private bool _autoHideHud;
    private int _hudTimeoutSeconds;
    private bool _hdrPassthrough;
    private bool _taskInstalled;
    private bool _isSaving;
    private bool _isSchedulerBusy;

    public SettingsViewModel(AppServices services)
    {
        _services = services;
        _settings = services.Settings;
        _scheduler = services.Scheduler;
        _startup = services.StartupRegistration;
        _log = services.Log;

        var current = _settings.Current;
        _language = current.Language;
        _updatePolicy = current.UpdatePolicy;
        _manifestUrl = current.ManifestUrl;
        _requireSignature = current.RequireManifestSignature;
        _autoCheck = current.AutoCheckUpdates;
        _updateIntervalHours = current.UpdateCheckIntervalHours;
        _launchWithWindows = _startup.IsEnabled;
        _minimizeToTray = current.MinimizeToTray;
        _autoHideHud = current.PlayerAutoHideHud;
        _hudTimeoutSeconds = current.PlayerHudTimeoutSeconds;
        _hdrPassthrough = current.PlayerPreferHdrPassthrough;

        SaveCommand = new AsyncRelayCommand(SaveAsync, () => !IsSaving);
        VerifyManifestCommand = new AsyncRelayCommand(VerifyManifestAsync);
        EnableSchedulerCommand = new AsyncRelayCommand(EnableSchedulerAsync, () => !IsSchedulerBusy);
        DisableSchedulerCommand = new AsyncRelayCommand(DisableSchedulerAsync, () => !IsSchedulerBusy);
        OpenDataCommand = new RelayCommand(() => OpenFolder(_services.Paths.DataRoot));
        OpenInstallCommand = new RelayCommand(() => OpenFolder(_services.Paths.InstallRoot));
        OpenKeyFolderCommand = new RelayCommand(() => OpenFolder(Path.GetDirectoryName(_services.Paths.TrustedManifestKeyFile)!));
        OpenLicensesCommand = new RelayCommand(OpenLicenses);
        ResetCommand = new AsyncRelayCommand(ResetAsync);

        LocalizationService.Instance.LanguageChanged += (_, _) =>
        {
            OnPropertyChanged(nameof(IsArabic));
            OnPropertyChanged(nameof(IsEnglish));
            OnPropertyChanged(nameof(TaskStatusText));
        };
    }

    public bool IsArabic
    {
        get => _language.Equals("ar", StringComparison.OrdinalIgnoreCase);
        set
        {
            if (value) SetLanguage("ar");
        }
    }

    public bool IsEnglish
    {
        get => !IsArabic;
        set
        {
            if (value) SetLanguage("en");
        }
    }

    public UpdatePolicy UpdatePolicy
    {
        get => _updatePolicy;
        set => SetProperty(ref _updatePolicy, value);
    }

    public string ManifestUrl
    {
        get => _manifestUrl;
        set => SetProperty(ref _manifestUrl, value);
    }

    public bool RequireSignature
    {
        get => _requireSignature;
        set
        {
            if (SetProperty(ref _requireSignature, value)) OnPropertyChanged(nameof(SignatureStatus));
        }
    }

    public string SignatureStatus => RequireSignature
        ? LocalizationService.Instance["Updates.SignatureOn"]
        : LocalizationService.Instance["Updates.SignatureOff"];

    public bool AutoCheck
    {
        get => _autoCheck;
        set => SetProperty(ref _autoCheck, value);
    }

    public int UpdateIntervalHours
    {
        get => _updateIntervalHours;
        set => SetProperty(ref _updateIntervalHours, Math.Clamp(value, 1, 720));
    }

    public bool LaunchWithWindows
    {
        get => _launchWithWindows;
        set => SetProperty(ref _launchWithWindows, value);
    }

    public bool MinimizeToTray
    {
        get => _minimizeToTray;
        set => SetProperty(ref _minimizeToTray, value);
    }

    public bool AutoHideHud
    {
        get => _autoHideHud;
        set => SetProperty(ref _autoHideHud, value);
    }

    public int HudTimeoutSeconds
    {
        get => _hudTimeoutSeconds;
        set => SetProperty(ref _hudTimeoutSeconds, Math.Clamp(value, 0, 30));
    }

    public bool HdrPassthrough
    {
        get => _hdrPassthrough;
        set => SetProperty(ref _hdrPassthrough, value);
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
        ? LocalizationService.Instance["Settings.SchedulerEnabled"]
        : LocalizationService.Instance["Settings.SchedulerDisabled"];

    public bool IsSaving
    {
        get => _isSaving;
        private set
        {
            if (SetProperty(ref _isSaving, value))
            {
                (SaveCommand as AsyncRelayCommand)?.RaiseCanExecuteChanged();
            }
        }
    }

    public bool IsSchedulerBusy
    {
        get => _isSchedulerBusy;
        private set
        {
            if (SetProperty(ref _isSchedulerBusy, value))
            {
                (EnableSchedulerCommand as AsyncRelayCommand)?.RaiseCanExecuteChanged();
                (DisableSchedulerCommand as AsyncRelayCommand)?.RaiseCanExecuteChanged();
            }
        }
    }

    public string Version => Assembly.GetEntryAssembly()?.GetName().Version?.ToString(3) ?? "1.0.0";
    public string Build => File.GetLastWriteTime(Assembly.GetEntryAssembly()?.Location ?? "").ToString("yyyy.MM.dd");
    public string KeyPath => _services.Paths.TrustedManifestKeyFile;
    public bool KeyPresent => File.Exists(KeyPath);
    public string KeyStatus => KeyPresent
        ? Path.GetFileName(KeyPath)
        : LocalizationService.Instance["Settings.NoKey"];

    public ICommand SaveCommand { get; }
    public ICommand VerifyManifestCommand { get; }
    public ICommand EnableSchedulerCommand { get; }
    public ICommand DisableSchedulerCommand { get; }
    public ICommand OpenDataCommand { get; }
    public ICommand OpenInstallCommand { get; }
    public ICommand OpenKeyFolderCommand { get; }
    public ICommand OpenLicensesCommand { get; }
    public ICommand ResetCommand { get; }

    public async Task RefreshAsync()
    {
        TaskInstalled = await _scheduler.IsInstalledAsync().ConfigureAwait(true);
        OnPropertyChanged(nameof(KeyPresent));
        OnPropertyChanged(nameof(KeyStatus));
        OnPropertyChanged(nameof(SignatureStatus));
    }

    private void SetLanguage(string language)
    {
        if (string.Equals(_language, language, StringComparison.OrdinalIgnoreCase)) return;
        _language = language;
        LocalizationService.Instance.SetLanguage(language);
        OnPropertyChanged(nameof(IsArabic));
        OnPropertyChanged(nameof(IsEnglish));
        _ = _settings.UpdateAsync(s => s.Language = language);
    }

    private async Task SaveAsync()
    {
        IsSaving = true;
        try
        {
            if (!Uri.TryCreate(ManifestUrl, UriKind.Absolute, out var manifestUri) ||
                manifestUri.Scheme != Uri.UriSchemeHttps)
            {
                _services.Toasts.Warning(LocalizationService.Instance["Settings.Url"],
                    LocalizationService.Instance["Updates.ManifestHint"]);
                return;
            }

            try
            {
                _startup.SetEnabled(LaunchWithWindows);
            }
            catch (Exception ex)
            {
                _log.Warn("Settings", $"Startup entry could not be changed: {ex.Message}");
            }

            await _settings.UpdateAsync(s =>
            {
                s.Language = _language;
                s.UpdatePolicy = UpdatePolicy;
                s.ManifestUrl = ManifestUrl;
                s.RequireManifestSignature = RequireSignature;
                s.AutoCheckUpdates = AutoCheck;
                s.UpdateCheckIntervalHours = UpdateIntervalHours;
                s.LaunchWithWindows = LaunchWithWindows;
                s.MinimizeToTray = MinimizeToTray;
                s.PlayerAutoHideHud = AutoHideHud;
                s.PlayerHudTimeoutSeconds = HudTimeoutSeconds;
                s.PlayerPreferHdrPassthrough = HdrPassthrough;
            }).ConfigureAwait(true);

            LocalizationService.Instance.SetLanguage(_language);
            _services.Toasts.Success(LocalizationService.Instance["Settings.Saved"],
                LocalizationService.Instance["Common.Done"]);
        }
        catch (Exception ex)
        {
            _log.Error("Settings", ex);
            _services.Toasts.Error(LocalizationService.Instance["Shell.Toast.ErrorTitle"], ex.Message);
        }
        finally
        {
            IsSaving = false;
        }
    }

    private async Task VerifyManifestAsync()
    {
        try
        {
            var key = _settings.Current.ManifestPublicKeyPem;
            if (string.IsNullOrWhiteSpace(key) && File.Exists(_services.Paths.TrustedManifestKeyFile))
            {
                key = await File.ReadAllTextAsync(_services.Paths.TrustedManifestKeyFile).ConfigureAwait(true);
            }

            await _services.Manifest.FetchAsync(
                ManifestUrl,
                new ManifestSignatureOptions(RequireSignature, key)).ConfigureAwait(true);
            _services.Toasts.Success(LocalizationService.Instance["Settings.Verify"],
                LocalizationService.Instance["Settings.VerifySuccess"]);
        }
        catch (Exception ex)
        {
            _services.Toasts.Error(LocalizationService.Instance["Settings.VerifyFailed"], ex.Message);
        }
    }

    private async Task EnableSchedulerAsync()
    {
        IsSchedulerBusy = true;
        try
        {
            var result = await _scheduler.EnableAsync().ConfigureAwait(true);
            if (result.Success)
            {
                TaskInstalled = true;
                _services.Toasts.Success(LocalizationService.Instance["Settings.Scheduler"],
                    LocalizationService.Instance["Settings.SchedulerEnabled"]);
            }
            else
            {
                _services.Toasts.Error(LocalizationService.Instance["Settings.Scheduler"], result.Error ?? "");
            }
        }
        finally
        {
            IsSchedulerBusy = false;
        }
    }

    private async Task DisableSchedulerAsync()
    {
        IsSchedulerBusy = true;
        try
        {
            var result = await _scheduler.DisableAsync().ConfigureAwait(true);
            if (result.Success)
            {
                TaskInstalled = false;
                _services.Toasts.Success(LocalizationService.Instance["Settings.Scheduler"],
                    LocalizationService.Instance["Settings.SchedulerDisabled"]);
            }
            else
            {
                _services.Toasts.Error(LocalizationService.Instance["Settings.Scheduler"], result.Error ?? "");
            }
        }
        finally
        {
            IsSchedulerBusy = false;
        }
    }

    private async Task ResetAsync()
    {
        var confirm = MessageBox.Show(
            LocalizationService.Instance["Tools.ResetConfirm"],
            LocalizationService.Instance["Settings.Reset"],
            MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (confirm != MessageBoxResult.Yes) return;

        var defaults = AppSettings.CreateDefault();
        await _settings.SaveAsync(defaults).ConfigureAwait(true);
        LocalizationService.Instance.SetLanguage(defaults.Language);
        _language = defaults.Language;
        OnPropertyChanged(nameof(IsArabic));
        OnPropertyChanged(nameof(IsEnglish));
        UpdatePolicy = defaults.UpdatePolicy;
        ManifestUrl = defaults.ManifestUrl;
        RequireSignature = defaults.RequireManifestSignature;
        AutoCheck = defaults.AutoCheckUpdates;
        UpdateIntervalHours = defaults.UpdateCheckIntervalHours;
        LaunchWithWindows = defaults.LaunchWithWindows;
        MinimizeToTray = defaults.MinimizeToTray;
        AutoHideHud = defaults.PlayerAutoHideHud;
        HudTimeoutSeconds = defaults.PlayerHudTimeoutSeconds;
        HdrPassthrough = defaults.PlayerPreferHdrPassthrough;
        var result = await _scheduler.IsInstalledAsync().ConfigureAwait(true);
        TaskInstalled = result;
        _services.Toasts.Success(LocalizationService.Instance["Settings.Reset"],
            LocalizationService.Instance["Settings.Saved"]);
    }

    private void OpenLicenses()
    {
        var folder = Path.Combine(_services.Paths.InstallRoot, "licenses");
        OpenFolder(folder);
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
}
