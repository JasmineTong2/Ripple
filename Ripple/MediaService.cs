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
    bool CanPrevious, bool CanToggle, bool CanNext, bool CanSeek);

/// <summary>What Windows reports as now playing, from any app that supports the system media controls.</summary>
internal sealed class MediaService : IDisposable
{
    private readonly Dispatcher _dispatcher = Dispatcher.CurrentDispatcher;
    private SessionManager? _manager;
    private Session? _session;
    private string? _chosen; // id of the player the user picked; null follows Windows' choice
    private GlobalSystemMediaTransportControlsSessionTimelineProperties? _timeline;
    private DateTimeOffset _timelineReceived;
    private (TimeSpan Position, DateTimeOffset At)? _sought; // where the user jumped to, until the player confirms
    private (TimeSpan Position, DateTimeOffset At)? _changed; // where it was when it was paused or went on
    private double? _rate; // 0 while paused, null while still unknown
    private DateTimeOffset _pausedAt;
    private int _refreshId;
    private bool _disposed;

    public NowPlaying? Current { get; private set; }
    public IReadOnlyList<MediaPlayerChoice> Players { get; private set; } = [];
    public event Action? Changed;
    public event Action? PlayersChanged;
    public event Action? TimelineChanged;

    public TimeSpan Duration => _timeline == null ? TimeSpan.Zero : _timeline.EndTime - _timeline.StartTime;

    /// <summary>Players report their position only now and then, so the time since then is added.</summary>
    public TimeSpan Position
    {
        get
        {
            if (_timeline == null) return TimeSpan.Zero;
            var now = DateTimeOffset.Now;
            // Some players never fill in when they reported.
            var reported = now - _timeline.LastUpdatedTime < TimeSpan.FromDays(1) ? _timeline.LastUpdatedTime : _timelineReceived;
            var (position, at) = (_timeline.Position - _timeline.StartTime, reported);
            if (_sought is { } sought && reported < sought.At && now - sought.At < TimeSpan.FromSeconds(3)) (position, at) = sought;
            else if (_changed is { } changed && reported < changed.At) (position, at) = changed;
            position += (now - at) * (_rate ?? 0);
            return position < TimeSpan.Zero ? TimeSpan.Zero : position > Duration ? Duration : position;
        }
    }

    public async void Start()
    {
        try { _manager = await SessionManager.RequestAsync(); }
        catch (COMException) { return; } // media features not installed (Windows N editions)
        if (_disposed) return;
        _manager.CurrentSessionChanged += OnSessionChanged;
        _manager.SessionsChanged += OnSessionsChanged;
        BindSession();
    }

    /// <summary>Stays with this player until it closes, or until another one starts while it is paused.</summary>
    public void Select(string id)
    {
        _chosen = id;
        BindSession();
    }

    public void Seek(TimeSpan position)
    {
        if (_timeline == null) return;
        _sought = (position, DateTimeOffset.Now);
        long ticks = (_timeline.StartTime + position).Ticks;
        Send(s => s.TryChangePlaybackPositionAsync(ticks));
    }

    public void Previous() => Send(s => s.TrySkipPreviousAsync());
    public void Toggle() => Send(s => s.TryTogglePlayPauseAsync());
    public void Next() => Send(s => s.TrySkipNextAsync());

    private async void Send(Func<Session, IAsyncOperation<bool>> command)
    {
        if (_session == null) return;
        _chosen = _session.SourceAppUserModelId; // stay with the player the user is working with
        try { await command(_session); }
        catch (COMException) { } // the player closed meanwhile
    }

