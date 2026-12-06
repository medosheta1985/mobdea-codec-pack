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

public sealed class ProfileCardViewModel : ObservableObject
{
    private readonly Action<ProfileCardViewModel> _select;
    private bool _isSelected;

    public ProfileCardViewModel(InstallProfileDefinition definition, Action<ProfileCardViewModel> select)
    {
        Definition = definition;
        _select = select;
        SelectCommand = new RelayCommand(() => _select(this));
    }

    public InstallProfileDefinition Definition { get; }
    public InstallProfileKind Kind => Definition.Kind;
    public string Name => LocalizationService.Instance[Definition.DisplayNameKey];
    public string Tagline => LocalizationService.Instance[Definition.TaglineKey];
    public string Description => LocalizationService.Instance[Definition.DescriptionKey];
    public IReadOnlyList<string> Features => Definition.FeatureKeys
        .Select(k => LocalizationService.Instance[k])
        .ToArray();
    public string FeatureSummary => string.Join("  ·  ", Features.Take(3));
    public bool IsRecommended => Definition.IsRecommended;
    public ICommand SelectCommand { get; }

    public bool IsSelected
    {
        get => _isSelected;
        set => SetProperty(ref _isSelected, value);
    }

    public void RaiseLocalized()
    {
        OnPropertyChanged(nameof(Name));
        OnPropertyChanged(nameof(Tagline));
        OnPropertyChanged(nameof(Description));
        OnPropertyChanged(nameof(Features));
        OnPropertyChanged(nameof(FeatureSummary));
    }
}

public sealed class CodecItemViewModel : ObservableObject
{
    private readonly CodecManagerViewModel _owner;
    private bool _isSelected;
    private bool _isInstalled;
    private string _versionText = "";

    public CodecItemViewModel(CodecManagerViewModel owner, CodecComponentDefinition definition, bool selected)
    {
        _owner = owner;
        Definition = definition;
        _isSelected = definition.Required || selected;
    }

    public CodecComponentDefinition Definition { get; }
    public string Id => Definition.Id;
    public string Name => LocalizationService.Instance[Definition.DisplayNameKey];
    public string Description => LocalizationService.Instance[Definition.DescriptionKey];
    public string LicenseNote => Definition.LicenseNote ?? "";
    public bool HasLicense => !string.IsNullOrWhiteSpace(Definition.LicenseNote);
    public bool IsRequired => Definition.Required;
    public bool CanToggle => !Definition.Required;
    public string EstimatedSize => Definition.EstimatedBytes > 0
        ? GpuDetectionService.FormatBytes(Definition.EstimatedBytes)
        : "";

    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (Definition.Required) value = true;
            if (!SetProperty(ref _isSelected, value)) return;
            if (!Definition.Required) _owner.OnComponentSelectionChanged(this);
        }
    }

    public bool IsInstalled
    {
        get => _isInstalled;
        set
        {
            if (SetProperty(ref _isInstalled, value))
            {
                OnPropertyChanged(nameof(StatusText));
            }
        }
    }

    public string VersionText
    {
        get => _versionText;
        set => SetProperty(ref _versionText, value);
    }

    public string StatusText => IsInstalled
        ? LocalizationService.Instance["Common.Installed"]
        : LocalizationService.Instance["Common.NotInstalled"];

    public void SetSelectedSilent(bool value)
    {
        if (Definition.Required) value = true;
        if (_isSelected == value) return;
        _isSelected = value;
        OnPropertyChanged(nameof(IsSelected));
    }

    public void RaiseLocalized()
    {
        OnPropertyChanged(nameof(Name));
        OnPropertyChanged(nameof(Description));
        OnPropertyChanged(nameof(StatusText));
    }
}

public sealed class CodecCategoryViewModel : ObservableObject
{
    public CodecCategoryViewModel(CodecCategoryDefinition definition, IEnumerable<CodecItemViewModel> items)
    {
        Definition = definition;
        Items = new ObservableCollection<CodecItemViewModel>(items);
    }

    public CodecCategoryDefinition Definition { get; }
    public string Title => LocalizationService.Instance[Definition.DisplayNameKey];
    public string Glyph => Definition.Glyph;
    public ObservableCollection<CodecItemViewModel> Items { get; }

