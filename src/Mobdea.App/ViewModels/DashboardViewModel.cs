using System.Collections.ObjectModel;
using System.Windows.Input;
using Mobdea.App.Localization;
using Mobdea.App.Services;
using Mobdea.Core.Infrastructure;
using Mobdea.Core.Models;
using Mobdea.Core.Services;

namespace Mobdea.App.ViewModels;

public sealed record ActivityItem(string Time, string Category, string Message);

public sealed class DashboardViewModel : ObservableObject, IRefreshable
{
    private readonly AppServices _services;
    private readonly INavigationService _navigation;
    private readonly Log _log;
    private GpuReport _gpu = GpuReport.Empty;
    private string _gpuName = "—";
    private string _gpuMemory = "—";
    private string _decoderName = "—";
    private string _profileName = "—";
    private int _packageCount;
    private bool _playerEngineInstalled;
    private bool _isHealthy;
    private bool _isAdmin;
    private string _lastCheckText = "—";
    private bool _isRefreshing;

    public DashboardViewModel(AppServices services, INavigationService navigation)
    {
        _services = services;
        _navigation = navigation;
        _log = services.Log;
        IsAdmin = ElevationService.IsAdministrator;

        OptimizeGpuCommand = new AsyncRelayCommand(OptimizeGpuAsync);
        RefreshCommand = new AsyncRelayCommand(RefreshAsync);
        OpenCodecsCommand = new RelayCommand(() => _navigation.Navigate(PageKey.Codecs));
        OpenPlayerCommand = new RelayCommand(() => _navigation.Navigate(PageKey.Player));
        OpenUpdatesCommand = new RelayCommand(() => _navigation.Navigate(PageKey.Updates));
        OpenToolsCommand = new RelayCommand(() => _navigation.Navigate(PageKey.Tools));

        LocalizationService.Instance.LanguageChanged += (_, _) => RefreshTexts();
    }

    public ObservableCollection<ActivityItem> RecentActivity { get; } = [];

    public string GpuName
    {
        get => _gpuName;
        private set => SetProperty(ref _gpuName, value);
    }

    public string GpuMemory
    {
        get => _gpuMemory;
        private set => SetProperty(ref _gpuMemory, value);
    }

    public string DecoderName
    {
        get => _decoderName;
        private set => SetProperty(ref _decoderName, value);
    }

    public string ProfileName
    {
        get => _profileName;
        private set => SetProperty(ref _profileName, value);
    }

    public int PackageCount
    {
        get => _packageCount;
        private set => SetProperty(ref _packageCount, value);
    }

    public bool PlayerEngineInstalled
    {
        get => _playerEngineInstalled;
        private set => SetProperty(ref _playerEngineInstalled, value);
    }

    public bool IsHealthy
    {
        get => _isHealthy;
        private set
        {
            if (SetProperty(ref _isHealthy, value))
            {
                OnPropertyChanged(nameof(HealthText));
                OnPropertyChanged(nameof(HealthDetail));
                OnPropertyChanged(nameof(StatusText));
            }
        }
    }

    public bool IsAdmin
    {
        get => _isAdmin;
        private set
        {
            if (SetProperty(ref _isAdmin, value))
            {
                OnPropertyChanged(nameof(AdminHint));
            }
        }
    }

    public string LastCheckText
    {
        get => _lastCheckText;
        private set => SetProperty(ref _lastCheckText, value);
    }

    public bool IsRefreshing
    {
        get => _isRefreshing;
        private set => SetProperty(ref _isRefreshing, value);
    }

    public string StatusText => IsHealthy
        ? LocalizationService.Instance["Dashboard.Protected"]
        : LocalizationService.Instance["Dashboard.Attention"];

    public string HealthText => PackageCount == 0
        ? LocalizationService.Instance["Dashboard.Health.Missing"]
        : IsHealthy
            ? LocalizationService.Instance["Dashboard.Health.Good"]
            : LocalizationService.Instance["Dashboard.Health.Partial"];

    public string HealthDetail => IsHealthy
        ? LocalizationService.Instance["Dashboard.Health.Good"]
        : LocalizationService.Instance["Dashboard.Health.Partial"];

    public string AdminHint => IsAdmin
        ? LocalizationService.Instance["Dashboard.ElevatedHint"]
        : LocalizationService.Instance["Dashboard.StandardHint"];

