using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Input;
using Mobdea.App.Localization;
using Mobdea.App.Services;
using Mobdea.Core.Infrastructure;
using Mobdea.Core.Services;

namespace Mobdea.App.ViewModels;

public sealed class DiagnosticItemViewModel : ObservableObject
{
    public DiagnosticItemViewModel(DiagnosticItem item, Action<DiagnosticItemViewModel> fix)
    {
        Item = item;
        FixCommand = new AsyncRelayCommand(() =>
        {
            fix(this);
            return Task.CompletedTask;
        });
    }

    public DiagnosticItem Item { get; }
    public string Title => LocalizationService.Instance[Item.TitleKey];
    public string Detail => Item.Detail;
    public DiagnosticStatus Status => Item.Status;
    public string StatusText => Status switch
    {
        DiagnosticStatus.Ok => LocalizationService.Instance["Tools.Healthy"],
        DiagnosticStatus.Warning => LocalizationService.Instance["Tools.NeedsAttention"],
        DiagnosticStatus.Error => LocalizationService.Instance["Common.Error"],
        _ => LocalizationService.Instance["Common.Info"]
    };
    public bool CanFix => !string.IsNullOrWhiteSpace(Item.FixAction);
    public string FixLabel => Item.FixAction switch
    {
        "install" or "install-player" or "install-mediainfo" => LocalizationService.Instance["Common.Install"],
        _ => LocalizationService.Instance["Tools.Fix"]
    };
    public ICommand FixCommand { get; }

    public void RaiseLocalized()
    {
        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(StatusText));
        OnPropertyChanged(nameof(FixLabel));
    }
}

public sealed class ToolsViewModel : ObservableObject, IRefreshable
{
    private readonly AppServices _services;
    private readonly INavigationService _navigation;
    private readonly Action _settingsReset;
    private readonly DirectShowDiagnosticsService _diagnostics;
    private readonly Log _log;
    private bool _isRunning;
    private bool _isRepairing;
    private string _summary = "";
    private string _lastRun = "";
    private string _logText = "";
    private bool _hasRun;

    public ToolsViewModel(AppServices services, INavigationService navigation, Action settingsReset)
    {
        _services = services;
        _navigation = navigation;
        _settingsReset = settingsReset;
        _diagnostics = services.Diagnostics;
        _log = services.Log;

        RunCommand = new AsyncRelayCommand(RunAsync, () => !IsRunning && !IsRepairing);
        RepairAllCommand = new AsyncRelayCommand(RepairAllAsync, () => !IsRunning && !IsRepairing);
        ClearThumbnailsCommand = new AsyncRelayCommand(() => RepairActionsAsync("clear-thumbnails"));
        RestartAudioCommand = new AsyncRelayCommand(() => RepairActionsAsync("restart-audio"));
        ReregisterCommand = new AsyncRelayCommand(() => RepairActionsAsync("reregister-filters"));
        OpenLogsCommand = new RelayCommand(() => OpenFolder(_services.Paths.LogsRoot));
        CopyLogCommand = new RelayCommand(CopyLog);
        OpenInstalledAppsCommand = new RelayCommand(OpenInstalledApps);
        ResetSettingsCommand = new AsyncRelayCommand(ResetSettingsAsync);

        LocalizationService.Instance.LanguageChanged += (_, _) =>
        {
            OnPropertyChanged(nameof(Summary));
            foreach (var item in Diagnostics) item.RaiseLocalized();
        };
    }

    public ObservableCollection<DiagnosticItemViewModel> Diagnostics { get; } = [];

    public bool IsRunning
    {
        get => _isRunning;
        private set
        {
            if (SetProperty(ref _isRunning, value)) RaiseCommands();
        }
    }

    public bool IsRepairing
    {
        get => _isRepairing;
        private set
        {
            if (SetProperty(ref _isRepairing, value)) RaiseCommands();
        }
    }

    public string Summary
    {
        get => _summary;
        private set => SetProperty(ref _summary, value);
    }

    public string LastRun
    {
        get => _lastRun;
        private set => SetProperty(ref _lastRun, value);
    }

    public string LogText
    {
        get => _logText;
        private set => SetProperty(ref _logText, value);
    }

    public bool HasRun
    {
        get => _hasRun;
        private set => SetProperty(ref _hasRun, value);
    }

    public ICommand RunCommand { get; }
    public ICommand RepairAllCommand { get; }
    public ICommand ClearThumbnailsCommand { get; }
    public ICommand RestartAudioCommand { get; }
    public ICommand ReregisterCommand { get; }
    public ICommand OpenLogsCommand { get; }
    public ICommand CopyLogCommand { get; }
    public ICommand OpenInstalledAppsCommand { get; }
    public ICommand ResetSettingsCommand { get; }

