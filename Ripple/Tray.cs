using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using Microsoft.Win32;
using Forms = System.Windows.Forms;

namespace Ripple;

/// <summary>The icon in the notification area. A click opens the settings, a right click the menu.</summary>
internal sealed class Tray : IDisposable
{
    private readonly Forms.NotifyIcon _icon;

    public Tray(Action openSettings, Action exit)
    {
        using var stream = Application.GetResourceStream(new Uri("/Ripple;component/Assets/Ripple.ico", UriKind.Relative)).Stream;
        _icon = new Forms.NotifyIcon
        {
            Icon = new System.Drawing.Icon(stream, Forms.SystemInformation.SmallIconSize),
            Text = "Ripple",
            Visible = true,
        };
        var menu = CreateMenu(openSettings, exit);
        menu.Placement = PlacementMode.MousePoint;
        _icon.MouseUp += (_, e) =>
        {
            if (e.Button == Forms.MouseButtons.Left) openSettings();
            else if (e.Button == Forms.MouseButtons.Right) menu.IsOpen = true;
        };
    }

    /// <summary>The menu shared by the tray icon and the pill.</summary>
    public static ContextMenu CreateMenu(Action openSettings, Action exit)
    {
        var menu = new ContextMenu();
        ApplyTheme(menu);
        SystemEvents.UserPreferenceChanged += (_, _) => menu.Dispatcher.BeginInvoke(() => ApplyTheme(menu));
        Add("设置", openSettings);
        menu.Items.Add(new Separator());
        Add("退出 Ripple", exit);
        // Without the foreground, a menu does not close when the user clicks elsewhere. It must go to an ordinary
        // window: giving it to the menu itself closes the menu at once.
        menu.Opened += (_, _) =>
        {
            Native.SetForegroundWindow(new WindowInteropHelper(Application.Current.MainWindow).Handle);
            if (PresentationSource.FromVisual(menu) is HwndSource popup) Native.SetVisible(popup.Handle, true); // back above the pill
        };
        return menu;

        void Add(string text, Action action)
        {
            var item = new MenuItem { Header = text };
            item.Click += (_, _) => action();
            menu.Items.Add(item);
        }
    }

    private static void ApplyTheme(ContextMenu menu)
    {
        const string personalize = @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
        string theme = Registry.GetValue(personalize, "AppsUseLightTheme", 1) is 0 ? "Dark" : "Light";
        if (menu.Tag as string == theme) return;
        menu.Tag = theme;
        menu.Resources.MergedDictionaries.Clear();
        menu.Resources.MergedDictionaries.Add(new ResourceDictionary
            { Source = new Uri($"pack://application:,,,/PresentationFramework.Fluent;component/Themes/Fluent.{theme}.xaml") });
    }

    public void Dispose()
    {
        _icon.Visible = false; // otherwise a dead icon stays until the mouse passes over it
        _icon.Dispose();
    }
}
