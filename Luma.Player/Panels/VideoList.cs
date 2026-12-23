using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace Luma;
/// <summary>
/// The rows of the folder and of the playlist. A click plays, Ctrl or Shift and a click only select, dragging and a right-click work on the selection.
/// Its keys (Enter, Delete, Alt with the arrows) belong to the selected rows, not to the player, so they are handled here and not by the KeyboardRouter.
/// </summary>
public sealed class VideoList : ListBox
{
    public event Action<VideoRow>? Chosen, ActionClicked;
    /// <summary>Dragging began with these rows. Returns once the mouse is released.</summary>
    public event Action<IReadOnlyList<VideoRow>>? Dragging;
    /// <summary>True: at the mouse, false: at the selected row.</summary>
    public event Action<bool>? MenuRequested;
    public event Action? DeleteRequested;
    public event Action<int>? MoveRequested;
    private VideoRow? _pressed, _playing;
    private Point _pressedAt;
    private IReadOnlyList<VideoRow> _grabbed = [];
    public VideoList()
    {
        SelectionMode = SelectionMode.Extended;
        // Releasing the button alone is no click: the press may have closed a menu or a file dialog above the list.
        PreviewMouseLeftButtonDown += (_, e) =>
        {
            _pressed = RowAt(e.OriginalSource);
            _pressedAt = e.GetPosition(this);
            // The press itself reduces the selection to one row; dragging one of several must still move all of them.
            _grabbed = _pressed is null ? [] : Selected.Contains(_pressed) ? Selected : [_pressed];
        };
        PreviewMouseLeftButtonUp += (_, e) =>
        {
            var pressed = _pressed;
            _pressed = null;
            if (pressed is not null && ReferenceEquals(RowAt(e.OriginalSource), pressed) && (Keyboard.Modifiers & (ModifierKeys.Control | ModifierKeys.Shift)) == 0) Chosen?.Invoke(pressed);
        };
        PreviewMouseMove += (_, e) =>
        {
            if (_pressed is null || e.LeftButton != MouseButtonState.Pressed || (e.GetPosition(this) - _pressedAt).Length < 8 || Dragging is null) return;
            _pressed = null;
            Select(_grabbed);
            ReleaseMouseCapture();
            Dragging(_grabbed);
        };
        MouseLeave += (_, _) => _pressed = null;
        PreviewMouseRightButtonDown += (_, e) => { if (RowAt(e.OriginalSource) is { } row && !SelectedItems.Contains(row)) SelectedItem = row; };
        PreviewMouseRightButtonUp += (_, e) => { e.Handled = true; if (RowAt(e.OriginalSource) is not null) MenuRequested?.Invoke(true); };
        AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler((_, e) => { if ((e.OriginalSource as FrameworkElement)?.DataContext is VideoRow row) { e.Handled = true; ActionClicked?.Invoke(row); } }));
        PreviewKeyDown += (_, e) =>
        {
            if (SelectedItem is not VideoRow row || e.OriginalSource is ButtonBase) return;
            var key = e.Key == Key.System ? e.SystemKey : e.Key;
            switch (key)
            {
                case Key.Enter: Chosen?.Invoke(row); break;
                case Key.Delete when DeleteRequested is not null: DeleteRequested(); break;
                case Key.Up or Key.Down when Keyboard.Modifiers == ModifierKeys.Alt && MoveRequested is not null: MoveRequested(key == Key.Up ? -1 : 1); break;
                case Key.Apps: case Key.F10 when Keyboard.Modifiers == ModifierKeys.Shift: MenuRequested?.Invoke(false); break;
                default: return;
            }
            e.Handled = true;
        };
    }
    internal void TestAction(VideoRow row) => ActionClicked?.Invoke(row);
    private VideoRow? RowAt(object source)
    {
        for (var element = source as DependencyObject; element is not null and not ListBoxItem; element = element is Visual ? VisualTreeHelper.GetParent(element) : LogicalTreeHelper.GetParent(element))
            if (element is ButtonBase) return null;
        return (ItemsControl.ContainerFromElement(this, (DependencyObject)source) as ListBoxItem)?.DataContext as VideoRow;
    }
    public ScrollViewer? Scroller => VisualTreeHelper.GetChildrenCount(this) > 0 ? VisualTreeHelper.GetChild(this, 0) as ScrollViewer : null;
    /// <summary>In the order of the list, whatever the order of the clicks was.</summary>
    public IReadOnlyList<VideoRow> Selected => SelectedItems.Count == 0 ? [] : Items.Cast<VideoRow>().Where(SelectedItems.Contains).ToList();
    public void Select(IEnumerable<VideoRow> rows)
    {
        SelectedItems.Clear();
        foreach (var row in rows) if (Items.Contains(row)) SelectedItems.Add(row);
    }
    /// <summary>The selection follows the playing video, unless the user has just selected something else.</summary>
    public void SetPlaying(VideoRow? row, bool scroll)
    {
        bool follows = SelectedItems.Count == 0 || (SelectedItems.Count == 1 && (ReferenceEquals(SelectedItem, _playing) || ReferenceEquals(SelectedItem, row)));
        _playing = row;
        if (follows) SelectedItem = row;
        if (scroll && row is not null) Dispatcher.BeginInvoke(() => { if (Items.Contains(row)) ScrollIntoView(row); }, System.Windows.Threading.DispatcherPriority.Background);
    }
    /// <summary>Other rows, at the same place in the list.</summary>
    public void Show(System.Collections.IEnumerable rows)
    {
        double offset = Scroller?.VerticalOffset ?? 0;
        ItemsSource = rows;
        Dispatcher.BeginInvoke(() => Scroller?.ScrollToVerticalOffset(offset), System.Windows.Threading.DispatcherPriority.Loaded);
    }
    public void FocusRow(VideoRow row)
    {
        ScrollIntoView(row);
        UpdateLayout();
        (ItemContainerGenerator.ContainerFromItem(row) as ListBoxItem)?.Focus();
    }
    /// <summary>Where something dropped at this point belongs: in front of a row, or behind the last one when it is null; and the height of the gap in this list.</summary>
    public (VideoRow? Before, double Y) GapAt(Point point)
    {
        double end = Padding.Top;
        foreach (VideoRow row in Items)
        {
            if (ItemContainerGenerator.ContainerFromItem(row) is not ListBoxItem { IsVisible: true } item) continue;
            double top = item.TranslatePoint(new(), this).Y;
            if (point.Y < top + item.ActualHeight / 2) return (row, top);
            end = top + item.ActualHeight;
        }
        return (null, end);
    }
    /// <summary>Scrolls while something is dragged near the upper or lower edge.</summary>
    public void ScrollNear(Point point)
    {
        if (Scroller is not { } scroller) return;
        double step = point.Y < 28 ? -12 : point.Y > ActualHeight - 28 ? 12 : 0;
        if (step != 0) scroller.ScrollToVerticalOffset(scroller.VerticalOffset + step);
    }
}
