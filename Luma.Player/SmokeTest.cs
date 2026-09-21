using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Input;
using System.Diagnostics;
using System.Security.Cryptography;

namespace Luma;
internal static class SmokeTest
{
    public static async Task Run(MainWindow window, string folder, string reportPath)
    {
        var results = new List<string>();
        void Check(bool condition, string name)
        { if (!condition) throw new Exception(name); results.Add("PASS " + name); }
        async Task WaitFor(Func<bool> condition, string name)
        {
            var end = DateTime.UtcNow.AddSeconds(15);
            while (!condition() && DateTime.UtcNow < end) await Task.Delay(100);
            Check(condition(), name);
        }
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(reportPath))!);
            window.UpdateLayout();
            var image = new RenderTargetBitmap((int)window.ActualWidth, (int)window.ActualHeight, 96, 96, PixelFormats.Pbgra32);
            image.Render(window);
            var png = new PngBitmapEncoder(); png.Frames.Add(BitmapFrame.Create(image));
            using (var stream = File.Create(Path.ChangeExtension(reportPath, ".png"))) png.Save(stream);
            await window.OpenVideo(Path.Combine(folder, "Episode 2.mp4"));
            window.TestPlayer.Mute = true;
            Check(window.Files.Select(f => Path.GetFileName(f.Path)).SequenceEqual(new[] { "Episode 1.mp4", "Episode 2.mp4", "Episode 10.mp4" }), "Natural sorting, video filtering, no subfolder recursion");
            Check(window.CurrentIndex == 1, "Opening the middle file starts that file");
            await WaitFor(() => window.TestPlayer.IsPlaying && window.TestPlayer.Time > 300, "VLC playback advances");
            await WaitFor(() => window.TestAudioResampler?.Contains("\"samplerate\"") == true, "High-quality audio resampler is loaded from the published package");
            await WaitFor(() => window.TestPlayer.Media?.Statistics.DisplayedPictures > 0, "VLC decodes and displays video frames");
            window.TestPlayer.SetPause(true);
            await WaitFor(() => window.TestPlayer.State == LibVLCSharp.Shared.VLCState.Paused, "Pause");
            window.TestPlayer.SetPause(false);
            await WaitFor(() => window.TestPlayer.IsPlaying, "Resume");
            window.FrameButton.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
            await WaitFor(() => window.TestPlayer.State == LibVLCSharp.Shared.VLCState.Paused, "Frame button pauses a running video");
            window.TestPlayer.SetPause(false);
            window.TestPlayer.Position = .5f;
            await WaitFor(() => window.TestPlayer.Position > .4f, "Seek");
            window.BeginScrub();
            window.ScrubTo(.2);
            await Task.Delay(100);
            window.ScrubTo(.6);
            window.EndScrub();
            await WaitFor(() => window.TestPlayer.IsPlaying && Math.Abs(window.TestPlayer.Position - .6f) < .05, "Drag scrubbing commits final position and resumes playback");
            window.TestPlayer.SetPause(true);
            await WaitFor(() => window.TestPlayer.State == LibVLCSharp.Shared.VLCState.Paused, "Pause for precise navigation checks");
            window.BeginScrub();
            window.ScrubTo(.4);
            window.EndScrub();
            await Task.Delay(200);
            Check(window.TestPlayer.State == LibVLCSharp.Shared.VLCState.Paused, "Scrubbing a paused video keeps it paused");
            window.TestPlayer.Time = 20000;
            await WaitFor(() => Math.Abs(window.TestPlayer.Time - 20000) < 200, "Seek to known timestamp");
            var right = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(window), 0, Key.Right) { RoutedEvent = Keyboard.PreviewKeyDownEvent };
            window.Seek.RaiseEvent(right);
            await WaitFor(() => Math.Abs(window.TestPlayer.Time - 30000) < 200, "Right arrow seeks exactly ten seconds with slider focused");
            Check(right.Handled, "Arrow does not also move the slider");
            var left = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(window), 0, Key.Left) { RoutedEvent = Keyboard.PreviewKeyDownEvent };
            window.Seek.RaiseEvent(left);
            await WaitFor(() => Math.Abs(window.TestPlayer.Time - 20000) < 200, "Left arrow seeks exactly ten seconds");
            window.TestPlayer.SetPause(false);
            await Task.Delay(700);
            window.TestPlayer.SetPause(true);
            await Task.Delay(500);
            window.StepFrame();
            await Task.Delay(700);
            Check(window.TestPlayer.State == LibVLCSharp.Shared.VLCState.Paused, "Frame button keeps video paused");
            var firstFrame = Path.ChangeExtension(reportPath, Guid.NewGuid().ToString("N") + ".frame1.png");
            var secondFrame = Path.ChangeExtension(reportPath, Guid.NewGuid().ToString("N") + ".frame2.png");
            Check(window.TestPlayer.TakeSnapshot(0, firstFrame, 320, 180), "Capture first paused frame");
            await WaitFor(() => File.Exists(firstFrame) && new FileInfo(firstFrame).Length > 0, "First frame available");
            window.StepFrame();
            await Task.Delay(700);
            Check(window.TestPlayer.TakeSnapshot(0, secondFrame, 320, 180), "Capture next frame");
            await WaitFor(() => File.Exists(secondFrame) && new FileInfo(secondFrame).Length > 0, "Next frame available");
            Check(!SHA256.HashData(File.ReadAllBytes(firstFrame)).SequenceEqual(SHA256.HashData(File.ReadAllBytes(secondFrame))), "Frame step displays a different video frame");
            window.SetSpeed(1.5f);
            Check(Math.Abs(window.TestPlayer.Rate - 1.5f) < .01f, "Playback speed changes to 1.5x");
            window.Width = 1100;
            window.Height = 700;
            window.Volume.Value = 43;
            window.SavePreferences();
            var saved = Preferences.Load(window.TestSettingsPath);
            Check(saved.Speed == 1.5f && saved.Volume == 43 && saved.WindowWidth == 1100 && saved.WindowHeight == 700, "Preferences persist to disk");
            window.TestPreferences.SidebarVisible = false;
            window.TestPreferences.Maximized = true;
            window.TestPreferences.Save(window.TestSettingsPath);
            var restored = Preferences.Load(window.TestSettingsPath);
            Check(!restored.SidebarVisible && restored.Maximized, "Sidebar and maximized preferences persist");
            Check(saved.ResumeTime(window.Files[1].Path) >= 19000, "Playback position persists to disk");
            window.PlayIndex(2);
            Check(window.CurrentIndex == 2, "Next video");
            window.PlayIndex(3);
            Check(window.CurrentIndex == 2, "Last video does not wrap");
            window.PlayIndex(1);
            await WaitFor(() => window.TestPlayer.IsPlaying && window.TestPlayer.Time >= 19000, "Reopening video restores saved position");
            await WaitFor(() => Math.Abs(window.TestPlayer.Rate - 1.5f) < .01f, "Playback speed survives video change");
            window.RestartButton.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
            await WaitFor(() => window.TestPlayer.Time < 2000, "Start over returns to beginning");
            window.SetSpeed(1);

            string pipeName = "Luma-test-" + Guid.NewGuid().ToString("N");
            using (var primary = new SingleInstance(pipeName))
            {
                Check(primary.IsPrimary, "First instance owns the mutex");
                primary.Listen(args => window.Dispatcher.InvokeAsync(() => window.OpenVideo(args[0])).Task.Unwrap());
                var unicodeFolder = Path.Combine(folder, "Übung & Test");
                Directory.CreateDirectory(unicodeFolder);
                var unicodeVideo = Path.Combine(unicodeFolder, "Größe 2.mp4");
                File.Copy(Path.Combine(folder, "Episode 2.mp4"), unicodeVideo, true);
                var start = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false, CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden };
                start.ArgumentList.Add("--forward-test"); start.ArgumentList.Add(pipeName); start.ArgumentList.Add(unicodeVideo);
                using var secondary = Process.Start(start)!;
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
                await secondary.WaitForExitAsync(timeout.Token);
                Check(secondary.ExitCode == 0 && window.Files.Count == 1 && window.Files[0].Path == unicodeVideo, "Second process forwards a Unicode path to the existing window and exits");
            }
            await window.OpenVideo(Path.Combine(folder, "Episode 1.mp4"));
            window.PlayIndex(0);
            window.PlayIndex(-1);
            Check(window.CurrentIndex == 0, "Previous and first boundary");
            await WaitFor(() => window.TestPlayer.IsPlaying && window.TestPlayer.Length > 0, "Playback after repeated navigation");
            window.WindowState = WindowState.Maximized;
            await Task.Delay(300);
            var work = WindowAppearance.WorkArea(window);
            var bounds = WindowAppearance.Bounds(window);
            Check(bounds.Top >= work.Top && bounds.Left >= work.Left && bounds.Right <= work.Right && bounds.Bottom <= work.Bottom, "Maximized window respects Windows taskbar work area");
            window.WindowState = WindowState.Normal;
            window.TestFullscreen();
            Check(window.WindowStyle == WindowStyle.None, "Enter fullscreen");
            await Task.Delay(400);
            window.UpdateLayout();
            var videoSize = window.Video.RenderSize;
            Check(ReferenceEquals(window.Controls.Parent, window.FullscreenControlsHost), "Fullscreen controls are overlaid on the video");
            window.TestHideControls(true);
            await Task.Delay(250);
            window.UpdateLayout();
            Check(window.Video.RenderSize == videoSize, "Hiding fullscreen controls preserves video dimensions");
            window.TestHideControls(false);
            await Task.Delay(250);
            window.UpdateLayout();
            Check(window.Video.RenderSize == videoSize, "Showing fullscreen controls preserves video dimensions");
            var fullRight = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(window.Seek), 0, Key.Right) { RoutedEvent = Keyboard.PreviewKeyDownEvent };
            window.Seek.RaiseEvent(fullRight);
            Check(fullRight.Handled, "Keyboard shortcuts work in the floating controls");
            window.TestFullscreen();
            Check(window.ResizeMode == ResizeMode.CanResize && ReferenceEquals(window.Controls.Parent, window.DockedControlsHost), "Leave fullscreen and restore docked controls");
            window.RepeatButton.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
            Check(!window.AutoNext.IsEnabled, "Repeat folder explicitly controls automatic playback");
            window.PlayIndex(window.Files.Count - 1, true);
            await WaitFor(() => window.TestPlayer.IsPlaying && window.TestPlayer.Length > 0, "Last video starts for folder repeat");
            window.TestPlayer.Position = .98f;
            await WaitFor(() => window.CurrentIndex == 0, "Folder repeat wraps last video to first");
            window.RepeatButton.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
            int starts = 0;
            EventHandler<EventArgs> onPlaying = (_, _) => Interlocked.Increment(ref starts);
            window.TestPlayer.Playing += onPlaying;
            window.PlayIndex(1, true);
            await WaitFor(() => starts >= 1 && window.TestPlayer.IsPlaying && window.TestPlayer.Length > 0, "Video starts for single-file repeat");
            window.TestPlayer.Position = .98f;
            await WaitFor(() => starts >= 2 && window.CurrentIndex == 1 && window.TestPlayer.Time < 2000, "Single-file repeat restarts the same video");
            window.TestPlayer.Playing -= onPlaying;
            window.SavePreferences();
            Check(Preferences.Load(window.TestSettingsPath).Repeat == RepeatMode.File, "Repeat mode persists");
            window.RepeatButton.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
            Check(window.AutoNext.IsEnabled, "Third repeat click returns to off");
            window.PlayIndex(0, true);
            await WaitFor(() => window.TestPlayer.IsPlaying && window.TestPlayer.Length > 0, "Normal playback restored after repeat tests");
            window.AutoNext.IsChecked = true;
            window.TestPlayer.Position = .98f;
            await WaitFor(() => window.CurrentIndex == 1, "Automatically continue to next video at end");
            await WaitFor(() => window.TestPlayer.IsPlaying && window.TestPlayer.Length > 0, "Next file starts playing");
            window.AutoNext.IsChecked = false;
            window.TestPlayer.Position = .99f;
            await WaitFor(() => window.TestPlayer.State == LibVLCSharp.Shared.VLCState.Ended, "Auto next can be disabled");
            Check(window.CurrentIndex == 1, "Disabled auto next keeps selected video");
            window.SavePreferences();
            Check(Preferences.Load(window.TestSettingsPath).ResumeTime(window.Files[1].Path) == 0, "Completed video has no resume bookmark");
            await window.OpenVideo(Path.Combine(folder, "missing.mp4"));
            Check(window.StatusLabel.Text.Contains("Could not open"), "Missing file produces friendly error");
            results.Add("ALL CHECKS PASSED");
        }
        catch (Exception ex) { results.Add("FAIL " + ex); Environment.ExitCode = 1; }
        finally { File.WriteAllLines(reportPath, results); window.Close(); }
    }
}
