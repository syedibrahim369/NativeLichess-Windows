using Microsoft.Windows.AppNotifications;
using Microsoft.Windows.AppNotifications.Builder;

namespace NativeLichess.Services;

/// <summary>
/// Windows desktop notifications for challenges and game starts. Shown only while the app's window
/// is in the background, and only when "Desktop notifications" is on in Settings.
/// </summary>
public static class Notifier
{
    private static bool _registered;

    /// <summary>The window brings itself forward when a notification is clicked.</summary>
    public static event EventHandler? Activated;

    /// <summary>Whether the main window is the active one (set by the window).</summary>
    public static bool WindowIsActive { get; set; } = true;

    public static void Register()
    {
        try
        {
            AppNotificationManager.Default.NotificationInvoked += (_, _) => Activated?.Invoke(null, EventArgs.Empty);
            AppNotificationManager.Default.Register();
            _registered = true;
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or InvalidOperationException or UnauthorizedAccessException)
        {
            // Notifications are a nicety: the app works without them.
        }
    }

    public static void Unregister()
    {
        if (!_registered) return;
        try { AppNotificationManager.Default.Unregister(); }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or InvalidOperationException) { }
    }

    public static void Show(string title, string body)
    {
        if (!_registered || WindowIsActive || !AppSettings.Current.Notifications) return;
        try
        {
            var notification = new AppNotificationBuilder().AddText(title).AddText(body).BuildNotification();
            AppNotificationManager.Default.Show(notification);
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or InvalidOperationException)
        {
        }
    }
}
