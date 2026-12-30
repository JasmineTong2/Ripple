using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Windows.Threading;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;

namespace Island;

/// <summary>
/// Notices new messages in chat apps that bypass the Windows notification centre, such as WeChat.
/// The signs are the app's alert sound starting and its taskbar button flashing, so the text is unknown.
/// </summary>
internal sealed class ChatWatcher : IDisposable
{
    private static readonly Dictionary<string, string> Apps = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Weixin"] = "微信", ["WeChat"] = "微信", ["WXWork"] = "企业微信", ["QQ"] = "QQ", ["TIM"] = "TIM",
        ["DingTalk"] = "钉钉", ["Feishu"] = "飞书", ["Lark"] = "Lark",
    };

    private readonly Dispatcher _dispatcher = Dispatcher.CurrentDispatcher;
    private readonly HwndSource _window;
    private readonly uint _shellMessage;
    private readonly MMDeviceEnumerator _enumerator = new();
    private readonly List<(AudioSessionControl Session, SoundHandler Handler)> _sessions = [];
    private readonly Dictionary<string, long> _lastFlash = [], _lastNotice = [];
    private MMDevice? _device;

    public event Action<Notice>? Received;

    public ChatWatcher(HwndSource window)
    {
        _window = window;
        _shellMessage = Native.RegisterWindowMessage("SHELLHOOK");
        Native.RegisterShellHookWindow(window.Handle);
        window.AddHook(OnMessage);
        BindDevice();
    }

    /// <summary>Call again after the default output device changes.</summary>
    public void BindDevice()
    {
        ReleaseSessions();
        _device?.Dispose();
        _device = null;
        try
        {
            _device = _enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            _device.AudioSessionManager.OnSessionCreated += (_, _) => _dispatcher.BeginInvoke(() => ScanSessions(true));
        }
        catch (COMException) { return; } // no output device
        ScanSessions(false);
    }

    private void ScanSessions(bool reportPlaying)
    {
        if (_device == null) return;
        ReleaseSessions();
        try
        {
            var manager = _device.AudioSessionManager;
            manager.RefreshSessions();
            for (int i = 0; i < manager.Sessions.Count; i++)
            {
                var session = manager.Sessions[i];
                int pid = (int)session.GetProcessID;
                if (ProcessInfo.Name(pid) is not { } name || !Apps.ContainsKey(name)) continue;
                var handler = new SoundHandler(() => _dispatcher.BeginInvoke(() => Report(name, pid)));
                session.RegisterEventClient(handler);
                _sessions.Add((session, handler));
                if (reportPlaying && session.State == AudioSessionState.AudioSessionStateActive) Report(name, pid);
            }
        }
        catch (COMException) { } // device removed; BindDevice runs again
    }

    private void ReleaseSessions()
    {
        foreach (var (session, handler) in _sessions)
        {
            try { session.UnRegisterEventClient(handler); }
            catch (COMException) { } // its app or device is gone
        }
        _sessions.Clear();
    }

    private nint OnMessage(nint hwnd, int message, nint wParam, nint lParam, ref bool handled)
    {
        const int flash = 0x8006;
        if (message != _shellMessage || wParam != flash) return 0;
        int pid = Native.ProcessOf(lParam);
        if (ProcessInfo.Name(pid) is not { } name || !Apps.ContainsKey(name)) return 0;

        // One alert blinks many times; only the first blink of a run counts.
        bool sameRun = Recent(_lastFlash, name, 2);
        _lastFlash[name] = Stopwatch.GetTimestamp();
        if (!sameRun) Report(name, pid);
        return 0;
    }

    private void Report(string name, int pid)
    {
        // Sound and flash usually come together. A chat the user is already looking at needs no notice.
        if (Recent(_lastNotice, name, 3)) return;
        if (string.Equals(ProcessInfo.Name(Native.ProcessOf(Native.GetForegroundWindow())), name, StringComparison.OrdinalIgnoreCase)) return;
        _lastNotice[name] = Stopwatch.GetTimestamp();
        string app = Apps[name];
        Received?.Invoke(new Notice(app, "有新消息", $"点击打开{app}", ProcessInfo.Path(pid)));
    }

    private static bool Recent(Dictionary<string, long> times, string name, double seconds) =>
        times.TryGetValue(name, out long time) && Stopwatch.GetElapsedTime(time).TotalSeconds < seconds;

    public void Dispose()
    {
        _window.RemoveHook(OnMessage);
        Native.DeregisterShellHookWindow(_window.Handle);
        ReleaseSessions();
        _device?.Dispose();
        _device = null;
        _enumerator.Dispose();
    }

    private sealed class SoundHandler(Action started) : IAudioSessionEventsHandler
    {
        public void OnStateChanged(AudioSessionState state)
        {
            if (state == AudioSessionState.AudioSessionStateActive) started();
        }

        public void OnVolumeChanged(float volume, bool isMuted) { }
        public void OnDisplayNameChanged(string displayName) { }
        public void OnIconPathChanged(string iconPath) { }
        public void OnChannelVolumeChanged(uint channelCount, nint newVolumes, uint channelIndex) { }
        public void OnGroupingParamChanged(ref Guid groupingId) { }
        public void OnSessionDisconnected(AudioSessionDisconnectReason disconnectReason) { }
    }
}