    public void RaiseLocalized()
    {
        OnPropertyChanged(nameof(Title));
        foreach (var item in Items) item.RaiseLocalized();
    }
}

public sealed class AssociationViewModel : ObservableObject
{
    private bool _isSelected;

    public AssociationViewModel(FileAssociationDefinition definition, bool selected)
    {
        Definition = definition;
        _isSelected = selected;
    }

    public FileAssociationDefinition Definition { get; }
    public string Extension => Definition.Extension;
    public string MediaType => Definition.MediaType;
    public string Description => LocalizationService.Instance[Definition.DescriptionKey];

    public bool IsSelected
    {
        get => _isSelected;
        set => SetProperty(ref _isSelected, value);
    }

    public void RaiseLocalized() => OnPropertyChanged(nameof(Description));
}

public sealed class DecoderOptionViewModel : ObservableObject
{
    private readonly Action<DecoderOptionViewModel> _select;
    private bool _isSelected;

    public DecoderOptionViewModel(HardwareDecoder decoder, bool recommended, Action<DecoderOptionViewModel> select)
    {
        Decoder = decoder;
        IsRecommended = recommended;
        _select = select;
    }

    public HardwareDecoder Decoder { get; }
    public bool IsRecommended { get; }
    public string Name => DecoderNames.Describe(Decoder);
    public string Description => DecoderNames.Description(Decoder);

    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (SetProperty(ref _isSelected, value) && value) _select(this);
        }
    }

    public void SetSelectedSilent(bool value)
    {
        _isSelected = value;
        OnPropertyChanged(nameof(IsSelected));
    }

    public void RaiseLocalized()
    {
        OnPropertyChanged(nameof(Name));
        OnPropertyChanged(nameof(Description));
    }
}

internal static class DecoderNames
{
    public static string Describe(HardwareDecoder decoder) => decoder switch
    {
        HardwareDecoder.None => LocalizationService.Instance["Decoder.None"],
        HardwareDecoder.NvidiaCuda => "CUDA / NVDEC",
        HardwareDecoder.IntelQuickSync => "Intel QuickSync",
        HardwareDecoder.Dxva2Native => "DXVA2 Native",
        HardwareDecoder.Dxva2CopyBack => "DXVA2 Copy-Back",
        HardwareDecoder.D3D11Native => "D3D11 Native",
        HardwareDecoder.D3D11CopyBack => "D3D11 Copy-Back",
        _ => decoder.ToString()
    };

    public static string Description(HardwareDecoder decoder) => decoder switch
    {
        HardwareDecoder.None => LocalizationService.Instance["Decoder.None.Description"],
        HardwareDecoder.NvidiaCuda => LocalizationService.Instance["Decoder.Cuda.Description"],
        HardwareDecoder.IntelQuickSync => LocalizationService.Instance["Decoder.Qsv.Description"],
        HardwareDecoder.Dxva2Native => LocalizationService.Instance["Decoder.DxvaNative.Description"],
        HardwareDecoder.Dxva2CopyBack => LocalizationService.Instance["Decoder.DxvaCopy.Description"],
        HardwareDecoder.D3D11Native => LocalizationService.Instance["Decoder.D3D11.Description"],
        HardwareDecoder.D3D11CopyBack => LocalizationService.Instance["Decoder.D3D11Copy.Description"],
        _ => ""
    };
}

public sealed class CodecManagerViewModel : ObservableObject, IRefreshable
{
    private readonly AppServices _services;
    private readonly INavigationService _navigation;
    private readonly CodecInstallService _installer;
    private readonly LavVideoConfigurator _lav;
    private readonly GpuDetectionService _gpuService;
    private readonly FileAssociationService _associations;
    private readonly ThumbnailProviderService _thumbnails;
    private readonly InstallationStateStore _state;
    private readonly SettingsService _settings;
    private readonly Log _log;

    private bool _suppressSelection;
    private ProfileCardViewModel? _selectedProfile;
    private GpuReport _gpu = GpuReport.Empty;
    private DecoderOptionViewModel? _selectedDecoder;
    private bool _isInstalling;
    private double _installProgress;
    private string _installProgressText = "";
    private string _installLog = "";
    private string _gpuName = "—";
    private string _gpuDetail = "—";
    private string _gpuMemory = "—";
    private bool _enableThumbnails;
    private bool _enableAssociations;
    private bool _isBusy;
    private int _selectedCount;
    private string _estimatedDownload = "—";