    // These events arrive on background threads.
    private void OnSessionChanged(SessionManager sender, CurrentSessionChangedEventArgs e) => _dispatcher.BeginInvoke(() =>
    {
        // Pausing a player makes Windows turn to another one that is playing. The user did not ask for that; but when
        // something else starts later on, they did.
        if (_rate == 0 && DateTimeOffset.Now - _pausedAt > TimeSpan.FromSeconds(2)) _chosen = null;
        BindSession();
    });
    private void OnSessionsChanged(SessionManager sender, SessionsChangedEventArgs e) => _dispatcher.BeginInvoke(() =>
    {
        if (_chosen != null && Find(_chosen) == null) { _chosen = null; BindSession(); }
        else UpdatePlayers();
    });
    private void OnTimelineChanged(Session sender, TimelinePropertiesChangedEventArgs e) => _dispatcher.BeginInvoke(() =>
    {
        ReadTimeline();
        TimelineChanged?.Invoke();
    });
    private void OnPropertiesChanged(Session sender, MediaPropertiesChangedEventArgs e) => _dispatcher.BeginInvoke(Refresh);
    private void OnPlaybackChanged(Session sender, PlaybackInfoChangedEventArgs e) => _dispatcher.BeginInvoke(Refresh);

    private void BindSession()
    {
        if (_disposed) return;
        Unbind();
        _session = (_chosen != null ? Find(_chosen) : null) ?? _manager!.GetCurrentSession();
        _sought = _changed = null;
        if (_session != null)
        {
            _session.MediaPropertiesChanged += OnPropertiesChanged;
            _session.PlaybackInfoChanged += OnPlaybackChanged;
            _session.TimelinePropertiesChanged += OnTimelineChanged;
        }
        _rate = null;
        ReadTimeline();
        UpdatePlayers();
        Refresh();
    }

    private Session? Find(string id)
    {
        try { return _manager!.GetSessions().FirstOrDefault(s => s.SourceAppUserModelId == id); }
        catch (COMException) { return null; }
    }

    private void ReadTimeline()
    {
        _timelineReceived = DateTimeOffset.Now;
        try { _timeline = _session?.GetTimelineProperties(); }
        catch (COMException) { _timeline = null; }
    }

    /// <summary>Lists the players that have something to play. Also call it before showing the list, as pausing is not announced.</summary>
    public void UpdatePlayers()
    {
        if (_manager == null || _disposed) return;
        try
        {
            string? selected = _session?.SourceAppUserModelId;
            var ids = _manager.GetSessions()
                .Where(s => s.GetPlaybackInfo().PlaybackStatus is not (Status.Closed or Status.Stopped or Status.Opened))
                .Select(s => s.SourceAppUserModelId).Distinct().ToList();
            var players = ids.Select(id =>
            {
                var (name, icon) = MediaPlayers.Describe(id);
                return new MediaPlayerChoice(id, name, icon, id == selected, ShowName: ids.Count <= 3);
            }).ToList();
            if (players.SequenceEqual(Players)) return;
            Players = players;
        }
        catch (COMException) { return; } // a player closed meanwhile; its event brings us here again
        PlayersChanged?.Invoke();
    }

    private void Unbind()
    {
        if (_session == null) return;
        _session.MediaPropertiesChanged -= OnPropertiesChanged;
        _session.PlaybackInfoChanged -= OnPlaybackChanged;
        _session.TimelinePropertiesChanged -= OnTimelineChanged;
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
                if (id == _refreshId)
                {
                    double rate = playback.PlaybackStatus == Status.Playing ? playback.PlaybackRate ?? 1 : 0;
                    if (_rate != null && _rate != rate) (_changed, _sought) = ((Position, DateTimeOffset.Now), null);
                    if (rate == 0 && _rate != 0) _pausedAt = DateTimeOffset.Now;
                    _rate = rate;
                    ReadTimeline();
                }
                if (!string.IsNullOrWhiteSpace(info?.Title) && playback.PlaybackStatus is not (Status.Closed or Status.Stopped))
                {
                    var can = playback.Controls;
                    result = new NowPlaying(info.Title, info.Artist, await LoadCover(info.Thumbnail),
                        playback.PlaybackStatus == Status.Playing,
                        can.IsPreviousEnabled, can.IsPlayPauseToggleEnabled || can.IsPauseEnabled || can.IsPlayEnabled,
                        can.IsNextEnabled, can.IsPlaybackPositionEnabled);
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
        if (_manager == null) return;
        _manager.CurrentSessionChanged -= OnSessionChanged;
        _manager.SessionsChanged -= OnSessionsChanged;
    }
}
