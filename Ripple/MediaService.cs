using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Windows.Foundation;
using Windows.Media.Control;
using Windows.Storage.Streams;
using Session = Windows.Media.Control.GlobalSystemMediaTransportControlsSession;
using SessionManager = Windows.Media.Control.GlobalSystemMediaTransportControlsSessionManager;
using Status = Windows.Media.Control.GlobalSystemMediaTransportControlsSessionPlaybackStatus;

namespace Ripple;

internal sealed record NowPlaying(string Title, string Artist, ImageSource? Cover, bool IsPlaying,
    bool CanPrevious, bool CanToggle, bool CanNext);

/// <summary>What Windows reports as now playing, from any app that supports the system media controls.</summary>
internal sealed class MediaService : IDisposable
{
    private readonly Dispatcher _dispatcher = Dispatcher.CurrentDispatcher;
    private SessionManager? _manager;
    private Session? _session;
    private int _refreshId;
    private bool _disposed;

    public NowPlaying? Current { get; private set; }
    public event Action? Changed;

    public async void Start()
    {
        try { _manager = await SessionManager.RequestAsync(); }
        catch (COMException) { return; } // media features not installed (Windows N editions)
        if (_disposed) return;
        _manager.CurrentSessionChanged += OnSessionChanged;
        BindSession();
    }

    public void Previous() => Send(s => s.TrySkipPreviousAsync());
    public void Toggle() => Send(s => s.TryTogglePlayPauseAsync());
    public void Next() => Send(s => s.TrySkipNextAsync());

    private async void Send(Func<Session, IAsyncOperation<bool>> command)
    {
        if (_session == null) return;
        try { await command(_session); }
        catch (COMException) { } // the player closed meanwhile
    }

    // These events arrive on background threads.
    private void OnSessionChanged(SessionManager sender, CurrentSessionChangedEventArgs e) => _dispatcher.BeginInvoke(BindSession);
    private void OnPropertiesChanged(Session sender, MediaPropertiesChangedEventArgs e) => _dispatcher.BeginInvoke(Refresh);
    private void OnPlaybackChanged(Session sender, PlaybackInfoChangedEventArgs e) => _dispatcher.BeginInvoke(Refresh);

    private void BindSession()
    {
        if (_disposed) return;
        Unbind();
        _session = _manager!.GetCurrentSession();
        if (_session != null)
        {
            _session.MediaPropertiesChanged += OnPropertiesChanged;
            _session.PlaybackInfoChanged += OnPlaybackChanged;
        }
        Refresh();
    }

    private void Unbind()
    {
        if (_session == null) return;
        _session.MediaPropertiesChanged -= OnPropertiesChanged;
        _session.PlaybackInfoChanged -= OnPlaybackChanged;
        _session = null;
    }

    private async void Refresh()
    {
        int id = ++_refreshId;
        NowPlaying? result = null;
        if (_session is { } session)
        {
            try
            {
                var info = await session.TryGetMediaPropertiesAsync();
                var playback = session.GetPlaybackInfo();
                if (!string.IsNullOrWhiteSpace(info?.Title) && playback.PlaybackStatus is not (Status.Closed or Status.Stopped))
                {
                    var can = playback.Controls;
                    result = new NowPlaying(info.Title, info.Artist, await LoadCover(info.Thumbnail),
                        playback.PlaybackStatus == Status.Playing,
                        can.IsPreviousEnabled, can.IsPlayPauseToggleEnabled || can.IsPauseEnabled || can.IsPlayEnabled,
                        can.IsNextEnabled);
                }
            }
            catch (COMException) { } // the player closed meanwhile
        }
        if (id != _refreshId || _disposed) return; // a newer refresh has taken over
        Current = result;
        Changed?.Invoke();
    }

    private static async Task<ImageSource?> LoadCover(IRandomAccessStreamReference? thumbnail)
    {
        if (thumbnail == null) return null;
        try
        {
            using var source = await thumbnail.OpenReadAsync();
            using var memory = new MemoryStream();
            await source.AsStreamForRead().CopyToAsync(memory);
            memory.Position = 0;
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.DecodePixelHeight = 160;
            image.StreamSource = memory;
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch (Exception) { return null; } // players supply broken images in many ways; the cover is optional
    }

    public void Dispose()
    {
        _disposed = true;
        Unbind();
        if (_manager != null) _manager.CurrentSessionChanged -= OnSessionChanged;
    }
}
