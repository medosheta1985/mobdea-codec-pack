namespace Mobdea.App.Services;

public enum PageKey
{
    Dashboard,
    Codecs,
    Player,
    Updates,
    Tools,
    Settings
}

public interface INavigationService
{
    PageKey CurrentPage { get; }
    void Navigate(PageKey page);
}

public interface IRefreshable
{
    Task RefreshAsync();
}