    public string GpuDetail => _gpu.Preferred is null
        ? LocalizationService.Instance["Codecs.NoGpu"]
        : $"{_gpu.Preferred.VendorDisplay} · {GpuDetectionService.FormatBytes(_gpu.Preferred.DedicatedMemoryBytes)}";

    public ICommand OptimizeGpuCommand { get; }
    public ICommand RefreshCommand { get; }
    public ICommand OpenCodecsCommand { get; }
    public ICommand OpenPlayerCommand { get; }
    public ICommand OpenUpdatesCommand { get; }
    public ICommand OpenToolsCommand { get; }

    public async Task RefreshAsync()
    {
        if (IsRefreshing) return;
        IsRefreshing = true;
        try
        {
            _gpu = await Task.Run(() => _services.Gpu.Detect()).ConfigureAwait(true);
            await _services.State.LoadAsync().ConfigureAwait(true);
            var settings = _services.Settings.Current;

            GpuName = _gpu.Preferred?.Name ?? LocalizationService.Instance["Codecs.NoGpu"];
            GpuMemory = GpuDetectionService.FormatBytes(_gpu.Preferred?.DedicatedMemoryBytes);
            DecoderName = LavVideoConfigurator.Describe(_gpu.Preferred?.RecommendedDecoder ?? HardwareDecoder.None);
            PackageCount = _services.State.Current.Packages.Count;
            PlayerEngineInstalled = File.Exists(_services.Paths.MpvLibrary);
            ProfileName = LocalizationService.Instance[$"Profile.{settings.InstallProfile}.Name"];
            LastCheckText = settings.LastUpdateCheck is { } check
                ? check.LocalDateTime.ToString("g")
                : LocalizationService.Instance["Dashboard.Never"];
            IsHealthy = PackageCount > 0 && File.Exists(_services.Paths.MpvLibrary);

            RecentActivity.Clear();
            foreach (var entry in _log.Recent
                         .Where(e => e.Level is LogLevel.Info or LogLevel.Warning or LogLevel.Error)
                         .Reverse()
                         .Take(5))
            {
                RecentActivity.Add(new ActivityItem(
                    entry.At.ToLocalTime().ToString("HH:mm"),
                    entry.Category,
                    entry.Message.Length > 140 ? entry.Message[..140] + "…" : entry.Message));
            }

            OnPropertyChanged(nameof(GpuDetail));
            OnPropertyChanged(nameof(HealthText));
            OnPropertyChanged(nameof(HealthDetail));
            OnPropertyChanged(nameof(StatusText));
            OnPropertyChanged(nameof(AdminHint));
        }
        catch (Exception ex)
        {
            _log.Error("Dashboard", ex);
        }
        finally
        {
            IsRefreshing = false;
        }
    }

    private async Task OptimizeGpuAsync()
    {
        try
        {
            var report = _gpu.Preferred is null ? await Task.Run(() => _services.Gpu.Detect()) : _gpu;
            var decoder = _services.Gpu.GetRecommendedDecoder(report);
            var applied = _services.Lav.Apply(decoder);
            await _services.Settings.UpdateAsync(s =>
            {
                s.PreferredDecoderOverride = decoder;
                s.PlayerHardwareDecoder = decoder.ToString();
            }).ConfigureAwait(true);

            _services.Toasts.Success(
                LocalizationService.Instance["Dashboard.Optimized"],
                applied
                    ? string.Format(LocalizationService.Instance["Codecs.DecoderApplied"],
                        LavVideoConfigurator.Describe(decoder))
                    : LocalizationService.Instance["Codecs.InstallFailed"]);

            await RefreshAsync();
        }
        catch (Exception ex)
        {
            _log.Error("Dashboard", ex);
            _services.Toasts.Error(LocalizationService.Instance["Shell.Toast.ErrorTitle"], ex.Message);
        }
    }

    private void RefreshTexts()
    {
        ProfileName = LocalizationService.Instance[$"Profile.{_services.Settings.Current.InstallProfile}.Name"];
        LastCheckText = _services.Settings.Current.LastUpdateCheck is { } check
            ? check.LocalDateTime.ToString("g")
            : LocalizationService.Instance["Dashboard.Never"];
        OnPropertyChanged(nameof(StatusText));
        OnPropertyChanged(nameof(HealthText));
        OnPropertyChanged(nameof(HealthDetail));
        OnPropertyChanged(nameof(AdminHint));
        OnPropertyChanged(nameof(GpuDetail));
    }
}