    public CodecManagerViewModel(AppServices services, INavigationService navigation)
    {
        _services = services;
        _navigation = navigation;
        _installer = services.Installer;
        _lav = services.Lav;
        _gpuService = services.Gpu;
        _associations = services.Associations;
        _thumbnails = services.Thumbnails;
        _state = services.State;
        _settings = services.Settings;
        _log = services.Log;

        var current = _settings.Current;
        _enableThumbnails = current.EnableExplorerThumbnails;
        _enableAssociations = current.EnableFileAssociations;
        var selectedIds = new HashSet<string>(current.EnabledComponents, StringComparer.OrdinalIgnoreCase);
        var profileKind = Enum.TryParse<InstallProfileKind>(current.InstallProfile, ignoreCase: true, out var parsed)
            ? parsed
            : InstallProfileKind.Standard;
        if (selectedIds.Count == 0)
        {
            selectedIds = new HashSet<string>(CodecCatalog.GetComponentsFor(profileKind), StringComparer.OrdinalIgnoreCase);
        }

        foreach (var profile in CodecCatalog.Profiles)
        {
            Profiles.Add(new ProfileCardViewModel(profile, SelectProfile));
        }

        foreach (var category in CodecCatalog.Categories)
        {
            var items = category.Components.Select(c => new CodecItemViewModel(this, c, selectedIds.Contains(c.Id)));
            Categories.Add(new CodecCategoryViewModel(category, items));
        }

        foreach (var association in FileAssociationCatalog.All)
        {
            Associations.Add(new AssociationViewModel(association, true));
        }

        _selectedProfile = Profiles.FirstOrDefault(p => p.Kind == profileKind) ?? Profiles[1];
        _selectedProfile.IsSelected = true;

        InstallCommand = new AsyncRelayCommand(InstallAsync, () => !IsInstalling && SelectedCount > 0);
        ApplyDecoderCommand = new AsyncRelayCommand(ApplyDecoderAsync);
        RefreshCommand = new AsyncRelayCommand(RefreshAsync);
        RegisterAssociationsCommand = new AsyncRelayCommand(RegisterAssociationsAsync);
        SelectAllVideoCommand = new RelayCommand(() => SetAssociations(includeVideo: true, includeAudio: false, selected: true));
        SelectAllAudioCommand = new RelayCommand(() => SetAssociations(includeVideo: false, includeAudio: true, selected: true));
        ClearAssociationsCommand = new RelayCommand(() => SetAssociations(includeVideo: true, includeAudio: true, selected: false));
        OpenDefaultAppsCommand = new RelayCommand(OpenDefaultApps);
        RepairCommand = new RelayCommand(() => _navigation.Navigate(PageKey.Tools));
        ClearLogCommand = new RelayCommand(() => InstallLog = "");
        DetectGpuCommand = new AsyncRelayCommand(DetectGpuAsync);
        OpenIcarosConfigCommand = new RelayCommand(OpenIcarosConfig);

        LocalizationService.Instance.LanguageChanged += (_, _) => RaiseLocalized();

        RecalculateSelection();
    }

    public ObservableCollection<ProfileCardViewModel> Profiles { get; } = [];
    public ObservableCollection<CodecCategoryViewModel> Categories { get; } = [];
    public ObservableCollection<AssociationViewModel> Associations { get; } = [];
    public ObservableCollection<DecoderOptionViewModel> DecoderOptions { get; } = [];

    public ProfileCardViewModel? SelectedProfile
    {
        get => _selectedProfile;
        private set
        {
            if (SetProperty(ref _selectedProfile, value))
            {
                OnPropertyChanged(nameof(SelectedProfileName));
            }
        }
    }

    public string SelectedProfileName => SelectedProfile?.Name ?? "—";

    public GpuReport Gpu => _gpu;

    public string GpuName
    {
        get => _gpuName;
        private set => SetProperty(ref _gpuName, value);
    }

    public string GpuDetail
    {
        get => _gpuDetail;
        private set => SetProperty(ref _gpuDetail, value);
    }

    public string GpuMemory
    {
        get => _gpuMemory;
        private set => SetProperty(ref _gpuMemory, value);
    }

