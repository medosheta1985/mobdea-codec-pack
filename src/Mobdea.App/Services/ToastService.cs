namespace Mobdea.App.Services;

public enum ToastKind
{
    Info,
    Success,
    Warning,
    Error
}

public sealed record ToastMessage(Guid Id, string Title, string Body, ToastKind Kind, DateTimeOffset CreatedAt);

public sealed class ToastService
{
    public event EventHandler<ToastMessage>? ToastRequested;

    public void Show(string title, string body, ToastKind kind = ToastKind.Info) =>
        ToastRequested?.Invoke(this, new ToastMessage(Guid.NewGuid(), title, body, kind, DateTimeOffset.Now));

    public void Info(string title, string body) => Show(title, body, ToastKind.Info);
    public void Success(string title, string body) => Show(title, body, ToastKind.Success);
    public void Error(string title, string body) => Show(title, body, ToastKind.Error);
    public void Warning(string title, string body) => Show(title, body, ToastKind.Warning);
}
