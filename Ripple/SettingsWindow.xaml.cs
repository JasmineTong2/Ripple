using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;

namespace Ripple;

public partial class SettingsWindow : Window
{
    private readonly Action<Notice> _showNotice;

    internal SettingsWindow(Settings settings, Action<Notice> showNotice)
    {
        _showNotice = showNotice;
#pragma warning disable WPF0001 // the Windows 11 look is still marked experimental in WPF
        ThemeMode = ThemeMode.System;
#pragma warning restore WPF0001
        InitializeComponent();
        DataContext = settings;
        AutostartSwitch.IsChecked = Autostart.Enabled;
        VersionText.Text = "版本 " + Assembly.GetExecutingAssembly().GetName().Version!.ToString(3);

        // In the order of the pages in the XAML.
        Navigation.ItemsSource = new[]
        {
            new Page("\uE713", "常规"), new Page("\uE790", "外观"), new Page("\uE8BD", "消息"),
            new Page("\uE8D6", "音乐"), new Page("\uE8B7", "文件暂存"), new Page("\uE772", "设备与隐私"), new Page("\uE946", "关于"),
        };
        Navigation.SelectedIndex = 0;
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        // No title bar colour of its own, even if the user chose accent-coloured title bars.
        const int captionColor = 35, none = unchecked((int)0xFFFFFFFE);
        Native.DwmSetWindowAttribute(new WindowInteropHelper(this).Handle, captionColor, none, sizeof(int));
    }

    private sealed record Page(string Icon, string Name);

    private void Navigation_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        for (int i = 0; i < Pages.Children.Count; i++)
            Pages.Children[i].Visibility = i == Navigation.SelectedIndex ? Visibility.Visible : Visibility.Collapsed;
        Scroller.ScrollToTop();
    }

    private void Autostart_Click(object sender, RoutedEventArgs e) => Autostart.Enabled = AutostartSwitch.IsChecked == true;

    private void Preview_Click(object sender, RoutedEventArgs e) =>
        _showNotice(new Notice("Ripple", "这是一条示例消息", "光会像涟漪一样轻轻荡开", null));
}
