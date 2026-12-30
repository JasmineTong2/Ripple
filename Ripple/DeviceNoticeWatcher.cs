using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Windows.Threading;
using Microsoft.Win32;
using NAudio.CoreAudioApi;
using Windows.Devices.Enumeration;

namespace Ripple;

/// <summary>
/// Reports devices being connected or disconnected, by cable or Bluetooth, and batteries running low.
/// Windows signals "something changed" in several unreliable ways, so every signal just leads to comparing the
/// list of connected devices with the previous one.
/// </summary>
internal sealed class DeviceNoticeWatcher : IDisposable
{
    private const string ContainerId = "System.Devices.ContainerId", ClassGuid = "System.Devices.ClassGuid";
    private const string Battery = "{104EA319-6EE2-4701-BD47-8DDBF425BBE5} 2";
    private const string Connected = "System.Devices.Connected:=System.StructuredQueryType.Boolean#True";
    private const string Present = "System.Devices.Present:=System.StructuredQueryType.Boolean#True";
    private static readonly Guid ThisComputer = new("00000000-0000-0000-ffff-ffffffffffff");

    // Checked in this order: a headset also has buttons that count as a keyboard.
    private static readonly (string Class, string Glyph)[] Kinds =
    [
        ("4d36e96e-e325-11ce-bfc1-08002be10318", ""),       // monitor: ignored, as it "disconnects" whenever it sleeps
        ("4d36e96c-e325-11ce-bfc1-08002be10318", "\uE7F6"), // sound: headphones
        ("ca3e7ab9-b4c3-4ae6-8251-579ef933890f", "\uE722"), // camera
        ("eec5ad98-8080-425f-922a-dabf3de3f69a", "\uE8EA"), // portable device: phone
        ("4d36e967-e325-11ce-bfc1-08002be10318", "\uE88E"), // disk: USB drive
        ("d61ca365-5af4-4486-998b-9db734c6ca3e", "\uE7FC"), // Xbox controller
        ("4d36e96b-e325-11ce-bfc1-08002be10318", "\uE92E"), // keyboard
        ("4d36e96f-e325-11ce-bfc1-08002be10318", "\uE962"), // mouse
        ("e0cbf06c-cd8b-4647-bb8a-263b43f0f974", "\uE702"), // Bluetooth
    ];

    // Print queue and software device.
    private static readonly HashSet<string?> SoftwareOnly =
        ["1ed2bbf9-11f0-4084-b21f-ad83a8e6dcdc", "62f9c741-b25a-46ce-b54c-9bccce08b6f2"];

    private sealed record Device(string Name, string Glyph, int? Battery);

    private readonly HwndSource _window;
    private readonly Dispatcher _dispatcher = Dispatcher.CurrentDispatcher;
    private readonly DispatcherTimer _settle = new() { Interval = TimeSpan.FromSeconds(1.2) };
    private readonly DispatcherTimer _routine = new() { Interval = TimeSpan.FromSeconds(30) };
    private readonly DeviceWatcher _watcher = DeviceInformation.CreateWatcher(Connected, [], DeviceInformationKind.DeviceContainer);
    private readonly MMDeviceEnumerator _audio = new();
    private readonly MMDeviceNotificationClient _audioNotifications;
    private readonly Dictionary<string, int> _warned = []; // lowest battery step already reported
    private Dictionary<string, Device>? _devices;
    private bool? _pluggedIn;
    private bool _comparing, _again, _justWoke;

    public event Action<Notice>? Received;

    public DeviceNoticeWatcher(HwndSource window)
    {
        _window = window;
        window.AddHook(OnMessage);
        _settle.Tick += (_, _) => { _settle.Stop(); Compare(); };
        _routine.Tick += (_, _) => Compare();
        _watcher.Added += (_, _) => _dispatcher.BeginInvoke(CompareSoon);
        _watcher.Removed += (_, _) => _dispatcher.BeginInvoke(CompareSoon);
        _watcher.Updated += (_, _) => { };
        _audioNotifications = _audio.CreateNotificationClient(false);
        _audioNotifications.DeviceStateChanged += (_, e) =>
        {
            string id = e.DeviceId;
            _dispatcher.BeginInvoke(() => OnJackChanged(id));
        };
        SystemEvents.PowerModeChanged += OnPowerModeChanged;
    }

    public void Start()
    {
        _watcher.Start();
        _routine.Start();
        Compare();
    }

    private void CompareSoon()
    {
        if (!_routine.IsEnabled) return;
        _settle.Stop(); // wait until the burst of changes for one device is over
        _settle.Start();
    }

    private nint OnMessage(nint hwnd, int message, nint wParam, nint lParam, ref bool handled)
    {
        const int deviceChange = 0x219, nodesChanged = 7;
        if (message == deviceChange && wParam == nodesChanged) CompareSoon();
        return 0;
    }

    private void OnPowerModeChanged(object sender, PowerModeChangedEventArgs e) => _dispatcher.BeginInvoke(() =>
    {
        // Everything reconnects after sleep; that is not news.
        if (e.Mode == PowerModes.Resume) _justWoke = true;
        CompareSoon();
    });

