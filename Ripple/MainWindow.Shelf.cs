using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace Ripple;

/// <summary>A file resting on the shelf. Only its location is kept; the file itself stays where it is.</summary>
public sealed class ShelfItem(string path) : INotifyPropertyChanged
{
    public string Path { get; } = path;
    public string Name { get; } = System.IO.Path.GetFileName(path.TrimEnd('\\')) is { Length: > 0 } name ? name : path;
    public ImageSource? Icon { get; private set; }
    public event PropertyChangedEventHandler? PropertyChanged;

    public async void LoadIcon()
    {
        Icon = await Task.Run(() => ShellApp.GetIcon(Path, 96, preview: true)); // may have to read the file from a slow disk
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Icon)));
    }

    public bool Exists => File.Exists(Path) || Directory.Exists(Path);
}

/// <summary>
/// The shelf: files dropped on the pill wait there until they are dragged out again.
/// The pill opens a little as files come near, and a drop sends out a ripple like a pebble falling into a lake.
/// </summary>
public partial class MainWindow
{
    private static readonly Size DropSize = new(236, 58);

    private readonly ObservableCollection<ShelfItem> _shelf = [];
    private readonly DispatcherTimer _dragWatch = new() { Interval = TimeSpan.FromMilliseconds(100) };
    private readonly DispatcherTimer _dragGone = new() { Interval = TimeSpan.FromMilliseconds(120) };
    private bool _filesNear, _draggingOut, _buttonWasDown, _pressedElsewhere;
    private Point? _pressedAt;

    private void StartShelf()
    {
        ShelfList.ItemsSource = _shelf;
        _shelf.CollectionChanged += (_, _) => UpdateShelf();
        _dragWatch.Tick += (_, _) => WatchForDrag();
        _dragGone.Tick += (_, _) => SetFilesNear(false);
        _dragWatch.Start();
    }

    /// <summary>
    /// The area around the pill only catches the mouse while something is being dragged toward it. At any other time
    /// it would block clicks on the windows below.
    /// </summary>
    private void WatchForDrag()
    {
        const int leftButton = 1, rightButton = 2;
        bool down = Native.IsKeyDown(leftButton) || Native.IsKeyDown(rightButton);
        bool inside = _settings.Shelf && !_hidden && !_draggingOut && Native.GetCursorPos(out var cursor) && IsInDropZone(cursor);
        if (down && !_buttonWasDown) _pressedElsewhere = !inside;
        _buttonWasDown = down;
        bool wanted = _filesNear || (down && _pressedElsewhere && inside);
        DropZone.Visibility = wanted ? Visibility.Visible : Visibility.Collapsed;
    }

    private bool IsInDropZone(Native.ScreenPoint cursor)
    {
        double scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
        double center = SystemParameters.PrimaryScreenWidth * scale / 2;
        return Math.Abs(cursor.X - center) < DropZone.Width / 2 * scale && cursor.Y >= 0 && cursor.Y < DropZone.Height * scale;
    }

    private void Files_DragOver(object sender, DragEventArgs e)
    {
        e.Handled = true;
        e.Effects = DragDropEffects.None;
        if (!_settings.Shelf || _draggingOut || !e.Data.GetDataPresent(DataFormats.FileDrop)) return;
        // Never accept a move: the source would then delete the original.
        e.Effects = e.AllowedEffects.HasFlag(DragDropEffects.Copy) ? DragDropEffects.Copy : e.AllowedEffects & DragDropEffects.Link;
        if (e.Effects == DragDropEffects.None) return;
        _dragGone.Stop();
        SetFilesNear(true);
    }

    // Also raised when moving between elements, so wait a moment for the next DragOver.
    private void Files_DragLeave(object sender, DragEventArgs e) => _dragGone.Start();

    private void Files_Drop(object sender, DragEventArgs e)
    {
        Files_DragOver(sender, e);
        if (e.Effects == DragDropEffects.None) return;
        string[]? paths = null;
        try { paths = e.Data.GetData(DataFormats.FileDrop) as string[]; }
        catch (COMException) { } // the source withdrew the files
        SetFilesNear(false);
        if (paths is { Length: > 0 }) AddToShelf(paths);
    }