    public async Task RefreshAsync()
    {
        if (!HasRun)
        {
            await RunAsync().ConfigureAwait(true);
        }
        LogText = _log.Tail();
    }

    private async Task RunAsync()
    {
        IsRunning = true;
        try
        {
            var results = await _diagnostics.RunAsync().ConfigureAwait(true);
            Diagnostics.Clear();
            foreach (var item in results)
            {
                Diagnostics.Add(new DiagnosticItemViewModel(item, OnFixRequested));
            }

            var issues = results.Count(r => r.Status is DiagnosticStatus.Warning or DiagnosticStatus.Error);
            Summary = issues == 0
                ? LocalizationService.Instance["Tools.Healthy"]
                : $"{issues} · {LocalizationService.Instance["Tools.NeedsAttention"]}";
            LastRun = DateTime.Now.ToString("g");
            HasRun = true;
            LogText = _log.Tail();
            _services.Toasts.Info(LocalizationService.Instance["Tools.Title"],
                LocalizationService.Instance["Tools.DiagnosticsDone"]);
        }
        catch (Exception ex)
        {
            _log.Error("ToolsVM", ex);
            _services.Toasts.Error(LocalizationService.Instance["Shell.Toast.ErrorTitle"], ex.Message);
        }
        finally
        {
            IsRunning = false;
        }
    }

    private async Task RepairAllAsync()
    {
        var actions = Diagnostics
            .Where(d => d.CanFix && d.Status is DiagnosticStatus.Warning or DiagnosticStatus.Error)
            .Select(d => d.Item.FixAction!)
            .Where(a => a is not ("install" or "install-player" or "install-mediainfo"))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        if (actions.Length == 0)
        {
            _services.Toasts.Info(LocalizationService.Instance["Tools.Repair"],
                LocalizationService.Instance["Tools.RepairNote"]);
            return;
        }

        await RepairActionsAsync(actions).ConfigureAwait(true);
    }

    private async Task RepairActionsAsync(params string[] actions)
    {
        IsRepairing = true;
        try
        {
            var result = await _diagnostics.RepairAsync(actions).ConfigureAwait(true);
            if (result.Success)
            {
                _services.Toasts.Success(LocalizationService.Instance["Tools.Repair"],
                    LocalizationService.Instance["Tools.RepairSuccess"]);
                await RunAsync().ConfigureAwait(true);
            }
            else
            {
                _services.Toasts.Error(LocalizationService.Instance["Tools.Repair"],
                    result.Error ?? LocalizationService.Instance["Tools.RepairFailed"]);
            }
            LogText = _log.Tail();
        }
        catch (Exception ex)
        {
            _log.Error("ToolsVM", ex);
            _services.Toasts.Error(LocalizationService.Instance["Tools.Repair"], ex.Message);
        }
        finally
        {
            IsRepairing = false;
        }
    }

    private void OnFixRequested(DiagnosticItemViewModel item)
    {
        var action = item.Item.FixAction;
        if (action is null) return;
        if (action is "install" or "install-player" or "install-mediainfo")
        {
            _navigation.Navigate(PageKey.Codecs);
            return;
        }

        _ = RepairActionsAsync(action);
    }

    private async Task ResetSettingsAsync()
    {
        var confirm = MessageBox.Show(
            LocalizationService.Instance["Tools.ResetConfirm"],
            LocalizationService.Instance["Tools.ResetSettings"],
            MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (confirm != MessageBoxResult.Yes) return;

        try
        {
            var defaults = Core.Models.AppSettings.CreateDefault();
            await _services.Settings.SaveAsync(defaults).ConfigureAwait(true);
            LocalizationService.Instance.SetLanguage(defaults.Language);
            _settingsReset();
            _services.Toasts.Success(LocalizationService.Instance["Settings.Reset"],
                LocalizationService.Instance["Settings.Saved"]);
        }
        catch (Exception ex)
        {
            _services.Toasts.Error(LocalizationService.Instance["Shell.Toast.ErrorTitle"], ex.Message);
        }
    }

    private void CopyLog()
    {
        try
        {
            Clipboard.SetText(LogText);
            _services.Toasts.Success(LocalizationService.Instance["Common.Copied"],
                LocalizationService.Instance["Shell.Toast.Copied"]);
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

    private static void OpenInstalledApps()
    {
        try
        {
            Process.Start(new ProcessStartInfo("appwiz.cpl") { UseShellExecute = true });
        }
        catch { }
    }

    private void RaiseCommands()
    {
        (RunCommand as AsyncRelayCommand)?.RaiseCanExecuteChanged();
        (RepairAllCommand as AsyncRelayCommand)?.RaiseCanExecuteChanged();
    }
}
