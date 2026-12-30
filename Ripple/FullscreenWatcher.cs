using System.Windows.Threading;

namespace Ripple;

/// <summary>Reports whether a full-screen app covers the primary screen.</summary>
internal sealed class FullscreenWatcher : IDisposable
{
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(400) };
    private nint _fullscreenWindow;

    public bool IsFullscreen => _fullscreenWindow != 0;
    public event Action? Changed;

    public void Start()
    {
        _timer.Tick += (_, _) => Check();
        _timer.Start();
    }

    private void Check()
    {
        nint next = Find();
        bool changed = (next != 0) != (_fullscreenWindow != 0);
        _fullscreenWindow = next;
        if (changed) Changed?.Invoke();
    }

    private nint Find()
    {
        nint primary = Native.MonitorFromPoint(0, 2);
        nint foreground = Native.GetForegroundWindow();
        string name = foreground == 0 ? "" : Native.ClassName(foreground);

        // Focus on another screen, or passing through Alt+Tab or Start, does not end full screen on this one.
        bool elsewhere = foreground == 0
            || Native.MonitorFromWindow(foreground, 2) != primary
            || name is "XamlExplorerHostIslandWindow" or "MultitaskingViewFrame" or "ForegroundStaging"
                or "Windows.UI.Core.CoreWindow";
        if (elsewhere) return _fullscreenWindow != 0 && Covers(_fullscreenWindow, primary) ? _fullscreenWindow : 0;

        return name is not ("Progman" or "WorkerW") && Covers(foreground, primary) ? foreground : 0;
    }

    private static bool Covers(nint hwnd, nint monitor)
    {
        if (!Native.IsWindowVisible(hwnd) || Native.IsIconic(hwnd)) return false;
        // With an auto-hidden taskbar an ordinary maximised window also fills the screen.
        const long caption = 0xC00000;
        if (Native.IsZoomed(hwnd) && (Native.GetWindowLongPtr(hwnd, Native.GWL_STYLE) & caption) == caption) return false;

        var info = new Native.MonitorInfo { Size = 40 };
        if (!Native.GetMonitorInfo(monitor, ref info) || !Native.GetWindowRect(hwnd, out var r)) return false;
        var m = info.Monitor;
        return r.Left <= m.Left && r.Top <= m.Top && r.Right >= m.Right && r.Bottom >= m.Bottom;
    }

    public void Dispose() => _timer.Stop();
}
