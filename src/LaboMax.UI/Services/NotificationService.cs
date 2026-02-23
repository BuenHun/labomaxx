namespace LaboMax.UI.Services;

/// <summary>
/// Notification service for showing user messages.
/// </summary>
public interface INotificationService
{
    void ShowSuccess(string message);
    void ShowError(string message);
    void ShowWarning(string message);
    void ShowInfo(string message);
}

/// <summary>
/// Default notification service implementation.
/// </summary>
public class NotificationService : INotificationService
{
    public void ShowSuccess(string message)
    {
        // In a full implementation, this would show a toast notification
        System.Diagnostics.Debug.WriteLine($"[SUCCESS] {message}");
    }

    public void ShowError(string message)
    {
        System.Diagnostics.Debug.WriteLine($"[ERROR] {message}");
    }

    public void ShowWarning(string message)
    {
        System.Diagnostics.Debug.WriteLine($"[WARNING] {message}");
    }

    public void ShowInfo(string message)
    {
        System.Diagnostics.Debug.WriteLine($"[INFO] {message}");
    }
}
