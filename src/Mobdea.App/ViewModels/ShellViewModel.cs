using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using Mobdea.App.Localization;
using Mobdea.App.Services;
using Mobdea.Core.Services;

namespace Mobdea.App.ViewModels;

public sealed class NavItemViewModel : ObservableObject
{
    private bool _isCurrent;

    public NavItemViewModel(PageKey page, string titleKey, string icon, Action<PageKey> navigate)
    {
        Page = page;
        TitleKey = titleKey;
        Icon = icon;
        NavigateCommand = new RelayCommand(() => navigate(page));
    }

    public PageKey Page { get; }
    public string TitleKey { get; }
    public string Title => LocalizationService.Instance[TitleKey];
    public string Icon { get; }
    public ICommand NavigateCommand { get; }

    public bool IsCurrent
    {
        get => _isCurrent;
        set => SetProperty(ref _isCurrent, value);
    }

    public void RaiseLocalized() => OnPropertyChanged(nameof(Title));
}

public sealed class NavSectionViewModel : ObservableObject
{
    public NavSectionViewModel(string titleKey, IEnumerable<NavItemViewModel> items)
    {
        TitleKey = titleKey;
        Items = new ObservableCollection<NavItemViewModel>(items);
    }

    public string TitleKey { get; }
    public string Title => LocalizationService.Instance[TitleKey];
    public ObservableCollection<NavItemViewModel> Items { get; }
    public void RaiseLocalized()
    {
        OnPropertyChanged(nameof(Title));
        foreach (var item in Items) item.RaiseLocalized();
    }
}

public sealed class ToastViewModel
{
    public ToastViewModel(ToastMessage message)
    {
        Id = message.Id;
        Title = message.Title;
        Body = message.Body;
        Kind = message.Kind;
    }

    public Guid Id { get; }
    public string Title { get; }
    public string Body { get; }
    public ToastKind Kind { get; }
}

public sealed class ShellViewModel : ObservableObject, INavigationService
{
    private readonly AppServices _services;
    private readonly Dispatcher _dispatcher;
    private readonly DashboardViewModel _dashboard;
    private readonly CodecManagerViewModel _codecs;
    private readonly PlayerViewModel _player;
    private readonly UpdaterViewModel _updater;
    private readonly ToolsViewModel _tools;
    private readonly SettingsViewModel _settings;

    private PageKey _currentPage = PageKey.Dashboard;
    private object _currentViewModel;
    private bool _isUpdateBannerVisible;
    private string _updateBannerBody = "";
    private bool _isBusy;
    private bool _isImmersive;

    public ShellViewModel(AppServices services)
    {
        _services = services;
        _dispatcher = Application.Current.Dispatcher;

        _dashboard = new DashboardViewModel(services, this);
        _codecs = new CodecManagerViewModel(services, this);
        _player = new PlayerViewModel(services, this);
        _updater = new UpdaterViewModel(services);
        _tools = new ToolsViewModel(services, this, OnSettingsReset);
        _settings = new SettingsViewModel(services);
        _currentViewModel = _dashboard;

        var manage = new[]
        {
            new NavItemViewModel(PageKey.Dashboard, "Nav.Dashboard", "M3 13h8V3H3v10zm10 8h8V11h-8v10zM3 21h8v-6H3v6zm10-14h8V3h-8v4z", Navigate),
            new NavItemViewModel(PageKey.Codecs, "Nav.Codecs", "M4 4h6v6H4zM14 4h6v6h-6zM4 14h6v6H4zM14 14h6v6h-6z", Navigate)
        };
        var play = new[]
        {
            new NavItemViewModel(PageKey.Player, "Nav.Player", "M8 5v14l11-7z", Navigate)
        };
        var system = new[]
        {
            new NavItemViewModel(PageKey.Updates, "Nav.Updates", "M12 3v12m0 0 4-4m-4 4-4-4M4 21h16", Navigate),
            new NavItemViewModel(PageKey.Tools, "Nav.Tools", "M14.7 6.3a4 4 0 0 0-5.4 5.4L3 18l3 3 6.3-6.3a4 4 0 0 0 5.4-5.4l-2.3 2.3-2-2 2.3-2.3z", Navigate),
            new NavItemViewModel(PageKey.Settings, "Nav.Settings", "M12 15.5a3.5 3.5 0 1 0 0-7 3.5 3.5 0 0 0 0 7zM19.4 15a1.7 1.7 0 0 0 .34 1.87l.06.06-2.83 2.83-.06-.06a1.7 1.7 0 0 0-1.87-.34 1.7 1.7 0 0 0-1.03 1.56V21h-4v-.08A1.7 1.7 0 0 0 9 19.36a1.7 1.7 0 0 0-1.87.34l-.06.06-2.83-2.83.06-.06A1.7 1.7 0 0 0 4.64 15 1.7 1.7 0 0 0 3.08 14H3v-4h.08A1.7 1.7 0 0 0 4.64 9a1.7 1.7 0 0 0-.34-1.87l-.06-.06 2.83-2.83.06.06A1.7 1.7 0 0 0 9 4.64 1.7 1.7 0 0 0 10 3.08V3h4v.08A1.7 1.7 0 0 0 15 4.64a1.7 1.7 0 0 0 1.87-.34l.06-.06 2.83 2.83-.06.06A1.7 1.7 0 0 0 19.36 9a1.7 1.7 0 0 0 1.56 1.03H21v4h-.08A1.7 1.7 0 0 0 19.4 15z", Navigate)
        };

        NavSections.Add(new NavSectionViewModel("Nav.Section.Manage", manage));
        NavSections.Add(new NavSectionViewModel("Nav.Section.Play", play));
        NavSections.Add(new NavSectionViewModel("Nav.Section.System", system));
        manage[0].IsCurrent = true;

        ToggleLanguageCommand = new RelayCommand(ToggleLanguage);
        OpenUpdateBannerCommand = new RelayCommand(() => Navigate(PageKey.Updates));
        DismissUpdateBannerCommand = new RelayCommand(() => IsUpdateBannerVisible = false);
        DismissToastCommand = new RelayCommand<ToastViewModel>(toast =>
        {
            if (toast is not null) Toasts.Remove(toast);
        });
        ToggleImmersiveCommand = new RelayCommand(() => _player.ToggleImmersive());

        services.Toasts.ToastRequested += OnToastRequested;
        LocalizationService.Instance.LanguageChanged += OnLanguageChanged;
        _player.ImmersiveChanged += (_, _) => IsImmersive = _player.IsImmersive;
    }