    public bool HasGpu => _gpu.Preferred is not null;

    public bool IsInstalling
    {
        get => _isInstalling;
        private set
        {
            if (SetProperty(ref _isInstalling, value))
            {
                OnPropertyChanged(nameof(IsBusy));
                (InstallCommand as AsyncRelayCommand)?.RaiseCanExecuteChanged();
            }
        }
    }

    public bool IsBusy
    {
        get => _isBusy;
        private set => SetProperty(ref _isBusy, value);
    }

    public double InstallProgress
    {
        get => _installProgress;
        private set => SetProperty(ref _installProgress, value);
    }

    public string InstallProgressText
    {
        get => _installProgressText;
        private set => SetProperty(ref _installProgressText, value);
    }

    public string InstallLog
    {
        get => _installLog;
        private set => SetProperty(ref _installLog, value);
    }

    public bool EnableThumbnails
    {
        get => _enableThumbnails;
        set
        {
            if (!SetProperty(ref _enableThumbnails, value)) return;
            if (!_suppressSelection && !IsInstalling)
            {
                _ = SetThumbnailStateAsync(value);
            }
        }
    }

    public bool EnableAssociations
    {
        get => _enableAssociations;
        set => SetProperty(ref _enableAssociations, value);
    }

    public int SelectedCount
    {
        get => _selectedCount;
        private set
        {
            if (SetProperty(ref _selectedCount, value))
            {
                OnPropertyChanged(nameof(SelectionSummary));
                (InstallCommand as AsyncRelayCommand)?.RaiseCanExecuteChanged();
            }
        }
    }

    public string SelectionSummary =>
        $"{SelectedCount} {LocalizationService.Instance["Codecs.ComponentsSelected"]}";

    public string EstimatedDownload
    {
        get => _estimatedDownload;
        private set => SetProperty(ref _estimatedDownload, value);
    }

    public ICommand InstallCommand { get; }
    public ICommand ApplyDecoderCommand { get; }
    public ICommand RefreshCommand { get; }
    public ICommand RegisterAssociationsCommand { get; }
    public ICommand SelectAllVideoCommand { get; }
    public ICommand SelectAllAudioCommand { get; }
    public ICommand ClearAssociationsCommand { get; }
    public ICommand OpenDefaultAppsCommand { get; }
    public ICommand RepairCommand { get; }
    public ICommand ClearLogCommand { get; }
    public ICommand DetectGpuCommand { get; }
    public ICommand OpenIcarosConfigCommand { get; }
    public bool HasIcarosConfig => File.Exists(_thumbnails.IcarosConfigPath);

    public async Task RefreshAsync()
    {
        IsBusy = true;
        try
        {
            await _state.LoadAsync().ConfigureAwait(true);
            await DetectGpuAsync().ConfigureAwait(true);
            RefreshInstallationStatus();
            var current = _settings.Current;
            _suppressSelection = true;
            EnableThumbnails = current.EnableExplorerThumbnails;
            EnableAssociations = current.EnableFileAssociations;
            _suppressSelection = false;
        }
        catch (Exception ex)
        {
            _log.Error("CodecManager", ex);
        }
        finally
        {
            IsBusy = false;
        }
    }

    internal void OnComponentSelectionChanged(CodecItemViewModel item)
    {
        if (_suppressSelection) return;
        _suppressSelection = true;
        SelectProfile(Profiles.First(p => p.Kind == InstallProfileKind.Custom), applyComponents: false);
        _suppressSelection = false;
        RecalculateSelection();
    }

    private void SelectProfile(ProfileCardViewModel profile) => SelectProfile(profile, applyComponents: true);

    private void SelectProfile(ProfileCardViewModel profile, bool applyComponents)
    {
        foreach (var card in Profiles) card.IsSelected = ReferenceEquals(card, profile);
        SelectedProfile = profile;
        if (applyComponents && profile.Kind != InstallProfileKind.Custom)
        {
            var ids = new HashSet<string>(CodecCatalog.GetComponentsFor(profile.Kind), StringComparer.OrdinalIgnoreCase);
            _suppressSelection = true;
            foreach (var item in AllItems()) item.SetSelectedSilent(ids.Contains(item.Id));
            _suppressSelection = false;
        }

        RecalculateSelection();
    }

