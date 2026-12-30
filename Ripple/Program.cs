using System.Windows;
using Velopack;

namespace Ripple;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        // Must come first: the installer starts the program with special arguments to let it take part.
        VelopackApp.Build()
            .OnBeforeUninstallFastCallback(_ => { Autostart.Enabled = false; Settings.Delete(); })
            .Run();

        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000))
        {
            MessageBox.Show("Ripple 需要 Windows 11 才能运行。", "Ripple", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var app = new App();
        app.InitializeComponent();
        app.Run();
    }
}
