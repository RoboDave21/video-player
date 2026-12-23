using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Luma;
/// <summary>
/// Test-only: Luma.exe --ui-shots &lt;video-folder&gt; &lt;output-dir&gt; saves pictures of every window state at 150 %, without appearing on screen.
/// The window, a video frame, the overlay window and open menus are separate native windows, so they are put together here.
/// </summary>
internal static class UiShots
{
    private const double Dpi = 144;
    private static readonly (string Name, double Width, double Height, double Scale)[] Sizes = [("4k", 2560, 1392, 1), ("hd", 1280, 800, 1), ("min", 0, 0, 1)];
    public static async Task Run(MainWindow window, string folder, string output, string? only)
    {
        output = Path.GetFullPath(output);
        Directory.CreateDirectory(output);
        var log = new List<string>();
        try
        {
            var files = Directory.GetFiles(folder).Where(FolderQueue.IsVideo).Order().ToList();
            var video = files.FirstOrDefault(f => f.EndsWith(".mkv")) ?? files[0];
            foreach (var (file, i) in files.Select((f, i) => (f, i)).Where(p => p.i % 3 != 2)) window.TestPreferences.Positions[file] = new(400000L * (i % 5 + 1), new FileInfo(file).Length, File.GetLastWriteTimeUtc(file).Ticks, DateTime.UtcNow.Ticks - i) { Length = 2700000 };
            window.TestPreferences.Finished[files[2]] = 1;
            BitmapSource? frame = null;
            bool silenced = false;
            foreach (var german in new[] { true, false })
            {
                UiLanguage.Current.Apply(german ? "de" : "en");
                foreach (var (size, width, height, scale) in (german ? Sizes : Sizes[1..2]).Where(s => only is null || (german ? s.Name : "en") == only))
                {




                    window.ApplyScaleForTest(scale);
                    (window.Width, window.Height) = (width == 0 ? window.MinWidth : width, height == 0 ? window.MinHeight : height);
                    window.RefreshTexts();
                    async Task Shot(string name, ContextMenu? menu = null, Button? anchor = null, bool below = false, bool bubble = false)
                    {
                        window.UpdateLayout();
                        await Task.Delay(450);
                        Save(Compose(window, frame, menu, anchor, below, bubble), Path.Combine(output, $"{size}-{(german ? "" : "en-")}{name}.png"));
                    }
                    await window.TestStop();
                    await window.Welcome.Show(window.TestPreferences);
                    await Task.Delay(700); // thumbnails
                    await Shot("01-welcome");
                    if (silenced) await window.OpenVideo(video); else await TestSound.Silence(window, video, Path.Combine(output, "log"));
                    silenced = true;
                    window.TestPlayer.Mute = true;
                    for (int i = 0; i < 60 && !(window.TestPlayer.IsPlaying && window.TestPlayer.Time > 300); i++) await Task.Delay(100);
                    window.TestPlayer.SetPause(true);
                    window.SeekToTime(14000);
                    await Task.Delay(700);
                    if (frame is null)
                    {
                        PlaybackFeatures.SnapshotFolder = output;
                        await window.TakeSnapshot();
                        if (window.LastSnapshot is { } path) { frame = new BitmapImage(); ((BitmapImage)frame).BeginInit(); ((BitmapImage)frame).CacheOption = BitmapCacheOption.OnLoad; ((BitmapImage)frame).UriSource = new(path); ((BitmapImage)frame).EndInit(); File.Delete(path); }
                    }
                    window.ShowStatus(Loc.T("Resumed at ", "Weiter bei ") + "0:14", Loc.T("Start over", "Von vorn"));
                    await Shot("02-playing");
                    window.ShowStatus("");
                    window.StatusToast.Visibility = Visibility.Collapsed;
                    await Shot("03-sort-menu", window.Library.BuildSortMenu(), window.Library.SortButton, true);
                    await Shot("04-more-menu", window.MoreMenu(), window.MoreButton);
                    await Shot("05-video-menu", window.VideoMenu());
                    var offer = new Updater(new ShotUpdates());
                    window.TestUpdates(offer);
                    await offer.Check();
                    window.ShowOsd("\uE995", "85 %", .68);
                    await Shot("06-seek-bubble-osd", bubble: true);
                    foreach (var (panel, tab) in new[] { ("adjust", AdjustTab.Equalizer), ("adjust", AdjustTab.Picture), ("adjust", AdjustTab.Sync), ("shortcuts", default), ("info", default), ("jump", default), ("settings", default) })
                    {
                        window.ShowPanel(panel, tab);
                        await Shot($"10-panel-{panel}{(panel == "adjust" ? "-" + tab : "")}");
                    }
                    await Shot("40-text-menu", window.Library.FilterBox.ContextMenu);
                    foreach (var (name, notice) in new[] { ("41-updating", new NoticeWindow(Loc.T("Installing Luma 2.1.0", "Luma 2.1.0 wird eingespielt"), Loc.T("Luma opens again in a few seconds.", "Luma öffnet sich in ein paar Sekunden wieder."), null)), ("42-error", new NoticeWindow(Loc.T("Luma could not start.", "Luma konnte nicht starten."), "Example.dll", "OK")) })
                    {
                        (notice.WindowStartupLocation, notice.Left, notice.ShowActivated, notice.ShowInTaskbar) = (WindowStartupLocation.Manual, -20000, false, false);
                        notice.Show();
                        await Task.Delay(700);
                        Save(Draw((Visual)VisualTreeHelper.GetChild(notice, 0), new Size(notice.ActualWidth, notice.ActualHeight)), Path.Combine(output, $"{size}-{(german ? "" : "en-")}{name}.png"));
                        notice.Close();
                    }
                    window.ClosePanel();
                    if (german)
                    {
                        window.TestLayoutFullscreen(true);
                        await Shot("20-fullscreen");
                        window.ShowPanel("adjust", AdjustTab.Picture);
                        await Shot("21-fullscreen-panel");
                        window.ToggleSidebar();
                        await Shot("22-fullscreen-sidebar");
                        window.TestLayoutFullscreen(false);
                    }
                    var before = new Size(window.ActualWidth, window.ActualHeight);
                    window.ToggleMini();
                    await Shot("30-mini");
                    window.ToggleMini();
                    if (Math.Abs(window.ActualWidth - before.Width) + Math.Abs(window.ActualHeight - before.Height) > 1) log.Add($"mini did not restore {before} -> {window.ActualWidth}x{window.ActualHeight}");
                }
            }
            log.Add(await TestSound.Restore(window, video, Path.Combine(output, "log")));
            log.Add("DONE");
        }
        catch (Exception ex) { log.Add(ex.ToString()); Environment.ExitCode = 1; }
        File.WriteAllLines(Path.Combine(output, $"log-{only}.txt"), log);
        window.Close();
    }
    private sealed class ShotUpdates : IUpdateService
    {
        public bool Installed => true;
        public Task<string?> CheckAsync() => Task.FromResult<string?>("2.1.0");
        public Task DownloadAsync(Action<int> percent) => Task.CompletedTask;
        public void ApplyAfterExit(bool restart, string[] arguments) { }
    }
    private static RenderTargetBitmap Draw(Visual visual, Size size)
    {
        var bitmap = new RenderTargetBitmap(Math.Max(1, (int)Math.Ceiling(size.Width * Dpi / 96)), Math.Max(1, (int)Math.Ceiling(size.Height * Dpi / 96)), Dpi, Dpi, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        return bitmap;
    }
    private static RenderTargetBitmap Compose(MainWindow window, BitmapSource? frame, ContextMenu? menu, Button? anchor, bool below, bool bubble)
    {
        var size = new Size(window.ActualWidth, window.ActualHeight);
        var scene = new DrawingVisual();
        using (var dc = scene.RenderOpen())
        {
            dc.DrawImage(Draw(window, size), new Rect(size));
            var stage = new Rect(window.Stage.TranslatePoint(new(), window), window.Stage.RenderSize);
            if (window.Video.IsVisible)
            {
                dc.DrawRectangle(Brushes.Black, null, stage);
                if (frame is not null)
                {
                    double fit = Math.Min(stage.Width / frame.PixelWidth, stage.Height / frame.PixelHeight), w = frame.PixelWidth * fit, h = frame.PixelHeight * fit;
                    dc.DrawImage(frame, new Rect(stage.X + (stage.Width - w) / 2, stage.Y + (stage.Height - h) / 2, w, h));
                }
                dc.DrawImage(Draw(window.VideoOverlay, window.VideoOverlay.RenderSize), new Rect(stage.TopLeft, window.VideoOverlay.RenderSize));
            }
            Point At(FrameworkElement element, Point point) => window.VideoOverlay.IsAncestorOf(element) ? element.TranslatePoint(point, window.VideoOverlay) + (Vector)stage.TopLeft : element.TranslatePoint(point, window);
            void Floating(FrameworkElement element, Func<Size, Point> place, double scale)
            {
                element.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                element.Arrange(new Rect(element.DesiredSize));
                element.UpdateLayout();
                var full = new Size(element.DesiredSize.Width * scale, element.DesiredSize.Height * scale);
                var at = place(full);
                at = new(Math.Clamp(at.X, 0, Math.Max(0, size.Width - full.Width)), Math.Clamp(at.Y, 0, Math.Max(0, size.Height - full.Height)));
                dc.DrawRectangle(new ImageBrush(Draw(element, element.DesiredSize)), null, new Rect(at, full));
            }
            if (menu is not null) Floating(menu, s => anchor is null ? new(stage.X + stage.Width * .35, stage.Y + 60) : below ? At(anchor, new(0, anchor.ActualHeight + 4)) : At(anchor, new()) - new Vector(0, s.Height + 6), 1);
            if (bubble)
            {
                (window.BubbleTime.Text, window.BubbleChapter.Text) = ("0:23", "Kapitel 2");
                window.BubbleFrame.Background = frame is null ? null : new ImageBrush(frame);
                Floating((FrameworkElement)window.SeekBubble.Child, s => At(window.Seek, new(window.Seek.X(.58), 0)) - new Vector(s.Width / 2, s.Height + 8), UiScale.Value);
            }
        }
        return Draw(scene, size);
    }
    private static void Save(BitmapSource image, string path)
    {
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(image));
        using var stream = File.Create(path);
        png.Save(stream);
    }
}