    private void RecalculateSelection()
    {
        var selected = AllItems().Where(i => i.IsSelected).ToArray();
        SelectedCount = selected.Length;
        var packages = CodecCatalog.GetPackageIds(selected.Select(i => i.Id));
        var estimate = selected
            .GroupBy(i => CodecCatalog.FindComponent(i.Id)?.PackageIds.FirstOrDefault() ?? i.Id)
            .Sum(g => g.Max(i => i.Definition.EstimatedBytes));
        EstimatedDownload = GpuDetectionService.FormatBytes(estimate);
        OnPropertyChanged(nameof(SelectionSummary));
    }

    private IEnumerable<CodecItemViewModel> AllItems() => Categories.SelectMany(c => c.Items);

    private async Task DetectGpuAsync()
    {
        try
        {
            _gpu = await Task.Run(() => _gpuService.Detect()).ConfigureAwait(true);
            GpuName = _gpu.Preferred?.Name ?? LocalizationService.Instance["Codecs.NoGpu"];
            GpuMemory = GpuDetectionService.FormatBytes(_gpu.Preferred?.DedicatedMemoryBytes);
            GpuDetail = _gpu.Preferred is null
                ? _gpu.Summary
                : $"{_gpu.Preferred.VendorDisplay} · {_gpu.Preferred.DriverVersion}";
            OnPropertyChanged(nameof(HasGpu));
            BuildDecoderOptions();
        }
        catch (Exception ex)
        {
            _log.Error("CodecManager", ex);
        }
    }

    private void BuildDecoderOptions()
    {
        var recommended = _gpu.Preferred?.RecommendedDecoder ?? HardwareDecoder.None;
        var supported = _gpu.Preferred?.SupportedDecoders
                        ?? [HardwareDecoder.None];
        var allowed = supported
            .Concat([HardwareDecoder.None])
            .Distinct()
            .OrderBy(d => Order(d));
        DecoderOptions.Clear();
        foreach (var decoder in allowed)
        {
            DecoderOptions.Add(new DecoderOptionViewModel(decoder, decoder == recommended, SelectDecoder));
        }

        var preferred = _settings.Current.PreferredDecoderOverride ?? recommended;
        if (!DecoderOptions.Any(o => o.Decoder == preferred))
        {
            preferred = recommended;
        }

        foreach (var option in DecoderOptions)
        {
            option.SetSelectedSilent(option.Decoder == preferred);
        }
        _selectedDecoder = DecoderOptions.FirstOrDefault(o => o.Decoder == preferred) ?? DecoderOptions.FirstOrDefault();
    }

    private static int Order(HardwareDecoder decoder) => decoder switch
    {
        HardwareDecoder.D3D11Native => 0,
        HardwareDecoder.D3D11CopyBack => 1,
        HardwareDecoder.Dxva2Native => 2,
        HardwareDecoder.Dxva2CopyBack => 3,
        HardwareDecoder.NvidiaCuda => 4,
        HardwareDecoder.IntelQuickSync => 5,
        _ => 9
    };

    private void SelectDecoder(DecoderOptionViewModel option)
    {
        foreach (var other in DecoderOptions.Where(o => !ReferenceEquals(o, option))) other.SetSelectedSilent(false);
        _selectedDecoder = option;
    }

    private async Task ApplyDecoderAsync()
    {
        if (_selectedDecoder is null) return;
        var applied = _lav.Apply(_selectedDecoder.Decoder);
        await _settings.UpdateAsync(s =>
        {
            s.PreferredDecoderOverride = _selectedDecoder.Decoder;
            s.PlayerHardwareDecoder = _selectedDecoder.Decoder.ToString();
        }).ConfigureAwait(true);

        _services.Toasts.Success(
            LocalizationService.Instance["Codecs.GpuTitle"],
            applied
                ? string.Format(LocalizationService.Instance["Codecs.DecoderApplied"], _selectedDecoder.Name)
                : LocalizationService.Instance["Codecs.InstallFailed"]);
    }

