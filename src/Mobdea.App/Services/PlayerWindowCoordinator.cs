using System.Windows;
using Mobdea.App.ViewModels;

namespace Mobdea.App.Services;

/// <summary>
/// Owns independent top-level player windows in the current process. Each window
/// has its own ShellViewModel, PlayerViewModel and libmpv engine.
/// </summary>
public sealed class PlayerWindowCoordinator
{
    private readonly AppServices _services;
    private readonly List<PlayerWindowEntry> _windows = [];
    private PlayerViewModel? _muteOwner;

    public PlayerWindowCoordinator(AppServices services)
    {
        _services = services;
    }

    public IReadOnlyList<Window> Windows => _windows.Select(entry => (Window)entry.Window).ToList();

    public void OpenNewPlayerWindow()
    {
        var dispatcher = Application.Current.Dispatcher;
        if (!dispatcher.CheckAccess())
        {
            dispatcher.BeginInvoke(OpenNewPlayerWindow);
            return;
        }

        var shell = new ShellViewModel(_services);
        shell.Navigate(PageKey.Player);

        var index = _windows.Count;
        var window = new MainWindow(shell)
        {
            WindowStartupLocation = WindowStartupLocation.Manual,
            Left = Math.Max(0, 70 + index * 36),
            Top = Math.Max(0, 50 + index * 36)
        };

        var entry = new PlayerWindowEntry(window, shell);
        _windows.Add(entry);
        if (_muteOwner is not null && !ReferenceEquals(_muteOwner, shell.Player))
        {
            shell.Player.SetMutedByOtherWindow(true);
        }

        window.Closed += (_, _) => OnWindowClosed(entry);
        window.Show();
    }

    public void RegisterPrimary(MainWindow window, ShellViewModel shell)
    {
        if (_windows.Any(entry => ReferenceEquals(entry.Window, window))) return;
        var entry = new PlayerWindowEntry(window, shell);
        _windows.Add(entry);
        window.Closed += (_, _) => OnWindowClosed(entry);
    }

    public void SetMuteOthers(PlayerViewModel owner, bool enabled)
    {
        if (!Application.Current.Dispatcher.CheckAccess())
        {
            Application.Current.Dispatcher.BeginInvoke(() => SetMuteOthers(owner, enabled));
            return;
        }

        if (_muteOwner is not null && !ReferenceEquals(_muteOwner, owner))
        {
            _muteOwner.SetMuteOthersState(false);
        }

        _muteOwner = enabled ? owner : null;
        foreach (var entry in _windows)
        {
            var player = entry.Shell.Player;
            player.SetMutedByOtherWindow(enabled && !ReferenceEquals(player, owner));
        }
    }

    private void OnWindowClosed(PlayerWindowEntry entry)
    {
        _windows.Remove(entry);
        if (_muteOwner is not null && ReferenceEquals(_muteOwner, entry.Shell.Player))
        {
            _muteOwner = null;
            foreach (var other in _windows)
            {
                other.Shell.Player.SetMutedByOtherWindow(false);
            }
        }
    }

    private sealed record PlayerWindowEntry(MainWindow Window, ShellViewModel Shell);
}
