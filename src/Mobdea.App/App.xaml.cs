using System.Threading;
using System.Windows;
using System.Windows.Threading;
using Mobdea.App.Localization;
using Mobdea.App.Services;
using Mobdea.App.ViewModels;
using Mobdea.Core.Infrastructure;
using Mobdea.Core.Services;

namespace Mobdea.App;

public partial class App : Application
{
    private Log? _log;
    private AppServices? _services;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        // Player windows are independent. Closing the first window must not
        // terminate the process while another player window is still open.
        ShutdownMode = ShutdownMode.OnLastWindowClose;

        if (e.Args.Contains("--uninstall-associations", StringComparer.OrdinalIgnoreCase))
        {
            await RemoveAssociationsForUninstallAsync().ConfigureAwait(true);
            Shutdown();
            return;
        }

        // Intentionally no process-wide singleton mutex: each launch is an
        // independent player instance with its own libmpv engine. Playback
        // history is serialized across processes by PlaybackHistoryService.
        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += OnDomainUnhandledException;
        TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;

        try
        {
            var paths = new AppPaths();
            paths.EnsureUserDirectories();
            _log = new Log(paths.SessionLogFile);
            _log.Info("App", $"Starting Mobdea {typeof(App).Assembly.GetName().Version} on {Environment.OSVersion}.");

            var settings = new SettingsService(paths, _log);
            await settings.LoadAsync().ConfigureAwait(true);
            var state = new InstallationStateStore(paths, _log);
            await state.LoadAsync().ConfigureAwait(true);

            var toolsPath = Path.Combine(paths.InstallRoot, "Tools");
            var path = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
            if (!path.Contains(toolsPath, StringComparison.OrdinalIgnoreCase))
            {
                Environment.SetEnvironmentVariable("PATH", toolsPath + ";" + path);
            }

            LocalizationService.Instance.SetLanguage(settings.Current.Language);
            _services = new AppServices(paths, _log, settings, state);
            await _services.StateSeeder.SeedIfEmptyAsync().ConfigureAwait(true);
            _services.PlayerWindows = new PlayerWindowCoordinator(_services);

            var shell = new ShellViewModel(_services);
            var window = new MainWindow(shell);
            MainWindow = window;
            _services.PlayerWindows.RegisterPrimary(window, shell);
            window.Show();

            var requestedPage = ParsePage(e.Args);
            if (requestedPage is not null)
            {
                shell.Navigate(requestedPage.Value);
            }

            var mediaToOpen = ParseArgument(e.Args, "--open") ?? FindMediaArgument(e.Args);
            if (!string.IsNullOrWhiteSpace(mediaToOpen))
            {
                shell.Navigate(PageKey.Player);
                if (Uri.TryCreate(mediaToOpen, UriKind.Absolute, out var mediaUri) &&
                    mediaUri.Scheme is "http" or "https")
                {
                    _ = shell.Player.AddNetworkUrlAsync(mediaToOpen);
                }
                else
                {
                    _ = shell.Player.AddFilesAsync([mediaToOpen]);
                }
            }
        }
        catch (Exception ex)
        {
            _log?.Error("Startup", ex);
            MessageBox.Show(
                $"Mobdea could not start.\n\n{ex.Message}\n\nDetails were written to:\n{_log?.Recent.LastOrDefault()?.Message}",
                "Mobdea Codec Pack",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            Shutdown(1);
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _services?.Dispose();
        base.OnExit(e);
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        _log?.Error("Unhandled", e.Exception);
        MessageBox.Show(
            LocalizationService.Instance["Shell.UnhandledError"] + "\n\n" + e.Exception.Message,
            LocalizationService.Instance["Shell.Toast.ErrorTitle"],
            MessageBoxButton.OK,
            MessageBoxImage.Error);
        e.Handled = true;
    }

    private void OnDomainUnhandledException(object? sender, UnhandledExceptionEventArgs e)
    {
        if (e.ExceptionObject is Exception ex)
        {
            _log?.Error("Unhandled", ex);
        }
    }

    private void OnUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e)
    {
        _log?.Error("Unobserved", e.Exception);
        e.SetObserved();
    }

    private static async Task RemoveAssociationsForUninstallAsync()
    {
        try
        {
            var paths = new AppPaths();
            paths.EnsureUserDirectories();
            using var log = new Log(Path.Combine(paths.LogsRoot, "uninstall.log"));
            var associations = new FileAssociationService(paths, log);
            await associations.UnregisterAsync().ConfigureAwait(false);
        }
        catch
        {
            // The uninstaller must not fail because a stale association value was already gone.
        }
    }

    private static PageKey? ParsePage(string[] args)
    {
        var value = ParseArgument(args, "--page");
        return value is not null && Enum.TryParse<PageKey>(value, ignoreCase: true, out var page)
            ? page
            : null;
    }

    private static string? ParseArgument(string[] args, string name)
    {
        for (var i = 0; i < args.Length - 1; i++)
        {
            if (string.Equals(args[i], name, StringComparison.OrdinalIgnoreCase))
            {
                return args[i + 1];
            }
        }
        return null;
    }

    private static string? FindMediaArgument(string[] args)
    {
        foreach (var arg in args)
        {
            if (arg.StartsWith('-')) continue;
            if (File.Exists(arg)) return arg;
            if (Uri.TryCreate(arg, UriKind.Absolute, out var uri) &&
                uri.Scheme is "http" or "https")
            {
                return arg;
            }
        }
        return null;
    }
}