    private async Task InstallAsync()
    {
        var selected = AllItems().Where(i => i.IsSelected).Select(i => i.Id).ToArray();
        if (selected.Length == 0)
        {
            _services.Toasts.Warning(LocalizationService.Instance["Codecs.Selection"],
                LocalizationService.Instance["Codecs.NoSelection"]);
            return;
        }

        IsInstalling = true;
        InstallProgress = 0;
        InstallProgressText = LocalizationService.Instance["Codecs.Installing"];
        InstallLog = "";
        var builder = new StringBuilder();
        try
        {
            await _settings.UpdateAsync(s =>
            {
                s.InstallProfile = SelectedProfile?.Kind.ToString() ?? nameof(InstallProfileKind.Custom);
                s.EnabledComponents = new HashSet<string>(selected, StringComparer.OrdinalIgnoreCase);
            }).ConfigureAwait(true);

            var progress = new Progress<UpdateDownloadProgress>(p =>
            {
                InstallProgress = p.Fraction is { } fraction ? fraction * 100 : InstallProgress;
                InstallProgressText = string.Format(
                    LocalizationService.Instance["Codecs.Downloading"], p.FileName);
                builder.AppendLine($"{p.FileName}: {p.BytesReceived:N0}/{p.TotalBytes:N0}");
                InstallLog = builder.ToString();
            });

            var result = await _installer.InstallSelectionAsync(selected, progress).ConfigureAwait(true);
            foreach (var line in result.Log)
            {
                builder.AppendLine(line);
            }
            InstallLog = builder.ToString();

            if (result.Success)
            {
                InstallProgress = 100;
                if (EnableThumbnails && _thumbnails.FindHandlers().Count > 0)
                {
                    var thumbResult = await _thumbnails.SetEnabledAsync(true).ConfigureAwait(true);
                    builder.AppendLine(thumbResult.Error ?? "Thumbnail handler registered.");
                }

                if (EnableAssociations)
                {
                    var extensions = Associations.Where(a => a.IsSelected).Select(a => a.Extension).ToArray();
                    if (extensions.Length > 0)
                    {
                        await _associations.RegisterAsync(extensions).ConfigureAwait(true);
                        builder.AppendLine("Registered Mobdea as an available player.");
                    }
                }

                await _settings.UpdateAsync(s => s.EnableFileAssociations = EnableAssociations).ConfigureAwait(true);
                await _state.LoadAsync().ConfigureAwait(true);
                RefreshInstallationStatus();
                InstallProgressText = LocalizationService.Instance["Codecs.InstallSuccess"];
                _services.Toasts.Success(
                    LocalizationService.Instance["Shell.Toast.InstallTitle"],
                    LocalizationService.Instance["Shell.Toast.InstallBody"]);
            }
            else
            {
                InstallProgressText = LocalizationService.Instance["Codecs.InstallFailed"];
                _services.Toasts.Error(
                    LocalizationService.Instance["Shell.Toast.ErrorTitle"],
                    result.Message);
            }
        }
        catch (Exception ex)
        {
            _log.Error("CodecManager", ex);
            builder.AppendLine(ex.ToString());
            InstallProgressText = LocalizationService.Instance["Codecs.InstallFailed"];
            _services.Toasts.Error(LocalizationService.Instance["Shell.Toast.ErrorTitle"], ex.Message);
        }
        finally
        {
            InstallLog = builder.ToString();
            IsInstalling = false;
        }
    }

    private void RefreshInstallationStatus()
    {
        var state = _state.Current;
        foreach (var item in AllItems())
        {
            var installedPackages = item.Definition.PackageIds
                .Where(id => state.Packages.ContainsKey(id))
                .ToArray();
            item.IsInstalled = installedPackages.Length > 0 || IsComponentPresent(item.Definition);
            item.VersionText = installedPackages.Length > 0
                ? state.Packages[installedPackages[0]].Version
                : "";
        }
    }

