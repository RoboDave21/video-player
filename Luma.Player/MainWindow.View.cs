using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shell;
using System.Windows.Threading;

namespace Luma;
// Layout states: start screen, window, fullscreen, mini player; scaling; showing and hiding the controls; mouse on the video.
public partial class MainWindow
{
    private bool _keepBounds; // test pictures: fullscreen layout without covering the screen
    private bool _fullscreen, _mini, _sidebarVisible = true, _startList, _fullscreenSidebar, _menuOpen, _controlsHidden, _muted;
    private WindowState _previousState;
    private DateTime _lastMovement = DateTime.UtcNow;
    private Point _lastPointer;
    private Point? _pressed;
    private double _miniAspect = 16d / 9;
    /// <summary>Pixels hold the place: the same WPF position is somewhere else once the mini player is on a monitor with another scaling.</summary>
    private (Rect Pixels, Size Size, WindowState State, bool Topmost) _beforeMini;
    private const double MiniMinWidth = 300;

    // ---- What is visible ----
    private void UpdateLayoutState()
    {
        bool open = _index >= 0;
        Video.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        Welcome.Visibility = open ? Visibility.Collapsed : Visibility.Visible;
        Header.Visibility = _fullscreen || _mini ? Visibility.Collapsed : Visibility.Visible;
        Controls.Visibility = open && !_mini ? Visibility.Visible : Visibility.Collapsed;
        // On the start screen the list is closed until it is asked for; opened there, it stays when a video starts.
        if (open && _startList) (_startList, _sidebarVisible) = (false, true);
        FullscreenChrome.Visibility = _fullscreen ? Visibility.Visible : Visibility.Collapsed;
        MiniChrome.Visibility = _mini ? Visibility.Visible : Visibility.Collapsed;
        UpdateFrame();
        MoveTo(FloatLayer, open ? OverlayFloatHost : StageFloatHost);
        UpdateSidebar();
        UpdatePanelBounds();
        AlignOverlayLater();
    }
    /// <summary>Only a floating window has an edge; maximized, everything reaches the border of the screen.</summary>
    private void UpdateFrame()
    {
        WindowFrame.BorderThickness = new(_fullscreen || _mini || WindowState == WindowState.Maximized ? 0 : 1);
        WindowFrame.CornerRadius = new(WindowFrame.BorderThickness.Top > 0 ? 8 : 0);
        if (!_mini) SetCaption();
    }
    private static void MoveTo(FrameworkElement element, Panel host)
    {
        if (ReferenceEquals(element.Parent, host)) return;
        if (element.Parent is Panel old) old.Children.Remove(element);
        else if (element.Parent is Decorator decorator) decorator.Child = null;
        host.Children.Add(element);
    }