    private void SetFilesNear(bool near)
    {
        _dragGone.Stop();
        if (near == _filesNear) return;
        _filesNear = near;
        bool opens = near && !_expanded;
        NoticeView.Visibility = opens ? Visibility.Hidden : Visibility.Visible;
        DropView.BeginAnimation(OpacityProperty, new DoubleAnimation(opens ? 1 : 0, TimeSpan.FromMilliseconds(opens ? 180 : 90)));
        UpdateHalo();
        Retarget();
    }

    private void AddToShelf(string[] paths)
    {
        int added = 0;
        foreach (string path in paths)
        {
            if (_shelf.Any(item => string.Equals(item.Path, path, StringComparison.OrdinalIgnoreCase))) continue;
            var item = new ShelfItem(path);
            _shelf.Add(item);
            item.LoadIcon();
            added++;
        }

        // The pill dips as if something had fallen on it, and the ripple leaves it.
        _height.Push(-260);
        _width.Push(-420);
        if (_settings.Ripples) _backdrop.Drop();
        Retarget();
        if (_expanded) return;
        if (_notice is { Kind: NoticeKind.Shelf }) DismissNotice(); // the new count replaces the old one
        string title = added == 0 ? "已经在里面了" : added == 1 ? _shelf[^1].Name : $"已放入 {added} 个文件";
        ShowNotice(new Notice("", title, added == 1 ? "已放入 · 点开就能拖出来" : "点开就能拖出来", null) { Kind = NoticeKind.Shelf, Glyph = "\uE8B7" });
    }

    private void UpdateShelf()
    {
        int count = _shelf.Count;
        ShelfRow.Visibility = ShelfBadge.Visibility = count > 0 ? Visibility.Visible : Visibility.Collapsed;
        ShelfAll.Visibility = count > 1 ? Visibility.Visible : Visibility.Collapsed;
        ShelfCount.Text = ShelfAllCount.Text = count.ToString();
        Retarget();
    }

    /// <summary>Forgets files that were deleted or moved away.</summary>
    private async void PruneShelf()
    {
        var items = _shelf.ToList();
        if (items.Count == 0) return;
        var gone = await Task.Run(() => items.Where(item => !item.Exists).ToList());
        foreach (var item in gone) _shelf.Remove(item);
    }

    private void ShelfTile_Down(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        _pressedAt = e.GetPosition(this);
    }

    private void ShelfTile_Up(object sender, MouseButtonEventArgs e) => _pressedAt = null;

    private void ShelfTile_Move(object sender, MouseEventArgs e)
    {
        if (_pressedAt is not { } start || e.LeftButton != MouseButtonState.Pressed) { _pressedAt = null; return; }
        var moved = e.GetPosition(this) - start;
        if (Math.Abs(moved.X) < 5 && Math.Abs(moved.Y) < 5) return;
        _pressedAt = null;
        var tile = (FrameworkElement)sender;
        DragOut(tile, tile.DataContext is ShelfItem item ? [item] : [.. _shelf]);
    }

    private async void DragOut(DependencyObject source, List<ShelfItem> items)
    {
        var files = new StringCollection();
        foreach (var item in items) if (item.Exists) files.Add(item.Path);
        if (files.Count > 0)
        {
            var data = new DataObject();
            data.SetFileDropList(files);
            _draggingOut = true;
            DragDropEffects result;
            // Like dragging the original files: the target and the Ctrl and Shift keys decide between copy and move.
            try { result = DragDrop.DoDragDrop(source, data, DragDropEffects.Copy | DragDropEffects.Move | DragDropEffects.Link); }
            finally { _draggingOut = false; }
            if (result != DragDropEffects.None)
                foreach (var item in items) _shelf.Remove(item);
            if (!Pill.IsMouseOver && _expanded) _collapse.Start();
            await Task.Delay(1500); // Explorer reports a move as "nothing happened" and finishes it on its own
        }
        PruneShelf();
    }

    private void ShelfRemove_Click(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is ShelfItem item) _shelf.Remove(item);
        else _shelf.Clear();
    }

    private void Shelf_Wheel(object sender, MouseWheelEventArgs e)
    {
        e.Handled = true; // over the files the wheel scrolls them instead of changing the volume
        ShelfScroller.ScrollToHorizontalOffset(ShelfScroller.HorizontalOffset - e.Delta / 120.0 * 62);
    }
}
