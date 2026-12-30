using System.Windows;

namespace Island;

public partial class App : Application
{
    private Mutex? _singleInstance;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        _singleInstance = new Mutex(true, "Beautify.Island", out bool first);
        if (!first) { Shutdown(); return; }

        MainWindow = new MainWindow();
        MainWindow.Show();
    }
}