    public ObservableCollection<NavSectionViewModel> NavSections { get; } = [];
    public ObservableCollection<ToastViewModel> Toasts { get; } = [];

    public PageKey CurrentPage => _currentPage;
    public object CurrentViewModel
    {
        get => _currentViewModel;
        private set => SetProperty(ref _currentViewModel, value);
    }

    public string CurrentTitle => _currentPage switch
    {
        PageKey.Dashboard => LocalizationService.Instance["Page.Dashboard.Title"],
        PageKey.Codecs => LocalizationService.Instance["Page.Codecs.Title"],
        PageKey.Player => LocalizationService.Instance["Page.Player.Title"],
        PageKey.Updates => LocalizationService.Instance["Page.Updates.Title"],
        PageKey.Tools => LocalizationService.Instance["Page.Tools.Title"],
        PageKey.Settings => LocalizationService.Instance["Page.Settings.Title"],
        _ => ""
    };

    public string CurrentSubtitle => _currentPage switch
    {
        PageKey.Dashboard => LocalizationService.Instance["Page.Dashboard.Subtitle"],
        PageKey.Codecs => LocalizationService.Instance["Page.Codecs.Subtitle"],
        PageKey.Player => LocalizationService.Instance["Page.Player.Subtitle"],
        PageKey.Updates => LocalizationService.Instance["Page.Updates.Subtitle"],
        PageKey.Tools => LocalizationService.Instance["Page.Tools.Subtitle"],
        PageKey.Settings => LocalizationService.Instance["Page.Settings.Subtitle"],
        _ => ""
    };

    public FlowDirection FlowDirection => LocalizationService.Instance.FlowDirection;
    public string LanguageToggleLabel => LocalizationService.Instance.LanguageToggleLabel;
    public string StatusText => _isBusy
        ? LocalizationService.Instance["Shell.Status.Busy"]
        : LocalizationService.Instance["Shell.Status.Ready"];
    public string AdminText => ElevationService.IsAdministrator
        ? LocalizationService.Instance["Nav.AdminMode"]
        : LocalizationService.Instance["Nav.StandardMode"];

    public bool IsBusy
    {
        get => _isBusy;
        set
        {
            if (SetProperty(ref _isBusy, value)) OnPropertyChanged(nameof(StatusText));
        }
    }

    public bool IsUpdateBannerVisible
    {
        get => _isUpdateBannerVisible && !IsImmersive;
        private set
        {
            if (_isUpdateBannerVisible == value) return;
            _isUpdateBannerVisible = value;
            OnPropertyChanged();
        }
    }

    public string UpdateBannerBody
    {
        get => _updateBannerBody;
        private set => SetProperty(ref _updateBannerBody, value);
    }

    public bool IsImmersive
    {
        get => _isImmersive;
        set
        {
            if (!SetProperty(ref _isImmersive, value)) return;
            OnPropertyChanged(nameof(IsUpdateBannerVisible));
            _player.IsImmersive = value;
        }
    }