    private bool IsComponentPresent(CodecComponentDefinition definition)
    {
        var x64 = Path.Combine(_services.Paths.CodecsRoot, "x64");
        var thumbnailHandlers = _thumbnails.FindHandlers();
        return definition.Id switch
        {
            "lav-splitter" => File.Exists(Path.Combine(x64, "LAVSplitter.ax")),
            "lav-video" or "hevc" or "av1" or "vp9" => File.Exists(Path.Combine(x64, "LAVVideo.ax")),
            "lav-audio" or "dts" or "flac" or "atmos" => File.Exists(Path.Combine(x64, "LAVAudio.ax")),
            "matroska-splitter" or "mpeg-splitter" => File.Exists(Path.Combine(x64, "LAVSplitter.ax")),
            "mpc-video-renderer" => File.Exists(Path.Combine(x64, "MpcVideoRenderer64.ax")),
            "madvr" => File.Exists(Path.Combine(_services.Paths.CodecsRoot, "madVR", "madVR64.ax")) ||
                       File.Exists(Path.Combine(_services.Paths.CodecsRoot, "madVR", "madVR.ax")),
            "xy-subfilter" => File.Exists(Path.Combine(x64, "VSFilter.dll")),
            "media-info" => File.Exists(Path.Combine(_services.Paths.InstallRoot, "MediaInfo", "MediaInfo.exe")) ||
                            File.Exists(_services.Paths.MediaInfoLibrary),
            "icaros" => thumbnailHandlers.Count > 0,
            "mpv-engine" or "subtitle-engine" => File.Exists(_services.Paths.MpvLibrary),
            "yt-dlp" => File.Exists(_services.Paths.YtDlpExecutable),
            _ => false
        };
    }

    private async Task RegisterAssociationsAsync()
    {
        var extensions = Associations.Where(a => a.IsSelected).Select(a => a.Extension).ToArray();
        if (extensions.Length == 0)
        {
            _services.Toasts.Warning(LocalizationService.Instance["Codecs.AssociationsTitle"],
                LocalizationService.Instance["Codecs.NoSelection"]);
            return;
        }

        try
        {
            await _associations.RegisterAsync(extensions).ConfigureAwait(true);
            await _settings.UpdateAsync(s => s.EnableFileAssociations = true).ConfigureAwait(true);
            EnableAssociations = true;
            _services.Toasts.Success(
                LocalizationService.Instance["Codecs.AssociationsTitle"],
                LocalizationService.Instance["Codecs.AssociationNote"]);
        }
        catch (Exception ex)
        {
            _log.Error("CodecManager", ex);
            _services.Toasts.Error(LocalizationService.Instance["Shell.Toast.ErrorTitle"], ex.Message);
        }
    }

    private void OpenIcarosConfig()
    {
        try
        {
            _thumbnails.OpenIcarosConfig();
        }
        catch (Exception ex)
        {
            _log.Error("CodecManager", ex);
            _services.Toasts.Error(LocalizationService.Instance["Codecs.Thumbnails"], ex.Message);
        }
    }

    private async Task SetThumbnailStateAsync(bool enabled)
    {
        try
        {
            if (enabled && _thumbnails.FindHandlers().Count == 0)
            {
                _services.Toasts.Warning(
                    LocalizationService.Instance["Codecs.Thumbnails"],
                    LocalizationService.Instance["Codecs.InstallFailed"]);
                return;
            }

            var result = await _thumbnails.SetEnabledAsync(enabled).ConfigureAwait(true);
            if (!result.Success)
            {
                _services.Toasts.Warning(LocalizationService.Instance["Codecs.Thumbnails"],
                    result.Error ?? "");
                return;
            }

            await _settings.UpdateAsync(s => s.EnableExplorerThumbnails = enabled).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            _log.Error("CodecManager", ex);
            _services.Toasts.Error(LocalizationService.Instance["Shell.Toast.ErrorTitle"], ex.Message);
        }
    }

    private void SetAssociations(bool includeVideo, bool includeAudio, bool selected)
    {
        foreach (var association in Associations)
        {
            if (includeVideo && association.MediaType == "video") association.IsSelected = selected;
            if (includeAudio && association.MediaType == "audio") association.IsSelected = selected;
        }
    }

    private static void OpenDefaultApps()
    {
        try
        {
            Process.Start(new ProcessStartInfo("ms-settings:defaultapps") { UseShellExecute = true });
        }
        catch { }
    }

    private void RaiseLocalized()
    {
        foreach (var profile in Profiles) profile.RaiseLocalized();
        foreach (var category in Categories) category.RaiseLocalized();
        foreach (var association in Associations) association.RaiseLocalized();
        foreach (var decoder in DecoderOptions) decoder.RaiseLocalized();
        OnPropertyChanged(nameof(SelectedProfileName));
        OnPropertyChanged(nameof(SelectionSummary));
    }
}
