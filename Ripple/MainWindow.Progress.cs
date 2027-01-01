using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace Ripple;

/// <summary>The position in the track and the choice of player, shown while the card is open.</summary>
public partial class MainWindow
{
    private readonly DispatcherTimer _progress = new() { Interval = TimeSpan.FromMilliseconds(250) };

    private void UpdatePlayers()
    {
        var players = Playing != null ? _media.Players : [];
        PlayersRow.Visibility = players.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
        PlayersList.ItemsSource = players;
    }

    private void UpdateProgress()
    {
        bool shown = Playing != null && _media.Duration > TimeSpan.Zero; // live streams have no duration
        ProgressRow.Visibility = shown ? Visibility.Visible : Visibility.Collapsed;
        _progress.IsEnabled = shown && _expanded;
        if (!shown || ProgressBar.IsMouseCaptured) return;
        bool canSeek = Playing!.CanSeek;
        ProgressBar.IsHitTestVisible = canSeek;
        ProgressKnob.Visibility = canSeek ? Visibility.Visible : Visibility.Collapsed;
        ShowProgress(_media.Position / _media.Duration);
    }

    private void ShowProgress(double fraction)
    {
        ProgressFill.Width = fraction * ProgressBar.Width;
        ProgressKnob.Margin = new Thickness(ProgressFill.Width - ProgressKnob.Width / 2, 0, 0, 0);
        ElapsedText.Text = Format(fraction * _media.Duration);
        DurationText.Text = Format(_media.Duration);

        static string Format(TimeSpan time) => time.ToString(time.TotalHours >= 1 ? @"h\:mm\:ss" : @"m\:ss");
    }

    private double ProgressAt(MouseEventArgs e) => Math.Clamp(e.GetPosition(ProgressBar).X / ProgressBar.Width, 0, 1);

    private void ProgressBar_Down(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true; // do not let the click collapse the pill
        ProgressBar.CaptureMouse();
        ShowProgress(ProgressAt(e));
    }

    private void ProgressBar_Move(object sender, MouseEventArgs e)
    {
        if (ProgressBar.IsMouseCaptured) ShowProgress(ProgressAt(e));
    }

    // Jumps only on release: players stutter when every step of a drag is sent to them.
    private void ProgressBar_Up(object sender, MouseButtonEventArgs e)
    {
        if (!ProgressBar.IsMouseCaptured) return;
        double fraction = ProgressAt(e);
        ProgressBar.ReleaseMouseCapture();
        _media.Seek(fraction * _media.Duration);
        UpdateProgress();
    }

    private void Player_Click(object sender, RoutedEventArgs e) =>
        _media.Select(((MediaPlayerChoice)((Button)sender).DataContext).Id);

    private void Row_Down(object sender, MouseButtonEventArgs e) => e.Handled = true;
}
