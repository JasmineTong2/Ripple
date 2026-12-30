using System.IO;

namespace Ripple;

/// <summary>Finds the window of an app that is already running and brings it to the front.</summary>
internal static class AppWindow
{
    /// <param name="includeHidden">
    /// Also consider windows hidden in the tray, and take the largest one. That picks a chat app's main window over
    /// its login window. Otherwise the app's most recently used visible window is taken.
    /// </param>
    /// <returns>False if there is no such window.</returns>
    public static bool Activate(string exePath, bool includeHidden)
    {
        string name = Path.GetFileNameWithoutExtension(exePath);
        nint best = 0;
        long bestArea = -1;
        // Any process of the app counts: the one that played a sound may be a helper without windows.
        foreach (nint hwnd in Native.TopLevelWindows()) // front to back
        {
            if (!IsMainWindow(hwnd, includeHidden) ||
                !string.Equals(ProcessInfo.Name(Native.ProcessOf(hwnd)), name, StringComparison.OrdinalIgnoreCase)) continue;
            if (!includeHidden) { best = hwnd; break; }
            var size = Native.RestoredSize(hwnd);
            long area = (long)size.Width * size.Height;
            if (area > bestArea) (best, bestArea) = (hwnd, area);
        }
        if (best == 0) return false;

        const int show = 5, restore = 9;
        if (Native.IsIconic(best)) Native.ShowWindowAsync(best, restore);
        else if (!Native.IsWindowVisible(best)) Native.ShowWindowAsync(best, show);
        Native.SetForegroundWindow(best);
        return true;
    }

    private static bool IsMainWindow(nint hwnd, bool includeHidden)
    {
        if (!includeHidden && (!Native.IsWindowVisible(hwnd) || Native.IsCloaked(hwnd))) return false;
        if (Native.OwnerOf(hwnd) != 0 || !Native.HasTitle(hwnd)) return false;
        if ((Native.GetWindowLongPtr(hwnd, Native.GWL_EXSTYLE) & Native.WS_EX_TOOLWINDOW) != 0) return false;
        // Hidden helpers look like ordinary windows, e.g. Qt's "...TrayIconMessageWindowClass".
        string type = Native.ClassName(hwnd);
        return !type.Contains("MessageWindow") && type is not ("IME" or "MSCTFIME UI");
    }
}