    // ---- Scale and screens ----
    private double AutomaticScale()
    {
        var work = WindowAppearance.WorkArea(this);
        var dpi = VisualTreeHelper.GetDpi(this);
        return Luma.UiScale.Automatic(new Size(work.Width / dpi.DpiScaleX, work.Height / dpi.DpiScaleY));
    }
    internal void ApplyScale() => ApplyScale(Luma.UiScale.Choices.Contains(_preferences.UiScale) && _preferences.UiScale > 0 ? _preferences.UiScale : AutomaticScale());
    private void ApplyScale(double scale)
    {
        Luma.UiScale.Apply(scale);
        if (!_mini) { SetCaption(); SetMinimumSize(); }
        UpdateSidebarWidth();
        UpdatePanelBounds();
        Dispatcher.BeginInvoke(ArrangeBar, DispatcherPriority.Loaded);
    }
    /// <summary>The header moves the window, nothing below it. WindowChrome adds its 6 pixel resize border on top, and the header starts below the frame.</summary>
    private void SetCaption() { if (_normalChrome is { IsFrozen: false }) _normalChrome.CaptionHeight = Header.Height * Luma.UiScale.Value + WindowFrame.BorderThickness.Top - 6; }
    private void SetMinimumSize()
    {
        var area = SystemParameters.WorkArea;
        (MinWidth, MinHeight) = (Math.Min(640 * Luma.UiScale.Value, area.Width), Math.Min(460 * Luma.UiScale.Value, area.Height));
    }
    private nint OverlayHandle => (PresentationSource.FromVisual(VideoOverlay) as HwndSource)?.Handle ?? 0;
    private bool _alignQueued;
    private void AlignOverlayLater()
    {
        if (_alignQueued) return;
        _alignQueued = true;
        Dispatcher.BeginInvoke(() => { _alignQueued = false; AlignOverlay(); }, DispatcherPriority.Loaded);
    }
    /// <summary>VideoView positions its overlay window in WPF units, which is off after a change between monitors with different scaling. Correct it in pixels.</summary>
    private void AlignOverlay()
    {
        if (_closing || WindowState == WindowState.Minimized || !Video.IsVisible) return;
        var handle = OverlayHandle;
        if (handle == 0) return;
        var origin = Video.PointToScreen(new Point());
        var corner = Video.PointToScreen(new Point(Video.ActualWidth, Video.ActualHeight));
        var wanted = new Rect(origin, corner);
        var actual = WindowAppearance.Bounds(handle);
        if (Math.Abs(wanted.X - actual.X) + Math.Abs(wanted.Y - actual.Y) + Math.Abs(wanted.Width - actual.Width) + Math.Abs(wanted.Height - actual.Height) > 1.5) WindowAppearance.Place(handle, wanted);
    }

