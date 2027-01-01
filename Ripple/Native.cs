using System.Runtime.InteropServices;

namespace Ripple;

internal static partial class Native
{
    public const int GWL_STYLE = -16, GWL_EXSTYLE = -20;
    public const int WS_POPUP = unchecked((int)0x80000000);
    public const int WS_EX_TOPMOST = 0x8, WS_EX_TRANSPARENT = 0x20, WS_EX_TOOLWINDOW = 0x80,
                     WS_EX_LAYERED = 0x80000, WS_EX_NOREDIRECTIONBITMAP = 0x200000, WS_EX_NOACTIVATE = 0x8000000;
    public const uint SWP_NOZORDER = 0x4, SWP_NOACTIVATE = 0x10, SWP_SHOWWINDOW = 0x40,
                      SWP_HIDEWINDOW = 0x80, SWP_NOSIZE = 0x1, SWP_NOMOVE = 0x2;
    public const int DWMWA_USE_HOSTBACKDROPBRUSH = 17;

    [LibraryImport("user32.dll", EntryPoint = "CreateWindowExW", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    public static partial nint CreateWindowEx(int exStyle, string cls, string name, int style, int x, int y, int w, int h,
        nint parent, nint menu, nint instance, nint param);

    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool DestroyWindow(nint hwnd);

    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool SetWindowPos(nint hwnd, nint after, int x, int y, int w, int h, uint flags);

    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool SetLayeredWindowAttributes(nint hwnd, uint key, byte alpha, uint flags);

    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool SetForegroundWindow(nint hwnd);

    [LibraryImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    public static partial nint GetWindowLongPtr(nint hwnd, int index);

    [LibraryImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    public static partial nint SetWindowLongPtr(nint hwnd, int index, nint value);

    [LibraryImport("dwmapi.dll")]
    public static partial int DwmSetWindowAttribute(nint hwnd, int attr, in int value, int size);

    [StructLayout(LayoutKind.Sequential)]
    public struct DispatcherQueueOptions { public int Size, ThreadType, ApartmentType; }

    [LibraryImport("CoreMessaging.dll")]
    public static partial int CreateDispatcherQueueController(DispatcherQueueOptions options, out nint controller);

    public static void SetVisible(nint hwnd, bool visible) => SetWindowPos(hwnd, -1, 0, 0, 0, 0,
        SWP_NOSIZE | SWP_NOMOVE | SWP_NOACTIVATE | (visible ? SWP_SHOWWINDOW : SWP_HIDEWINDOW));

    [StructLayout(LayoutKind.Sequential)]
    public struct Rect { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    public struct MonitorInfo { public int Size; public Rect Monitor, Work; public uint Flags; }

    /// <summary>Pass 0 for the point (0, 0), which is always on the primary screen.</summary>
    [LibraryImport("user32.dll")]
    public static partial nint MonitorFromPoint(long point, uint flags);

    [LibraryImport("user32.dll")]
    public static partial nint MonitorFromWindow(nint hwnd, uint flags);

    [LibraryImport("user32.dll", EntryPoint = "GetMonitorInfoW")] [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool GetMonitorInfo(nint monitor, ref MonitorInfo info);

    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool GetWindowRect(nint hwnd, out Rect rect);

    [LibraryImport("user32.dll")]
    public static partial nint GetForegroundWindow();

    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool IsWindowVisible(nint hwnd);

    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool IsIconic(nint hwnd);

    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool IsZoomed(nint hwnd);

    [LibraryImport("user32.dll", EntryPoint = "GetClassNameW")]
    private static unsafe partial int GetClassName(nint hwnd, char* buffer, int length);

    public static unsafe string ClassName(nint hwnd)
    {
        char* buffer = stackalloc char[256];
        return new string(buffer, 0, GetClassName(hwnd, buffer, 256));
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct BitmapInfo
    {
        public int Size, Width, Height;
        public short Planes, BitCount;
        public int Compression, SizeImage, XPelsPerMeter, YPelsPerMeter, ColorsUsed, ColorsImportant, FirstColor;
    }

    [LibraryImport("user32.dll")] public static partial nint GetDC(nint hwnd);
    [LibraryImport("user32.dll")] public static partial int ReleaseDC(nint hwnd, nint dc);
    [LibraryImport("gdi32.dll")] public static partial nint CreateCompatibleDC(nint dc);
    [LibraryImport("gdi32.dll")] public static partial int DeleteDC(nint dc);
    [LibraryImport("gdi32.dll")] public static partial nint SelectObject(nint dc, nint obj);
    [LibraryImport("gdi32.dll")] public static partial int DeleteObject(nint obj);
    [LibraryImport("gdi32.dll")] public static partial int SetStretchBltMode(nint dc, int mode);
    [LibraryImport("gdi32.dll")] public static partial int GdiFlush();

    [LibraryImport("gdi32.dll")]
    public static unsafe partial nint CreateDIBSection(nint dc, in BitmapInfo info, uint usage, out byte* bits, nint section, uint offset);

    [LibraryImport("gdi32.dll")] [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool StretchBlt(nint dc, int x, int y, int w, int h, nint source, int sx, int sy, int sw, int sh, uint op);

    [LibraryImport("user32.dll", EntryPoint = "RegisterWindowMessageW", StringMarshalling = StringMarshalling.Utf16)]
    public static partial uint RegisterWindowMessage(string name);

    [LibraryImport("user32.dll")] public static partial int RegisterShellHookWindow(nint hwnd);
    [LibraryImport("user32.dll")] public static partial int DeregisterShellHookWindow(nint hwnd);
    [LibraryImport("user32.dll")] private static partial int GetWindowThreadProcessId(nint hwnd, out int pid);

    public static int ProcessOf(nint hwnd)
    {
        GetWindowThreadProcessId(hwnd, out int pid);
        return pid;
    }

    [LibraryImport("user32.dll")] public static partial int ShowWindowAsync(nint hwnd, int command);
    [LibraryImport("user32.dll")] public static partial int AllowSetForegroundWindow(int pid);
    [LibraryImport("user32.dll")] private static partial nint GetWindow(nint hwnd, uint relation);
    [LibraryImport("user32.dll", EntryPoint = "GetWindowTextLengthW")] private static partial int GetWindowTextLength(nint hwnd);
    [LibraryImport("dwmapi.dll")] private static partial int DwmGetWindowAttribute(nint hwnd, int attr, out int value, int size);
    [LibraryImport("user32.dll")] private static unsafe partial int EnumWindows(delegate* unmanaged<nint, nint, int> callback, nint param);
    [LibraryImport("user32.dll")] private static partial int GetWindowPlacement(nint hwnd, ref WindowPlacement placement);

    [StructLayout(LayoutKind.Sequential)]
    private struct WindowPlacement { public int Size, Flags, Show, MinX, MinY, MaxX, MaxY; public Rect Normal; }

    public static nint OwnerOf(nint hwnd) => GetWindow(hwnd, 4);
    public static bool HasTitle(nint hwnd) => GetWindowTextLength(hwnd) > 0;

    /// <summary>True for windows that exist but are not shown, such as suspended store apps.</summary>
    public static bool IsCloaked(nint hwnd) => DwmGetWindowAttribute(hwnd, 14, out int cloaked, sizeof(int)) == 0 && cloaked != 0;

    /// <summary>Size when neither minimised nor maximised.</summary>
    public static (int Width, int Height) RestoredSize(nint hwnd)
    {
        var placement = new WindowPlacement { Size = 44 };
        GetWindowPlacement(hwnd, ref placement);
        return (placement.Normal.Right - placement.Normal.Left, placement.Normal.Bottom - placement.Normal.Top);
    }

    [ThreadStatic] private static List<nint>? _found;

    public static unsafe List<nint> TopLevelWindows()
    {
        _found = [];
        EnumWindows(&Collect, 0);
        return _found;

        [UnmanagedCallersOnly]
        static int Collect(nint hwnd, nint param) { _found!.Add(hwnd); return 1; }
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct PowerStatus { public byte PluggedIn, BatteryFlag, BatteryPercent, SystemFlag; public int LifeTime, FullLifeTime; }

    [LibraryImport("kernel32.dll")] [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool GetSystemPowerStatus(out PowerStatus status);

    [StructLayout(LayoutKind.Sequential)]
    public struct ScreenPoint { public int X, Y; }

    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool GetCursorPos(out ScreenPoint point);

    [LibraryImport("user32.dll")] private static partial short GetAsyncKeyState(int key);

    public static bool IsKeyDown(int key) => GetAsyncKeyState(key) < 0;
}
