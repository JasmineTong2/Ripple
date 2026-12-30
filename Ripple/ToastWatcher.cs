using System.Runtime.InteropServices;
using System.Windows.Threading;
using Windows.UI.Notifications;
using Windows.UI.Notifications.Management;

namespace Ripple;

/// <summary>
/// Reports new notifications from the Windows notification centre.
/// It polls because Windows only sends the change event to packaged (MSIX) apps.
/// </summary>
internal sealed class ToastWatcher : IDisposable
{
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly UserNotificationListener _listener = UserNotificationListener.Current;
    private HashSet<uint>? _known; // null until the notifications that were already there have been read
    private bool _reading;

    public event Action<Notice>? Received;

    public async void Start()
    {
        if (await _listener.RequestAccessAsync() != UserNotificationListenerAccessStatus.Allowed)
        {
            Received?.Invoke(new Notice("Ripple", "无法读取通知", "请在 设置 > 隐私和安全性 > 通知 中允许访问", null));
            return;
        }
        _timer.Tick += (_, _) => Poll();
        _timer.Start();
        Poll();
    }

    private async void Poll()
    {
        if (_reading) return;
        _reading = true;
        try
        {
            var all = await _listener.GetNotificationsAsync(NotificationKinds.Toast);
            var known = _known;
            _known = all.Select(n => n.Id).ToHashSet();
            if (known == null) return;
            foreach (var toast in all.Where(n => !known.Contains(n.Id)).OrderBy(n => n.CreationTime))
                if (Read(toast) is { } notice) Received?.Invoke(notice);
        }
        catch (COMException) { } // the notification service is restarting; try again next time
        finally { _reading = false; }
    }

    private static Notice? Read(UserNotification toast)
    {
        try
        {
            var texts = toast.Notification.Visual.GetBinding(KnownNotificationBindings.ToastGeneric)?.GetTextElements()
                .Select(t => t.Text.ReplaceLineEndings(" ").Trim()).Where(t => t.Length > 0).ToList();
            if (texts is not { Count: > 0 }) return null;
            string body = string.Join("  ", texts.Skip(1));
            return new Notice(toast.AppInfo.DisplayInfo.DisplayName, texts[0], body,
                @"shell:AppsFolder\" + toast.AppInfo.AppUserModelId) { Code = OneTimeCode.Find(texts[0] + "  " + body) };
        }
        catch (COMException) { return null; } // dismissed, or its app was removed, while reading
    }

    public void Dispose() => _timer.Stop();
}
