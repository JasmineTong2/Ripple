using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Ripple;

/// <summary>Icon and launch for an app known by exe path or by shell:AppsFolder\id.</summary>
internal static partial class ShellApp
{
    /// <param name="preview">Show the content of pictures and videos instead of the icon of their type.</param>
    public static ImageSource? GetIcon(string target, int size, bool preview = false)
    {
        if (FindItem(target) is not { } item) return null;
        const int iconOnly = 4, biggerAllowed = 1;
        if (item.GetImage(new ImageSize { Width = size, Height = size }, preview ? biggerAllowed : iconOnly, out nint bitmap) != 0) return null;
        try
        {
            var image = Imaging.CreateBitmapSourceFromHBitmap(bitmap, 0, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            image.Freeze();
            return image;
        }
        finally { Native.DeleteObject(bitmap); }
    }

    /// <summary>The name Windows shows for it, or null if it does not exist.</summary>
    public static string? GetName(string target) =>
        FindItem(target) is IShellItem2 item && item.GetDisplayName(0, out string? name) == 0 ? name : null;

    /// <summary>Brings the running app to the front, or starts it if it has no window.</summary>
    public static void Open(string target)
    {
        // Starting a chat app again is not harmless: WeChat answers with a second login window.
        bool viaShell = target.StartsWith("shell:");
        string? exe = viaShell ? GetShortcutTarget(target) : target;
        if (exe != null && AppWindow.Activate(exe, includeHidden: !viaShell)) return;

        // Explorer opens a Documents window for an unknown id, so check first.
        if (FindItem(target) == null) return;
        Native.AllowSetForegroundWindow(-1); // lets the app raise a window it already has
        try
        {
            if (viaShell) Process.Start("explorer.exe", target)?.Dispose();
            else Process.Start(new ProcessStartInfo(target) { UseShellExecute = true })?.Dispose();
        }
        catch (Win32Exception) { } // launch refused or cancelled
    }

    /// <summary>The exe behind a shell:AppsFolder entry; null for store apps, which Windows activates correctly itself.</summary>
    private static string? GetShortcutTarget(string target)
    {
        var linkTarget = new PropertyKey { Format = new Guid("B9B4B3FC-2B51-4A42-B5D8-324146AFCF25"), Id = 2 };
        return FindItem(target) is IShellItem2 item && item.GetString(in linkTarget, out string? path) == 0
            && path?.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) == true ? path : null;
    }

    private static IShellItemImageFactory? FindItem(string target)
    {
        var iid = typeof(IShellItemImageFactory).GUID;
        return SHCreateItemFromParsingName(target, 0, in iid, out var item) == 0 ? item : null;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHCreateItemFromParsingName(string name, nint context, in Guid iid,
        [MarshalAs(UnmanagedType.Interface)] out IShellItemImageFactory? item);

    [StructLayout(LayoutKind.Sequential)]
    private struct ImageSize { public int Width, Height; }

    [ComImport, Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItemImageFactory
    {
        [PreserveSig] int GetImage(ImageSize size, int flags, out nint bitmap);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PropertyKey { public Guid Format; public int Id; }

    // The methods without parameters are not used; they keep the others in their place in the table.
    [ComImport, Guid("7e9fb0d3-919f-4307-ab2e-9b1860310c93"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItem2
    {
        void BindToHandler(); void GetParent(); [PreserveSig] int GetDisplayName(uint form, [MarshalAs(UnmanagedType.LPWStr)] out string? name); void GetAttributes(); void Compare();
        void GetPropertyStore(); void GetPropertyStoreWithCreateObject(); void GetPropertyStoreForKeys();
        void GetPropertyDescriptionList(); void Update(); void GetProperty(); void GetCLSID(); void GetFileTime(); void GetInt32();
        [PreserveSig] int GetString(in PropertyKey key, [MarshalAs(UnmanagedType.LPWStr)] out string? value);
    }
}