    private async void Compare()
    {
        if (_comparing) { _again = true; return; }
        _comparing = true;
        try
        {
            var now = await ReadDevices();
            if (!_routine.IsEnabled) return;
            Report(_devices, now);
            _devices = now;
            CheckComputerBattery();
        }
        catch (COMException) { } // the device service is busy; the next signal or routine check retries
        finally
        {
            _comparing = _justWoke = false;
            if (_again) { _again = false; CompareSoon(); }
        }
    }

    private void Report(Dictionary<string, Device>? before, Dictionary<string, Device> now)
    {
        if (before != null && !_justWoke)
        {
            foreach (var (id, device) in now)
                if (!before.ContainsKey(id))
                    Send(device.Name, device.Battery is { } level ? $"已连接 · 电量 {level}%" : "已连接", device.Glyph);
            foreach (var (id, device) in before)
                if (!now.ContainsKey(id)) Send(device.Name, "已断开", device.Glyph);
        }
        foreach (var (id, device) in now)
            if (device.Battery is { } level) WarnIfLow(id, device.Name, level, device.Glyph);
        foreach (string id in _warned.Keys.Where(id => id != "" && !now.ContainsKey(id)).ToList()) _warned.Remove(id);
    }

    private void Send(string name, string state, string glyph) =>
        Received?.Invoke(new Notice("", name, state, null) { Kind = NoticeKind.Device, Glyph = glyph });

    private void WarnIfLow(string id, string name, int level, string glyph)
    {
        if (level > 25) _warned.Remove(id);
        int step = level <= 10 ? 10 : level <= 20 ? 20 : 0;
        if (step == 0 || (_warned.TryGetValue(id, out int warned) && warned <= step)) return;
        _warned[id] = step;
        Received?.Invoke(new Notice("", name, $"电量不足 · 剩余 {level}%", null) { Kind = NoticeKind.LowBattery, Glyph = glyph });
    }

    private void CheckComputerBattery()
    {
        const string glyph = "\uE83F";
        if (!Native.GetSystemPowerStatus(out var power) || power.BatteryPercent > 100) return; // no battery
        bool pluggedIn = power.PluggedIn == 1;
        if (_pluggedIn is { } before && before != pluggedIn)
            Send(pluggedIn ? "已接通电源" : "正在使用电池", $"电量 {power.BatteryPercent}%", glyph);
        _pluggedIn = pluggedIn;
        if (pluggedIn) _warned.Remove("");
        else WarnIfLow("", "电脑", power.BatteryPercent, glyph);
    }

    /// <summary>The headphone jack belongs to the computer itself, so it is not a device of its own.</summary>
    private void OnJackChanged(string id)
    {
        const int headphones = 3, headset = 5;
        var formFactor = new PropertyKey(new Guid("1da5d803-d492-4edd-8c23-e0c0ffee7f0e"), 0);
        var container = new PropertyKey(new Guid("8c7ed206-3f8a-4827-b3ab-ae9e1faefc6c"), 2);
        try
        {
            using var device = _audio.GetDevice(id);
            if (device.State is not (DeviceState.Active or DeviceState.Unplugged)) return;
            var properties = device.Properties;
            if (!properties.Contains(formFactor) || Convert.ToInt32(properties[formFactor].Value) is not (headphones or headset)) return;
            if (!properties.Contains(container) || properties[container].Value is not Guid owner || owner != ThisComputer) return;
            Send("有线耳机", device.State == DeviceState.Active ? "已连接" : "已断开", "\uE7F6");
        }
        catch (COMException) { } // already gone
    }

    private static async Task<Dictionary<string, Device>> ReadDevices()
    {
        var containers = await DeviceInformation.FindAllAsync(Connected, [], DeviceInformationKind.DeviceContainer);
        var parts = await DeviceInformation.FindAllAsync(Present, [ContainerId, ClassGuid, Battery], DeviceInformationKind.Device);
        return await Task.Run(() =>
        {
            var byContainer = parts.ToLookup(p => p.Properties.GetValueOrDefault(ContainerId) as Guid?);
            var result = new Dictionary<string, Device>();
            foreach (var container in containers)
            {
                if (!Guid.TryParse(container.Id, out var id) || id == ThisComputer || string.IsNullOrWhiteSpace(container.Name)) continue;
                if (container.Name.Contains("hub", StringComparison.OrdinalIgnoreCase)) continue;
                var own = byContainer[id].ToList();
                var classes = own.Select(p => p.Properties.GetValueOrDefault(ClassGuid)?.ToString()?.Trim('{', '}').ToLowerInvariant()).ToHashSet();
                if (classes.IsSubsetOf(SoftwareOnly)) continue; // e.g. "Microsoft Print to PDF"
                string glyph = Kinds.Where(k => classes.Contains(k.Class)).Select(k => k.Glyph).FirstOrDefault("\uE88E"); // else: USB
                if (glyph == "") continue;
                int? battery = own.Select(p => p.Properties.GetValueOrDefault(Battery)).OfType<byte>().Select(b => (int?)b).Min();
                result[container.Id] = new Device(container.Name.Trim(), glyph, battery);
            }
            return result;
        });
    }

    public void Dispose()
    {
        SystemEvents.PowerModeChanged -= OnPowerModeChanged;
        _window.RemoveHook(OnMessage);
        _settle.Stop();
        _routine.Stop();
        if (_watcher.Status is DeviceWatcherStatus.Started or DeviceWatcherStatus.EnumerationCompleted) _watcher.Stop();
        _audioNotifications.Dispose();
        _audio.Dispose();
    }
}
