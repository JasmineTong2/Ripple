using System.Windows;

namespace Ripple;

public partial class App : Application
{
    private Mutex? _singleInstance;
    private EventWaitHandle? _showSettings;
    private Settings _settings = null!;
    private SettingsWindow? _window;
    private Tray? _tray;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        _singleInstance = new Mutex(true, "Ripple.Running", out bool first);
        _showSettings = new EventWaitHandle(false, EventResetMode.AutoReset, "Ripple.ShowSettings");
        if (!first)
        {
            _showSettings.Set(); // starting Ripple again opens the settings of the one that is running
            Shutdown();
            return;
        }
        ThreadPool.RegisterWaitForSingleObject(_showSettings, (_, _) => Dispatcher.BeginInvoke(OpenSettings), null, -1, false);

        _settings = Settings.Load();
        Autostart.Refresh();
        var main = new MainWindow(_settings, Tray.CreateMenu(OpenSettings, Exit));
        MainWindow = main;
        main.Show();
        _tray = new Tray(OpenSettings, Exit);

        if (_settings.IsFirstRun)
        {
            _settings.Save();
            main.ShowNotice(new Notice("Ripple", "你好，我在这里", "点一下展开，右键打开设置", null));
        }

        void Exit() => MainWindow?.Close();
    }

    private void OpenSettings()
    {
        if (_window == null)
        {
            _window = new SettingsWindow(_settings, ((MainWindow)MainWindow).ShowNotice);
            _window.Closed += (_, _) => _window = null;
            _window.Show();
        }
        if (_window.WindowState == WindowState.Minimized) _window.WindowState = WindowState.Normal;
        _window.Activate();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _tray?.Dispose();
        _settings?.Save();
        base.OnExit(e);
    }
}
