using System.Diagnostics;
using System.IO;
using System.Windows.Threading;
using Microsoft.Win32;

namespace Ripple;

/// <summary>Reports which apps are using the microphone or camera, from the same records as Windows' own privacy icon.</summary>
internal sealed class PrivacyWatcher : IDisposable
{
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private bool _reading;

    public IReadOnlyList<string> Microphone { get; private set; } = [];
    public IReadOnlyList<string> Camera { get; private set; } = [];
    public event Action? Changed;

    public void Start()
    {
        _timer.Tick += (_, _) => Check();
        _timer.Start();
        Check();
    }

    private async void Check()
    {
        if (_reading) return;
        _reading = true;
        var (microphone, camera) = await Task.Run(() => (UsersOf("microphone"), UsersOf("webcam")));
        _reading = false;
        if (!_timer.IsEnabled || (microphone.SequenceEqual(Microphone) && camera.SequenceEqual(Camera))) return;
        (Microphone, Camera) = (microphone, camera);
        Changed?.Invoke();
    }

    private static List<string> UsersOf(string capability)
    {
        const string store = @"Software\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\";
        var users = new List<string>();
        using var root = Registry.CurrentUser.OpenSubKey(store + capability);
        if (root == null) return users;

        foreach (string package in root.GetSubKeyNames())
            if (package != "NonPackaged" && InUse(root, package))
                users.Add(package.Split('_')[0].Split('.')[^1]);

        using var desktop = root.OpenSubKey("NonPackaged");
        foreach (string key in desktop?.GetSubKeyNames() ?? [])
        {
            if (!InUse(desktop!, key)) continue;
            string path = key.Replace('#', '\\');
            // An app that crashed can stay marked as in use.
            var processes = Process.GetProcessesByName(Path.GetFileNameWithoutExtension(path));
            foreach (var process in processes) process.Dispose();
            if (processes.Length > 0) users.Add(DisplayName(path));
        }
        return users;
    }

    private static bool InUse(RegistryKey parent, string name)
    {
        using var key = parent.OpenSubKey(name);
        return key?.GetValue("LastUsedTimeStart") is long start and not 0 && key.GetValue("LastUsedTimeStop") is 0L;
    }

    private static string DisplayName(string path)
    {
        string file = Path.GetFileNameWithoutExtension(path);
        if (!File.Exists(path)) return file;
        string? description = FileVersionInfo.GetVersionInfo(path).FileDescription;
        return string.IsNullOrWhiteSpace(description) ? file : description.Trim();
    }

    public void Dispose() => _timer.Stop();
}
