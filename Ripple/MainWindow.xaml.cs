using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Microsoft.Win32;

namespace Ripple;

public partial class MainWindow : Window
{
    private const double TopMargin = 8;
    private const double ExpandedRadius = 36;
    private const double CompactHeight = 36, HoverHeight = 40, HoverExtraWidth = 16;
    private const double ClockWidth = 130, MediaWidth = 250, VolumeWidth = 210;
    private static readonly Size Expanded = new(380, 148); // with only the head and volume rows; see ExpandedHeight
    private const double ShelfBadgeWidth = 40;

    private readonly Spring _width = new(ClockWidth, 320, 0.68);
    private readonly Spring _height = new(CompactHeight, 320, 0.74);
    private readonly DispatcherTimer _clock = new();
    private readonly DispatcherTimer _collapse = new() { Interval = TimeSpan.FromMilliseconds(500) };
    private readonly DispatcherTimer _volumeHud = new() { Interval = TimeSpan.FromSeconds(1.4) };
    private readonly DispatcherTimer _noticeTimer = new();
    private readonly Queue<Notice> _notices = new();
    private readonly ToastWatcher _toasts = new();
    private readonly PrivacyWatcher _privacy = new();
    private readonly VolumeService _volume = new();
    private readonly MediaService _media = new();
    private readonly FullscreenWatcher _fullscreen = new();
    private readonly DispatcherTimer _lightness = new() { Interval = TimeSpan.FromMilliseconds(700) };
    private static readonly Size MessageSize = new(360, 84), DeviceSize = new(300, 68);
    private const double PrivacyExtraWidth = 16;
    private static readonly (string Key, double Opacity)[] Inks =
        [("Ink", 1), ("InkSoft", 0.76), ("InkTrack", 0.24), ("InkHover", 0.16), ("InkPressed", 0.28)];
    private static readonly Color DarkInk = Color.FromRgb(0x14, 0x16, 0x1C);
    private ChatWatcher _chats = null!;
    private DeviceNoticeWatcher _deviceNotices = null!;
    private Notice? _notice;
    private ImageSource? _coloredCover;
    private HaloLook _musicLook = HaloLook.Music(null);
    private FrostedBackdrop _backdrop = null!;
    private nint _hwnd;
    private bool _expanded, _animating, _hidden, _lightBackground, _copied;
    private long _lastFrame;

    private readonly Settings _settings;