    public DashboardViewModel Dashboard => _dashboard;
    public CodecManagerViewModel Codecs => _codecs;
    public PlayerViewModel Player => _player;
    public UpdaterViewModel Updater => _updater;
    public ToolsViewModel Tools => _tools;
    public SettingsViewModel Settings => _settings;

    public ICommand ToggleLanguageCommand { get; }
    public ICommand OpenUpdateBannerCommand { get; }
    public ICommand DismissUpdateBannerCommand { get; }
    public ICommand DismissToastCommand { get; }
    public ICommand ToggleImmersiveCommand { get; }

    public async Task StartAsync()
    {
        await _dashboard.RefreshAsync().ConfigureAwait(true);
        _ = RunStartupUpdateCheckAsync();
    }

    public void Navigate(PageKey page)
    {
        if (_currentPage == PageKey.Player && page != PageKey.Player)
        {
            _ = _player.DetachAsync(keepPlaylist: true);
            IsImmersive = false;
        }

        _currentPage = page;
        foreach (var item in NavSections.SelectMany(s => s.Items))
        {
            item.IsCurrent = item.Page == page;
        }

        object target = page switch
        {
            PageKey.Dashboard => _dashboard,
            PageKey.Codecs => _codecs,
            PageKey.Player => _player,
            PageKey.Updates => _updater,
            PageKey.Tools => _tools,
            PageKey.Settings => _settings,
            _ => _dashboard
        };
        CurrentViewModel = target;
        OnPropertyChanged(nameof(CurrentTitle));
        OnPropertyChanged(nameof(CurrentSubtitle));

        if (target is IRefreshable refreshable)
        {
            _ = RefreshPageAsync(refreshable);
        }
    }

    private static async Task RefreshPageAsync(IRefreshable refreshable)
    {
        try
        {
            await refreshable.RefreshAsync().ConfigureAwait(true);
        }
        catch
        {
            // Views surface their own errors; never crash navigation.
        }
    }

    private void ToggleLanguage()
    {
        var next = LocalizationService.Instance.IsRtl ? "en" : "ar";
        LocalizationService.Instance.SetLanguage(next);
        _ = _services.Settings.UpdateAsync(s => s.Language = next);
    }

    private void OnLanguageChanged(object? sender, EventArgs e)
    {
        OnPropertyChanged(nameof(CurrentTitle));
        OnPropertyChanged(nameof(CurrentSubtitle));
        OnPropertyChanged(nameof(LanguageToggleLabel));
        OnPropertyChanged(nameof(FlowDirection));
        OnPropertyChanged(nameof(StatusText));
        OnPropertyChanged(nameof(AdminText));
        foreach (var section in NavSections) section.RaiseLocalized();
    }

    private void OnToastRequested(object? sender, ToastMessage message)
    {
        if (!_dispatcher.CheckAccess())
        {
            _dispatcher.BeginInvoke(() => OnToastRequested(sender, message));
            return;
        }

        var toast = new ToastViewModel(message);
        Toasts.Insert(0, toast);
        while (Toasts.Count > 4) Toasts.RemoveAt(Toasts.Count - 1);

        _ = Task.Run(async () =>
        {
            await Task.Delay(TimeSpan.FromSeconds(6)).ConfigureAwait(false);
            await _dispatcher.InvokeAsync(() => Toasts.Remove(toast));
        });
    }

    private async Task RunStartupUpdateCheckAsync()
    {
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(3)).ConfigureAwait(true);
            var current = _services.Settings.Current;
            if (!current.AutoCheckUpdates || current.UpdatePolicy == Core.Models.UpdatePolicy.ManualOnly)
            {
                return;
            }

            var result = await _services.Updater.CheckForUpdatesAsync().ConfigureAwait(true);
            if (result.Succeeded)
            {
                _updater.AdoptCheckResult(result);
            }
            if (result.Succeeded && result.HasUpdates)
            {
                UpdateBannerBody = string.Format(
                    LocalizationService.Instance["Shell.UpdateBanner.Body"], result.Updates.Count);
                IsUpdateBannerVisible = true;
                _services.Toasts.Info(
                    LocalizationService.Instance["Shell.Toast.UpdateTitle"],
                    string.Format(LocalizationService.Instance["Shell.Toast.UpdateBody"], result.Updates.Count));
            }
        }
        catch
        {
            // Startup checks are opportunistic.
        }
    }

    private void OnSettingsReset()
    {
        OnLanguageChanged(this, EventArgs.Empty);
        Navigate(PageKey.Dashboard);
        _ = _dashboard.RefreshAsync();
    }
}
