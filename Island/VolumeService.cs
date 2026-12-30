using System.Runtime.InteropServices;
using System.Windows.Threading;
using NAudio.CoreAudioApi;

namespace Island;

/// <summary>Master volume of the default output device. Use from the UI thread; Changed is raised there.</summary>
internal sealed class VolumeService : IDisposable
{
    private readonly Dispatcher _dispatcher = Dispatcher.CurrentDispatcher;
    private readonly MMDeviceEnumerator _enumerator = new();
    private readonly MMDeviceNotificationClient _notifications;
    private MMDevice? _device;

    /// <summary>The argument is true when the volume moved, false when the output device was switched.</summary>
    public event Action<bool>? Changed;

    public bool Available => _device != null;
    public double Level { get; private set; }
    public bool Muted { get; private set; }

    public VolumeService()
    {
        BindDefaultDevice();
        _notifications = _enumerator.CreateNotificationClient(false);
        _notifications.DefaultDeviceChanged += OnDefaultDeviceChanged;
    }

    public void SetLevel(double level) => Try(v =>
    {
        v.MasterVolumeLevelScalar = (float)Math.Clamp(level, 0, 1);
        if (v.Mute) v.Mute = false;
    });

    public void ToggleMute() => Try(v => v.Mute = !v.Mute);

    private void Try(Action<AudioEndpointVolume> action)
    {
        if (_device == null) return;
        try { action(_device.AudioEndpointVolume); }
        catch (COMException) { return; } // device just unplugged; the default-device callback rebinds
        Refresh();
    }

    private void BindDefaultDevice()
    {
        _device?.Dispose();
        _device = null;
        try
        {
            _device = _enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            var volume = _device.AudioEndpointVolume;
            volume.OnVolumeNotification += _ => _dispatcher.BeginInvoke(Refresh);
            Level = volume.MasterVolumeLevelScalar;
            Muted = volume.Mute;
        }
        catch (COMException) { _device = null; } // no output device
    }

    // Reads the live value instead of the notification's, so late notifications cannot make a drag jump back.
    private void Refresh()
    {
        if (_device == null) return;
        double level;
        bool muted;
        try
        {
            level = _device.AudioEndpointVolume.MasterVolumeLevelScalar;
            muted = _device.AudioEndpointVolume.Mute;
        }
        catch (COMException) { return; }
        if (Math.Abs(level - Level) < 0.0005 && muted == Muted) return;
        (Level, Muted) = (level, muted);
        Changed?.Invoke(true);
    }

    private void OnDefaultDeviceChanged(object? sender, DefaultDeviceChangedEventArgs e)
    {
        if (e.Flow != DataFlow.Render || e.Role != Role.Multimedia) return;
        _dispatcher.BeginInvoke(() => { BindDefaultDevice(); Changed?.Invoke(false); });
    }

    public void Dispose()
    {
        _notifications.Dispose();
        _device?.Dispose();
        _device = null;
        _enumerator.Dispose();
    }
}