    public MainWindow(Settings settings, ContextMenu menu)
    {
        _settings = settings;
        InitializeComponent();
        Pill.ContextMenu = menu;
        _settings.PropertyChanged += (_, _) => ApplySettings();
        SetInk(Colors.White, Colors.White);
        _lightness.Tick += (_, _) => AdaptToBackground();
        _clock.Tick += (_, _) => UpdateClock();
        _collapse.Tick += (_, _) => { _collapse.Stop(); _expanded = false; UpdateProgress(); Retarget(); ShowNextNotice(); };
        _volumeHud.Tick += (_, _) => { _volumeHud.Stop(); Retarget(); };
        _noticeTimer.Tick += (_, _) => { if (!Pill.IsMouseOver || _copied) DismissNotice(); };
        _toasts.Received += OnNotice;
        _privacy.Changed += UpdatePrivacy;
        _volume.Changed += OnVolumeChanged;
        _media.Changed += UpdateMedia;
        _media.PlayersChanged += () => { UpdatePlayers(); Retarget(); };
        _media.TimelineChanged += () => { UpdateProgress(); Retarget(); };
        _progress.Tick += (_, _) => UpdateProgress();
        _fullscreen.Changed += UpdateHidden;
        UpdateClock();
        UpdateVolume();
        UpdateMedia();
        _clock.Start();
        StartShelf();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        _hwnd = new WindowInteropHelper(this).Handle;
        nint style = Native.GetWindowLongPtr(_hwnd, Native.GWL_EXSTYLE);
        Native.SetWindowLongPtr(_hwnd, Native.GWL_EXSTYLE,
            style | Native.WS_EX_NOACTIVATE | Native.WS_EX_TOOLWINDOW);

        _backdrop = new FrostedBackdrop();
        // An owned window always stays above its owner, so the text can never fall behind the blur.
        new WindowInteropHelper(this).Owner = _backdrop.Hwnd;

        _backdrop.SetLevels(_settings.GlassDensity, _settings.LightLevel);
        PlaceWindows();
        Native.SetVisible(_backdrop.Hwnd, true);
        _chats = new ChatWatcher(HwndSource.FromHwnd(_hwnd));
        _chats.Received += OnNotice;
        _deviceNotices = new DeviceNoticeWatcher(HwndSource.FromHwnd(_hwnd));
        _deviceNotices.Received += OnNotice;
        _deviceNotices.Start();
        _privacy.Start();
        _toasts.Start();
        _media.Start();
        _fullscreen.Start();
        AdaptToBackground();
        _lightness.Start();
        SystemEvents.DisplaySettingsChanged += OnDisplayChanged;
    }

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        Dispatcher.BeginInvoke(PlaceWindows);
    }

    protected override void OnClosed(EventArgs e)
    {
        SystemEvents.DisplaySettingsChanged -= OnDisplayChanged;
        CompositionTarget.Rendering -= OnFrame;
        _lightness.Stop();
        _fullscreen.Dispose();
        _noticeTimer.Stop();
        _dragWatch.Stop();
        _dragGone.Stop();
        _progress.Stop();
        _toasts.Dispose();
        _chats.Dispose();
        _deviceNotices.Dispose();
        _privacy.Dispose();
        _media.Dispose();
        _volume.Dispose();
        new WindowInteropHelper(this).Owner = 0; // otherwise destroying the backdrop destroys this window too early
        _backdrop.Dispose();
        base.OnClosed(e);
    }

    private void OnDisplayChanged(object? sender, EventArgs e) => Dispatcher.BeginInvoke(PlaceWindows);

    /// <summary>Centres both windows at the top of the primary screen, which starts at pixel (0, 0).</summary>
    private void PlaceWindows()
    {
        double scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
        int w = (int)Math.Round(Width * scale), h = (int)Math.Round(Height * scale);
        int x = ((int)Math.Round(SystemParameters.PrimaryScreenWidth * scale) - w) / 2;
        _backdrop.Place(x, 0, w, h);
        Native.SetWindowPos(_hwnd, 0, x, 0, w, h, Native.SWP_NOZORDER | Native.SWP_NOACTIVATE);
        ApplyPill();
    }

    private void Retarget()
    {
        bool notice = _notice != null, volume = _volumeHud.IsEnabled, media = !volume && Playing is { IsPlaying: true };
        CompactVolume.Visibility = volume ? Visibility.Visible : Visibility.Collapsed;
        CompactMedia.Visibility = media ? Visibility.Visible : Visibility.Collapsed;
        CompactClock.Visibility = volume || media ? Visibility.Collapsed : Visibility.Visible;
        ExpandedView.IsHitTestVisible = _expanded;

        bool hover = Pill.IsMouseOver;
        bool privacy = InUse, shelf = _shelf.Count > 0;
        double compactWidth = (volume ? VolumeWidth : media ? MediaWidth : ClockWidth) + (privacy ? PrivacyExtraWidth : 0) + (shelf ? ShelfBadgeWidth : 0);
        CompactView.Margin = new Thickness(shelf ? ShelfBadgeWidth : 0, 0, privacy && media ? PrivacyExtraWidth : 0, 0);
        var noticeSize = NoticeSize;
        _width.Target = _expanded ? Expanded.Width : _filesNear ? DropSize.Width : notice ? noticeSize.Width : compactWidth + (hover ? HoverExtraWidth : 0);
        _height.Target = _expanded ? ExpandedHeight : _filesNear ? DropSize.Height : notice ? noticeSize.Height : hover ? HoverHeight : CompactHeight;
        if (_animating) return;
        _animating = true;
        _lastFrame = Stopwatch.GetTimestamp();
        CompositionTarget.Rendering += OnFrame;
    }

    private double ExpandedHeight
    {
        get
        {
            double height = Expanded.Height;
            foreach (FrameworkElement row in new FrameworkElement[] { ProgressRow, PlayersRow, ShelfRow })
                if (row.Visibility == Visibility.Visible) height += row.Height + row.Margin.Top + row.Margin.Bottom;
            return height;
        }
    }

    private void OnFrame(object? sender, EventArgs e)
    {
        double elapsed = Math.Min(Stopwatch.GetElapsedTime(_lastFrame).TotalSeconds, 0.05);
        _lastFrame = Stopwatch.GetTimestamp();
        _width.Step(elapsed);
        _height.Step(elapsed);
        ApplyPill();

        // Unhook when idle: a Rendering handler keeps WPF drawing every frame.
        if (_width.Settled && _height.Settled)
        {
            CompositionTarget.Rendering -= OnFrame;
            _animating = false;
        }
    }

    private async void AdaptToBackground()
    {
        if (_hidden || _animating) return;
        double s = VisualTreeHelper.GetDpi(this).DpiScaleX;
        int w = (int)(Pill.Width * s), h = (int)(Pill.Height * s), gap = (int)(24 * s);
        int areaWidth = (int)((Expanded.Width + 144) * s), areaHeight = (int)((Expanded.Height + 72) * s);
        int x = (int)(SystemParameters.PrimaryScreenWidth * s - w) / 2, y = (int)(TopMargin * s);

        // Reading the screen can wait for a display refresh, so keep it off the UI thread.
        double? lightness = await Task.Run(() => BackdropLightness.Measure(x, y, w, h, gap, areaWidth, areaHeight));

        // Two thresholds, so a background near the middle does not make the ink flicker.
        bool light = lightness > (_lightBackground ? 0.46 : 0.62);
        if (lightness == null || light == _lightBackground || !_lightness.IsEnabled) return;
        _lightBackground = light;
        _backdrop.SetTheme(light);
        SetInk(light ? Colors.White : DarkInk, light ? DarkInk : Colors.White);
    }

    /// <summary>Fades text and icons between colours. Uses new brushes, because WPF freezes the ones used in templates.</summary>
    private void SetInk(Color from, Color to)
    {
        Resources["InkOpposite"] = new SolidColorBrush(to == Colors.White ? DarkInk : Colors.White); // text on an ink-coloured surface
        foreach (var (key, opacity) in Inks)
        {
            var brush = new SolidColorBrush(to) { Opacity = opacity };
            if (from != to)
                brush.BeginAnimation(SolidColorBrush.ColorProperty, new ColorAnimation(from, to, TimeSpan.FromMilliseconds(350)));
            Resources[key] = brush;
        }
    }

    private void ApplyPill()
    {
        double w = _width.Value, h = _height.Value, radius = Math.Min(h / 2, ExpandedRadius);
        Pill.Width = w;
        Pill.Height = h;
        Pill.CornerRadius = new CornerRadius(radius);

        double progress = Math.Clamp((h - HoverHeight) / (Expanded.Height - HoverHeight), 0, 1);
        CompactView.Opacity = ShelfBadge.Opacity = _filesNear ? 0 : Math.Clamp(1 - progress * 6, 0, 1); // gone even at the height of the smallest notice
        // Beside the text while compact, in the corner once there is room.
        PrivacyDot.Margin = new Thickness(0, (h - 16) / 2 + (13 - (h - 16) / 2) * progress, 6 + 14 * progress, 0);
        ExpandedView.Opacity = _notice != null || (_filesNear && !_expanded) ? 0 : Math.Clamp((progress - 0.45) / 0.55, 0, 1);

        float s = (float)VisualTreeHelper.GetDpi(this).DpiScaleX;
        _backdrop.SetPill((float)((Width - w) / 2) * s, (float)TopMargin * s, (float)w * s, (float)h * s,
            (float)radius * s, s);
    }

    private void UpdateClock()
    {
        var now = DateTime.Now;
        CompactClock.Text = CompactMediaTime.Text = BigTime.Text = now.ToString("HH:mm");
        DateText.Text = now.ToString("M月d日 dddd", CultureInfo.GetCultureInfo("zh-CN"));
        _clock.Interval = TimeSpan.FromSeconds(60 - now.Second) - TimeSpan.FromMilliseconds(now.Millisecond - 20);
    }

    private NowPlaying? Playing => _settings.Music ? _media.Current : null;

    private void ApplySettings()
    {
        _backdrop.SetLevels(_settings.GlassDensity, _settings.LightLevel);
        UpdateHidden();
        UpdateMedia();
        UpdatePrivacy();
        if (!_settings.Shelf) _shelf.Clear();
    }

    private void UpdateHidden() => SetHidden(_settings.HideInFullscreen && _fullscreen.IsFullscreen);

    /// <summary>Hidden natively: WPF's own Hide would also drop the no-focus window setup.</summary>
    private void SetHidden(bool hidden)
    {
        if (_hidden == hidden) return;
        _hidden = hidden;
        if (hidden) { _collapse.Stop(); _expanded = false; _notices.Clear(); DismissNotice(); Retarget(); }
        Native.SetVisible(_backdrop.Hwnd, !hidden);
        Native.SetVisible(_hwnd, !hidden);
        UpdateHalo();
    }

    private void OnNotice(Notice notice)
    {
        bool wanted = notice.Kind switch
        {
            NoticeKind.Device => _settings.Devices,
            NoticeKind.LowBattery => _settings.LowBattery,
            _ => _settings.Messages,
        };
        if (wanted) ShowNotice(_settings.Codes ? notice : notice with { Code = null });
    }

    internal void ShowNotice(Notice notice)
    {
        if (_hidden) return; // never interrupt full screen
        if (_notices.Count == 5) _notices.Dequeue();
        _notices.Enqueue(notice);
        if (_notice == null) ShowNextNotice();
        else if (_notice.Code == null) _noticeTimer.Interval = TimeSpan.FromSeconds(2.5); // hurry when more are waiting
    }

    private void ShowNextNotice()
    {
        // While the user has the card open, messages wait until it closes.
        if (_expanded || _notice != null || !_notices.TryDequeue(out _notice)) return;
        _copied = false;
        NoticeView.Width = NoticeSize.Width;
        NoticeView.Height = NoticeSize.Height;
        NoticeApp.Text = _notice.App;
        NoticeApp.Visibility = _notice.App.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        NoticeTitle.Text = _notice.Code != null ? $"验证码 {_notice.Code}" : _notice.Title;
        NoticeBody.Text = _notice.Code != null ? "点击复制" : _notice.Body;
        NoticeBody.Visibility = NoticeBody.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        NoticeAction.Text = _notice.Code != null ? "\uE8C8" : "";
        NoticeIcon.Source = _notice.Target == null ? null : ShellApp.GetIcon(_notice.Target, 96);
        NoticeBell.Text = _notice.Glyph ?? "\uEA8F";
        NoticeBell.Visibility = NoticeIcon.Source == null ? Visibility.Visible : Visibility.Collapsed;
        NoticeView.BeginAnimation(OpacityProperty,
            new DoubleAnimation(1, TimeSpan.FromMilliseconds(180)) { BeginTime = TimeSpan.FromMilliseconds(90) });
        // A code stays longer: it takes a moment to switch to where it is needed.
        _noticeTimer.Interval = TimeSpan.FromSeconds(_notice.Code != null ? 12 : _notice.Kind is NoticeKind.Device or NoticeKind.Shelf ? 3 : _notices.Count > 0 ? 2.5 : _settings.MessageSeconds);
        _noticeTimer.Start();
        UpdateHalo();
        Retarget();
    }

    private Size NoticeSize => _notice is { Kind: not NoticeKind.Message } ? DeviceSize : MessageSize;

    private bool InUse => _settings.PrivacyLight && (_privacy.Camera.Count > 0 || _privacy.Microphone.Count > 0);

    /// <summary>A notice comes first; without one, music gives the edge a faint light in the cover's colours.</summary>
    private void UpdateHalo() => _backdrop.SetHalo(
        _hidden ? null
        : _filesNear ? HaloLook.Device
        : _notice != null ? _notice.Kind switch
        {
            NoticeKind.Device or NoticeKind.Shelf => HaloLook.Device,
            NoticeKind.LowBattery => HaloLook.LowBattery,
            _ => HaloLook.Message with { Ripple = _settings.Ripples },
        }
        : _settings.MusicLight && Playing is { IsPlaying: true } now ? MusicLook(now.Cover)
        : null);

    private HaloLook MusicLook(ImageSource? cover)
    {
        if (cover != _coloredCover) _musicLook = HaloLook.Music(CoverColors.Pick(_coloredCover = cover));
        return _musicLook;
    }

    private void UpdatePrivacy()
    {
        if (InUse)
        {
            var color = _privacy.Camera.Count > 0 ? Color.FromRgb(0x34, 0xC7, 0x59) : Color.FromRgb(0xFF, 0x9F, 0x0A);
            PrivacyCore.Fill = new SolidColorBrush(color);
            PrivacyGlow.Fill = new RadialGradientBrush(Color.FromArgb(0x70, color.R, color.G, color.B), Color.FromArgb(0, color.R, color.G, color.B));
            PrivacyDot.ToolTip = string.Join("\n", new[] { ("摄像头", _privacy.Camera), ("麦克风", _privacy.Microphone) }
                .Where(use => use.Item2.Count > 0).Select(use => $"{use.Item1}使用中：{string.Join("、", use.Item2)}"));
        }
        PrivacyDot.BeginAnimation(OpacityProperty, new DoubleAnimation(InUse ? 1 : 0, TimeSpan.FromMilliseconds(350)));
        PrivacyDot.IsHitTestVisible = InUse;
        Retarget();
    }

    private void CopyCode(string code)
    {
        if (_copied) return;
        try { Clipboard.SetDataObject(code, copy: true); }
        catch (System.Runtime.InteropServices.COMException)
        {
            NoticeBody.Text = "剪贴板正被占用，请再点一次";
            return;
        }
        _copied = true;
        NoticeBody.Text = "已复制";
        NoticeAction.Text = "\uE73E";
        _noticeTimer.Interval = TimeSpan.FromSeconds(1.3);
    }

    private void DismissNotice()
    {
        if (_notice == null) return;
        _noticeTimer.Stop();
        _notice = null;
        NoticeView.BeginAnimation(OpacityProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(100)));
        if (_notices.Count > 0) { ShowNextNotice(); return; }
        UpdateHalo();
        Retarget();
    }

    private void UpdateMedia()
    {
        var now = Playing;
        MediaPanel.Visibility = now != null ? Visibility.Visible : Visibility.Collapsed;
        ClockPanel.Visibility = now != null ? Visibility.Collapsed : Visibility.Visible;
        if (now != null)
        {
            CompactTitle.Text = TitleText.Text = now.Title;
            ArtistText.Text = now.Artist;
            ArtistText.Visibility = now.Artist.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            CompactCover.ImageSource = Cover.ImageSource = now.Cover;
            CompactNote.Visibility = CoverNote.Visibility = now.Cover == null ? Visibility.Visible : Visibility.Collapsed;
            PlayButton.Content = now.IsPlaying ? "\uE769" : "\uF5B0";
            PreviousButton.IsEnabled = now.CanPrevious;
            PlayButton.IsEnabled = now.CanToggle;
            NextButton.IsEnabled = now.CanNext;
        }
        UpdatePlayers();
        UpdateProgress();
        if (_backdrop == null) return;
        Retarget();
        UpdateHalo();
    }

    private void OnVolumeChanged(bool moved)
    {
        UpdateVolume();
        if (!moved) _chats?.BindDevice(); // the output device was switched
        if (!moved || _expanded) return;
        _volumeHud.Stop(); // restart the countdown
        _volumeHud.Start();
        Retarget();
    }

    private void UpdateVolume()
    {
        double level = _volume.Muted ? 0 : _volume.Level;
        VolumeFill.Width = level * VolumeBar.Width;
        CompactVolumeFill.Width = level * CompactVolumeBar.Width;
        VolumeText.Text = CompactVolumeText.Text = !_volume.Available ? "--" : _volume.Muted ? "静音" : $"{Math.Round(level * 100)}%";
        MuteButton.Content = CompactVolumeIcon.Text =
            _volume.Muted ? "\uE74F" : level < 0.01 ? "\uE992" : level < 0.34 ? "\uE993" : level < 0.67 ? "\uE994" : "\uE995";
        VolumeRow.IsEnabled = _volume.Available;
    }

    private void VolumeBar_Down(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true; // do not let the click collapse the pill
        VolumeBar.CaptureMouse();
        SetVolumeFromMouse(e);
    }

    private void VolumeBar_Move(object sender, MouseEventArgs e)
    {
        if (VolumeBar.IsMouseCaptured) SetVolumeFromMouse(e);
    }

    private void VolumeBar_Up(object sender, MouseButtonEventArgs e) => VolumeBar.ReleaseMouseCapture();

    private void SetVolumeFromMouse(MouseEventArgs e) =>
        _volume.SetLevel(e.GetPosition(VolumeBar).X / VolumeBar.Width);

    private void Pill_Wheel(object sender, MouseWheelEventArgs e) =>
        _volume.SetLevel(_volume.Level + e.Delta / 120.0 * 0.02);

    private void Mute_Click(object sender, RoutedEventArgs e) => _volume.ToggleMute();
    private void Previous_Click(object sender, RoutedEventArgs e) => _media.Previous();
    private void Play_Click(object sender, RoutedEventArgs e) => _media.Toggle();
    private void Next_Click(object sender, RoutedEventArgs e) => _media.Next();

    private void Pill_MouseEnter(object sender, MouseEventArgs e) { _collapse.Stop(); Retarget(); }

    private void Pill_MouseMove(object sender, MouseEventArgs e)
    {
        var p = e.GetPosition(Pill);
        _backdrop.MoveLight(new Vector2((float)(p.X / Pill.Width), (float)(p.Y / Pill.Height)));
    }

    private void Pill_MouseLeave(object sender, MouseEventArgs e)
    {
        _backdrop.MoveLight(null);
        if (_expanded) _collapse.Start(); else Retarget();
    }

    private void Pill_Click(object sender, MouseButtonEventArgs e)
    {
        if (_notice != null)
        {
            if (_notice.Code != null) { CopyCode(_notice.Code); return; }
            string? target = _notice.Target;
            bool opensShelf = _notice.Kind == NoticeKind.Shelf;
            DismissNotice();
            if (target != null) ShellApp.Open(target);
            if (!opensShelf || _notice != null) return;
        }
        _expanded = !_expanded;
        if (_expanded)
        {
            _media.UpdatePlayers();
            PruneShelf();
        }
        UpdateProgress();
        Retarget();
        if (!_expanded) ShowNextNotice();
    }

}
