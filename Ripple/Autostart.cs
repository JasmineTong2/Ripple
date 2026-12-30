using Microsoft.Win32;

namespace Ripple;

/// <summary>Starting with Windows. The registry is the only record, so Windows' own list and ours cannot disagree.</summary>
internal static class Autostart
{
    private const string Run = @"Software\Microsoft\Windows\CurrentVersion\Run", Name = "Ripple";
    private static string Command => $"\"{Environment.ProcessPath}\"";

    public static bool Enabled
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(Run);
            return key?.GetValue(Name) != null;
        }
        set
        {
            using var key = Registry.CurrentUser.CreateSubKey(Run);
            if (value) key.SetValue(Name, Command);
            else key.DeleteValue(Name, throwOnMissingValue: false);
        }
    }

    /// <summary>Corrects the entry after the program was moved.</summary>
    public static void Refresh()
    {
        if (Enabled) Enabled = true;
    }
}