    // ---- Control bar ----
    private void ControlsSizeChanged(object sender, SizeChangedEventArgs e) { if (e.WidthChanged) ArrangeBar(); }
    /// <summary>Secondary buttons move into the "more" menu, one after another, until both sides fit next to the centred transport buttons.</summary>
    private double _arrangedWidth;
    private bool _hasChapters;
    private DateTime _chaptersSeen;
    private void ArrangeBar()
    {
        if (Controls.ActualWidth <= 0 || !Controls.IsVisible) return;
        _arrangedWidth = Controls.ActualWidth;
        FrameworkElement[] secondary = [MiniButton, AudioButton, SubtitleButton, SpeedButton];
        foreach (var element in secondary.Concat([BackButton, ForwardButton, FrameButton, FrameDivider, Volume, VolumeLabel])) element.Visibility = Visibility.Visible;
        PreviousChapterButton.Visibility = NextChapterButton.Visibility = _hasChapters ? Visibility.Visible : Visibility.Collapsed;
        double inner = Controls.ActualWidth - Controls.Padding.Left - Controls.Padding.Right;
        double Side() => (inner - Wanted(CenterGroup)) / 2 - 8;
        if (Wanted(LeftGroup) > Side()) VolumeLabel.Visibility = Visibility.Collapsed;
        foreach (var element in secondary) { if (Wanted(RightGroup) <= Side()) break; element.Visibility = Visibility.Collapsed; }
        if (Wanted(LeftGroup) > Side()) Volume.Visibility = Visibility.Collapsed;
        if (Wanted(RightGroup) > Side()) PreviousChapterButton.Visibility = NextChapterButton.Visibility = Visibility.Collapsed; // the menu still has them
        if (Wanted(RightGroup) > Side()) BackButton.Visibility = ForwardButton.Visibility = Visibility.Collapsed;
        if (Wanted(RightGroup) > Side()) FrameButton.Visibility = FrameDivider.Visibility = Visibility.Collapsed;
        static double Wanted(StackPanel panel) => panel.Children.OfType<FrameworkElement>().Where(c => c.Visibility == Visibility.Visible)
            .Sum(c => (double.IsNaN(c.Width) ? Measure(c) : c.Width) + c.Margin.Left + c.Margin.Right);
        static double Measure(FrameworkElement c) { if (!c.IsMeasureValid || c.DesiredSize.Width == 0) c.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity)); return Math.Max(32, c.DesiredSize.Width - c.Margin.Left - c.Margin.Right); }
    }
    private void UpdateCaptionButtons()
    {
        MaximizeButton.Content = WindowState == WindowState.Maximized ? "\uE923" : "\uE922";
        Ui.Describe(MaximizeButton, WindowState == WindowState.Maximized ? Loc.T("Restore", "Verkleinern") : Loc.T("Maximize", "Maximieren"));
    }

    // ---- Sidebar ----
    internal void ToggleSidebar()
    {
        if (_mini) return;
        if (_index < 0) { _startList = !_startList; if (_startList && _folder is null) ShowList(true); UpdateSidebar(); }
        else if (_fullscreen) ShowFullscreenSidebar(!_fullscreenSidebar);
        else { _sidebarVisible = !_sidebarVisible; UpdateSidebar(); }
    }
    private void UpdateSidebar()
    {
        bool docked = (_index >= 0 ? _sidebarVisible : _startList) && !_fullscreen && !_mini;
        if (!_fullscreen && !ReferenceEquals(SidebarContent.Parent, Sidebar))
        {
            (FullscreenSidebarHost.Children[0] as Border)!.Child = null;
            FullscreenSidebarHost.Children.Clear();
            Sidebar.Child = SidebarContent;
        }
        Sidebar.Visibility = docked ? Visibility.Visible : Visibility.Collapsed;
        Ui.SetActive(SidebarButton, docked);
        Ui.SetActive(FullscreenListButton, _fullscreen && _fullscreenSidebar);
        SidebarGrip.Visibility = _fullscreen ? Visibility.Collapsed : Visibility.Visible;
        UpdateSidebarWidth();
    }
    private void UpdateSidebarWidth()
    {
        double scale = Luma.UiScale.Value, wanted = double.IsFinite(_preferences.SidebarWidth) ? _preferences.SidebarWidth : 300;
        // The video keeps at least 380 units, whatever was chosen in a larger window.
        Sidebar.Width = Math.Clamp(Math.Min(wanted, ActualWidth / scale - 380), 250, 560);
    }
    private void SidebarGripDrag(object sender, DragDeltaEventArgs e)
    {
        _preferences.SidebarWidth = Math.Clamp(Sidebar.Width - e.HorizontalChange, 250, 560);
        UpdateSidebarWidth();
    }
    private void ShowFullscreenSidebar(bool show)
    {
        if (_fullscreenSidebar == show && FullscreenSidebarHost.Children.Count > 0) return;
        _fullscreenSidebar = show;
        if (FullscreenSidebarHost.Children.Count == 0)
        {
            Sidebar.Child = null;
            var card = new Border { Child = SidebarContent, Width = 320, Background = Ui.Brush("Floating"), BorderBrush = Ui.Brush("StrokeStrong"), BorderThickness = new(1, 0, 0, 0) };
            card.SetResourceReference(LayoutTransformProperty, "UiTransform");
            card.MouseWheel += SwallowWheel; card.MouseLeftButtonDown += SwallowClick; card.MouseRightButtonUp += SwallowClick;
            FullscreenSidebarHost.Children.Add(card);
        }
        if (show) { ClosePanel(); FullscreenSidebarHost.Visibility = Visibility.Visible; }
        Ui.SetActive(FullscreenListButton, show);
        FullscreenListButton.Visibility = show ? Visibility.Hidden : Visibility.Visible;
        var slide = new DoubleAnimation(show ? 0 : 320 * Luma.UiScale.Value, TimeSpan.FromMilliseconds(180)) { EasingFunction = new CubicEase() };
        if (show) slide.From = 320 * Luma.UiScale.Value;
        slide.Completed += (_, _) => { if (!_fullscreenSidebar) FullscreenSidebarHost.Visibility = Visibility.Collapsed; };
        FullscreenSidebarHost.RenderTransform.BeginAnimation(TranslateTransform.XProperty, slide);
        FullscreenControlsHost.Margin = new(24, 0, 24 + (show ? 320 * Luma.UiScale.Value : 0), 22);
        RevealControls();
    }

    // ---- Fullscreen ----
    internal bool ToggleFullscreen()
    {
        if (_index < 0) return false;
        if (_mini) ToggleMini();
        _fullscreen = !_fullscreen;
        if (_fullscreen)
        {
            _previousState = WindowState;
            if (!_keepBounds)
            {
                WindowState = WindowState.Normal;
                WindowChrome.SetWindowChrome(this, null);
                ResizeMode = ResizeMode.NoResize;
                WindowState = WindowState.Maximized;
            }
            MoveTo(Controls, FullscreenControlsHost);
            Controls.MaxWidth = 900;
            Controls.CornerRadius = new(16);
            Controls.BorderThickness = new(1);
            Controls.Background = Ui.Brush("Floating");
            Controls.BorderBrush = Ui.Brush("StrokeStrong");
            Controls.Padding = new(16, 8, 16, 10);
        }
        else
        {
            MoveTo(Controls, DockedControlsHost);
            Controls.MaxWidth = double.PositiveInfinity;
            Controls.CornerRadius = new(0);
            Controls.BorderThickness = new(0, 1, 0, 0);
            Controls.Background = Ui.Brush("Surface");
            Controls.BorderBrush = Ui.Brush("Stroke");
            Controls.Padding = new(14, 6, 14, 8);
            if (!_keepBounds)
            {
                WindowState = WindowState.Normal;
                WindowChrome.SetWindowChrome(this, _normalChrome);
                ResizeMode = ResizeMode.CanResize;
                WindowState = _previousState;
            }
            _fullscreenSidebar = false;
            FullscreenSidebarHost.Visibility = Visibility.Collapsed;
            FullscreenListButton.Visibility = Visibility.Visible;
            FullscreenControlsHost.Margin = new(24, 0, 24, 22);
        }
        FullscreenButton.Content = _fullscreen ? "\uE73F" : "\uE740";
        _appearance.UpdateCorners();
        UpdateLayoutState();
        RefreshButtonTexts();
        SetControlsHidden(false, true);
        RevealControls();
        VideoOverlay.Focus();
        Dispatcher.BeginInvoke(ArrangeBar, DispatcherPriority.Loaded);
        return true;
    }

    // ---- Mini player ----
    internal bool ToggleMini()
    {
        if (_index < 0) return false;
        if (!_mini)
        {
            if (_fullscreen) ToggleFullscreen();
            ClosePanel();
            var (state, size) = (_shownState, _shownState == WindowState.Normal ? new Size(ActualWidth, ActualHeight) : RestoreBounds.Size);
            WindowState = WindowState.Normal;
            _beforeMini = (WindowAppearance.Bounds(this), size, state, Topmost);
            _mini = true;
            _miniAspect = VideoAspect();
            (MinWidth, MinHeight) = (MiniMinWidth, MiniMinWidth / Math.Max(_miniAspect, 1.2));
            if (_normalChrome is not null) _normalChrome.CaptionHeight = 0;
            UpdateLayoutState();
            var work = WindowAppearance.WorkArea(this);
            var dpi = VisualTreeHelper.GetDpi(this);
            double width = Math.Clamp(double.IsFinite(_preferences.MiniWidth) ? _preferences.MiniWidth : 480, MiniMinWidth, work.Width / dpi.DpiScaleX * .6), height = width / _miniAspect;
            if (height > work.Height / dpi.DpiScaleY * .7) { height = work.Height / dpi.DpiScaleY * .7; width = height * _miniAspect; }
            (Width, Height) = (width, height);
            if (!_testing) (Left, Top) = (work.Right / dpi.DpiScaleX - width - 24, work.Bottom / dpi.DpiScaleY - height - 24);
            Topmost = true;
        }
        else
        {
            _preferences.MiniWidth = ActualWidth;
            _mini = false;
            SetMinimumSize();
            var handle = new WindowInteropHelper(this).Handle;
            var place = _testing ? _beforeMini.Pixels : WindowAppearance.KeepVisible(_beforeMini.Pixels);
            // Windows resizes the window when it reaches a monitor with another scaling; the second call corrects that.
            for (int i = 0; i < 2 && WindowAppearance.Bounds(handle) != place; i++) WindowAppearance.Place(handle, place);
            WindowState = _beforeMini.State;
            Topmost = _beforeMini.Topmost;
            SetCaption();
            UpdateLayoutState();
        }
        SetControlsHidden(false, true);
        RevealControls();
        RefreshButtonTexts();
        return true;
    }
    private void FitMiniToVideo()
    {
        double aspect = VideoAspect();
        if (Math.Abs(aspect - _miniAspect) < .01) return;
        _miniAspect = aspect;
        MinHeight = MiniMinWidth / Math.Max(aspect, 1.2);
        double bottom = Top + ActualHeight;
        Height = ActualWidth / aspect;
        Top = bottom - Height;
    }
    private double VideoAspect()
    {
        foreach (var forced in new[] { _features.Crop, _features.AspectRatio })
            if (forced?.Split(':') is { Length: 2 } parts && double.TryParse(parts[0], System.Globalization.CultureInfo.InvariantCulture, out var w) && double.TryParse(parts[1], System.Globalization.CultureInfo.InvariantCulture, out var h) && h > 0) return w / h;
        if (_switching) return _miniAspect;
        using var media = _player.Media;
        foreach (var track in media?.Tracks ?? [])
        {
            if (track.TrackType != LibVLCSharp.Shared.TrackType.Video || track.Data.Video is not { Width: > 0, Height: > 0 } video) continue;
            double ratio = (double)video.Width / video.Height * (video.SarNum > 0 && video.SarDen > 0 ? (double)video.SarNum / video.SarDen : 1);
            return Math.Clamp((int)video.Orientation >= 4 ? 1 / ratio : ratio, .4, 3.5); // orientations from 4 on are rotated by 90 degrees
        }
        return _mini ? _miniAspect : 16d / 9;
    }

    // ---- Showing and hiding controls ----
    private bool PointerBusy => Mouse.LeftButton == MouseButtonState.Pressed || PanelHost.Children.Count > 0 || _fullscreenSidebar;
    private void SetControlsHidden(bool hidden, bool force = false)
    {
        if (_controlsHidden == hidden && !force) return;
        _controlsHidden = hidden;
        var fade = new DoubleAnimation(hidden ? 0 : 1, TimeSpan.FromMilliseconds(hidden ? 180 : 130));
        if (_mini) MiniChrome.BeginAnimation(OpacityProperty, fade);
        else MiniChrome.BeginAnimation(OpacityProperty, null);
        FullscreenChrome.BeginAnimation(OpacityProperty, _fullscreen ? fade : null);
        Controls.BeginAnimation(OpacityProperty, _fullscreen ? fade : null);
        Controls.IsHitTestVisible = FullscreenChrome.IsHitTestVisible = !(_fullscreen && hidden);
        MiniChrome.IsHitTestVisible = !hidden;
        VideoOverlay.Cursor = Video.Cursor = _fullscreen && hidden ? Cursors.None : Cursors.Arrow;
        if (hidden) SeekBubble.IsOpen = false; else if (!_switching && _index >= 0) UpdateBar(_clock.Length, _clock.CanSeek);
    }
    private void RevealControls() { _lastMovement = DateTime.UtcNow; if (_fullscreen || _mini || _controlsHidden) SetControlsHidden(false); }

    // ---- Mouse on the video ----
    private void ControlsMouseMove(object sender, MouseEventArgs e) => _lastMovement = DateTime.UtcNow;
    private void VideoMouseMove(object sender, MouseEventArgs e)
    {
        var point = VideoOverlay.PointToScreen(e.GetPosition(VideoOverlay));
        if (point == _lastPointer) return; // WPF also reports a move when only the elements below a resting pointer change
        _lastPointer = point;
        RevealControls();
        if (_fullscreen) return;
        if (_mini && _pressed is { } start && e.LeftButton == MouseButtonState.Pressed)
        {
            if ((point - start).Length > 4) { _pressed = null; WindowAppearance.DragFrame(this, 2); }
            return;
        }
        int edge = WindowState == WindowState.Normal && ReferenceEquals(e.OriginalSource, VideoOverlay) ? WindowAppearance.EdgeAt(this, point, 7 * VisualTreeHelper.GetDpi(this).DpiScaleX) : 0;
        VideoOverlay.Cursor = edge switch { 10 or 11 => Cursors.SizeWE, 12 or 15 => Cursors.SizeNS, 13 or 17 => Cursors.SizeNWSE, 14 or 16 => Cursors.SizeNESW, _ => Cursors.Arrow };
    }
    private void VideoMouseLeave(object sender, MouseEventArgs e) { if (_mini && !_menuOpen && Mouse.LeftButton == MouseButtonState.Released) SetControlsHidden(true); }
    private void VideoMouseDown(object sender, MouseButtonEventArgs e)
    {
        var point = VideoOverlay.PointToScreen(e.GetPosition(VideoOverlay));
        if (!_fullscreen && WindowState == WindowState.Normal && WindowAppearance.EdgeAt(this, point, 7 * VisualTreeHelper.GetDpi(this).DpiScaleX) is var edge and not 0) { WindowAppearance.DragFrame(this, edge); return; }
        VideoOverlay.Focus();
        if (_fullscreenSidebar) { ShowFullscreenSidebar(false); return; }
        if (e.ClickCount == 2) { _pressed = null; if (_mini) ToggleMini(); else ToggleFullscreen(); }
        else _pressed = point;
    }
    private void VideoMouseUp(object sender, MouseButtonEventArgs e) => _pressed = null;
    private void VolumeWheel(object sender, MouseWheelEventArgs e)
    {
        e.Handled = true;
        ChangeVolume(e.Delta / 120d * 5);
        ShowVolumeOsd();
    }
    private void SwallowWheel(object sender, MouseWheelEventArgs e) => e.Handled = true;
    private void SwallowClick(object sender, MouseButtonEventArgs e) => e.Handled = true;

    // ---- Drag and drop ----
    private void OnDragOver(object sender, DragEventArgs e)
    {
        bool files = e.Data.GetDataPresent(DataFormats.FileDrop);
        e.Effects = files ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
        Welcome.SetDropHighlight(files);
    }
    private void OnDragLeave(object sender, DragEventArgs e) => Welcome.SetDropHighlight(false);
    private async void OnDrop(object sender, DragEventArgs e)
    {
        e.Handled = true;
        Welcome.SetDropHighlight(false);
        if (e.Data.GetData(DataFormats.FileDrop) is string[] { Length: > 0 } paths) await OpenDropped(paths);
    }
    internal async Task OpenDropped(string[] paths)
    {
        var subtitle = paths.FirstOrDefault(p => SubtitleExtensions.Contains(System.IO.Path.GetExtension(p), StringComparer.OrdinalIgnoreCase));
        if (paths.FirstOrDefault(p => p != subtitle) is { } video && !await OpenVideo(video)) return; // the subtitle belongs to that video only
        if (subtitle is not null) await OpenVideo(subtitle);
    }

    private void MinimizeClick(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    private void MaximizeClick(object sender, RoutedEventArgs e) => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    private void CloseClick(object sender, RoutedEventArgs e) => Close();
}
