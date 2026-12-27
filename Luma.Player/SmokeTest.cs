using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using LibVLCSharp.Shared;
using MediaPlayer = LibVLCSharp.Shared.MediaPlayer;

namespace Luma;
/// <summary>
/// Integration checks with real playback: Luma.exe --smoke-test &lt;fixture-folder&gt; &lt;report&gt; [group]. The groups are independent, so test.ps1
/// runs them at the same time. Windows stay off screen, except in the "window" group. Keys are real window messages, handled by the KeyboardRouter.
/// </summary>
internal sealed partial class SmokeTest(MainWindow window, string folder, string reportPath)
{
    internal static readonly string[] Groups = ["playback", "library", "repeat", "features", "panels", "window", "keyboard", "formats", "playlist"];
    private readonly List<string> _results = [];
    public static async Task Run(MainWindow window, string folder, string reportPath, string? group)
    {
        var test = new SmokeTest(window, folder, Path.GetFullPath(reportPath));
        Directory.CreateDirectory(Path.GetDirectoryName(test.ReportPath)!);
        foreach (var name in group is null ? Groups : [group])
        {
            try
            {
                window.TestPreferences.Sort = new(SortKey.Name, false); // independent of Explorer windows that happen to be open
                await (name switch
                {
                    "playback" => test.Playback(), "library" => test.Library(), "repeat" => test.Repeat(), "features" => test.Features(),
                    "panels" => test.Panels(), "window" => test.WindowStates(), "keyboard" => test.KeyboardInput(), "formats" => test.Formats(), "playlist" => test.Playlists(), _ => throw new ArgumentException("Unknown group " + name)
                });
                test._results.Add($"GROUP {name} PASSED");
            }
            catch (Exception ex) { test._results.Add($"FAIL [{name}] {ex}"); Environment.ExitCode = 1; break; }
        }
        test._results.Add(await TestSound.Restore(window, Path.Combine(folder, "Episode 1.mp4"), test.ReportPath));
        if (Environment.ExitCode == 0) test._results.Add("ALL CHECKS PASSED");
        File.WriteAllLines(test.ReportPath, test._results);
        window.Close();
    }
    private string ReportPath => reportPath;
    private MediaPlayer Player => window.TestPlayer;

    // ---- Helpers ----
    private void Check(bool condition, string name) { if (!condition) throw new Exception(name); _results.Add("PASS " + name); }
    private async Task WaitFor(Func<bool> condition, string name, double seconds = 15)
    {
        var end = DateTime.UtcNow.AddSeconds(seconds);
        while (!condition() && DateTime.UtcNow < end) await Task.Delay(50);
        Check(condition(), name);
    }
    private bool Playing => !window.IsSwitching && Player.IsPlaying && Player.Length > 0;
    private bool Paused => !window.IsSwitching && Player.State == VLCState.Paused;
    private async Task Open(string name)
    {
        if (!_silenced) { _silenced = true; await TestSound.Silence(window, Path.Combine(folder, name), reportPath); CheckVideoSurface(); return; }
        await window.OpenVideo(Path.Combine(folder, name));
        Player.Mute = true;
        await WaitFor(() => Playing && Player.Time > 300, $"{Path.GetFileName(name)} plays");
    }
    private bool _silenced;
    /// <summary>The first video starts together with the window. If that is too early, VLC opens a window of its own and Luma stays black.</summary>
    private void CheckVideoSurface()
    {
        var foreign = new List<string>();
        EnumWindows((handle, _) =>
        {
            GetWindowThreadProcessId(handle, out int process);
            var name = new System.Text.StringBuilder(200);
            if (process == Environment.ProcessId && IsWindowVisible(handle) && GetWindowText(handle, name, 200) > 0 && name.ToString().StartsWith("VLC (")) foreign.Add(name.ToString());
            return true;
        }, 0);
        Check(Player.Hwnd != 0 && foreign.Count == 0, "The first video appears inside Luma, not in a window of VLC");
    }
    private static void SendKey(UIElement target, Key key) => target.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(target)!, 0, key) { RoutedEvent = Keyboard.PreviewKeyDownEvent });
    private static void SendMouse(UIElement target, RoutedEvent e) => target.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = e });
    private async Task PauseAt(long time)
    {
        if (!Paused) Player.SetPause(true);
        await WaitFor(() => Paused, "Pause");
        Player.Time = time;
        await WaitFor(() => Math.Abs(Player.Time - time) < 200, $"Seek to {time} ms");
    }
    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    private nint MainHandle => new WindowInteropHelper(window).Handle;
    /// <summary>Posts a key to a window exactly as Windows does, so the whole path through the message loop and the router is used.</summary>
    private async Task Press(Key key, ModifierKeys modifiers = ModifierKeys.None, nint target = 0)
    {
        var before = new byte[256];
        GetKeyboardState(before);
        var state = new byte[256];
        if (modifiers.HasFlag(ModifierKeys.Shift)) state[0x10] = 0x80;
        if (modifiers.HasFlag(ModifierKeys.Control)) state[0x11] = 0x80;
        bool alt = modifiers.HasFlag(ModifierKeys.Alt);
        if (alt) state[0x12] = state[0xA4] = 0x80; // a real key sets both; WPF asks for the left one
        SetKeyboardState(state);
        int code = KeyInterop.VirtualKeyFromKey(key);
        PostMessage(target == 0 ? MainHandle : target, alt ? 0x104 : 0x100, code, alt ? 0x20000001 : 1);
        PostMessage(target == 0 ? MainHandle : target, alt ? 0x105 : 0x101, code, unchecked((nint)(alt ? 0xE0000001 : 0xC0000001)));
        await window.Dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        await Task.Delay(30);
        SetKeyboardState(before);
    }
    private void SavePicture(string suffix)
    {
        window.UpdateLayout();
        var image = new RenderTargetBitmap((int)window.ActualWidth, (int)window.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        image.Render(window);
        var png = new PngBitmapEncoder(); png.Frames.Add(BitmapFrame.Create(image));
        using var stream = File.Create(Path.ChangeExtension(reportPath, suffix + ".png"));
        png.Save(stream);
    }

    // ---- Playback, seeking, frame step, speed, volume ----
    private async Task Playback()
    {
        SavePicture("");
        await Open("Episode 2.mp4");
        Check(window.Files.Select(f => Path.GetFileName(f.Path)).SequenceEqual(new[] { "Episode 1.mp4", "Episode 2.mp4", "Episode 10.mp4" }), "Natural sorting, video filtering, no subfolder recursion");
        Check(window.CurrentIndex == 1, "Opening the middle file starts that file");
        await WaitFor(() => window.TestAudioResampler?.Contains("\"samplerate\"") == true, "High-quality audio resampler is loaded from the published package");
        await WaitFor(() => Player.Media?.Statistics.DisplayedPictures > 0, "VLC decodes and displays video frames");
        Player.SetPause(true);
        await WaitFor(() => Paused, "Pause");
        Player.SetPause(false);
        await WaitFor(() => Player.IsPlaying, "Resume");
        await WaitFor(() => window.FrameButton.IsEnabled, "Frame button is available during playback");
        Click(window.FrameButton);
        await WaitFor(() => Paused, "Frame button pauses a running video");
        Player.SetPause(false);
        Player.Position = .5f;
        await WaitFor(() => Player.Position > .4f, "Seek");
        // The first click must do its work although another element has the focus.
        double level = window.Volume.Value;
        foreach (var (bar, name) in new[] { ((LumaSlider)window.Seek, "timeline"), (window.Volume, "volume slider") })
        {
            Keyboard.Focus(window);
            bar.Value = bar.Maximum * .4;
            int reactions = 0;
            void React(object sender, RoutedPropertyChangedEventArgs<double> e) => reactions++;
            void Scrub(double value) => reactions++;
            bar.ValueChanged += React;
            window.Seek.Scrubbed += Scrub;
            bool before = bar.IsKeyboardFocusWithin;
            SendMouse(bar, Mouse.MouseDownEvent);
            int pressed = reactions;
            SendMouse(bar, Mouse.MouseUpEvent);
            bar.ReleaseMouseCapture();
            bar.ValueChanged -= React;
            window.Seek.Scrubbed -= Scrub;
            Check(!before && pressed > 0, $"The first click on the {name} already works");
        }
        window.Volume.Value = level;
        await WaitFor(() => Player.IsPlaying, "The video goes on after the click");
        window.BeginScrub();
        window.ScrubTo(.2);
        await Task.Delay(100);
        window.ScrubTo(.6);
        window.EndScrub();
        await WaitFor(() => Player.IsPlaying && Math.Abs(Player.Position - .6f) < .05, "Drag scrubbing commits final position and resumes playback");
        Player.SetPause(true);
        await WaitFor(() => Paused, "Pause for precise navigation checks");
        window.BeginScrub();
        window.ScrubTo(.4);
        window.EndScrub();
        await Task.Delay(200);
        Check(Paused, "Scrubbing a paused video keeps it paused");
        Player.Time = 20000;
        await WaitFor(() => Math.Abs(Player.Time - 20000) < 200, "Seek to known timestamp");
        await Task.Delay(700); // the timeline ignores the player for a moment after scrubbing
        window.Seek.Focus();
        double slider = window.Seek.Value;
        await Press(Key.Right);
        await WaitFor(() => Math.Abs(Player.Time - 30000) < 200, "Right arrow seeks exactly ten seconds with slider focused");
        await WaitFor(() => Math.Abs(window.Seek.Value - Player.Position) < .01, "Arrow does not also move the slider");
        await Press(Key.Left);
        await WaitFor(() => Math.Abs(Player.Time - 20000) < 200, "Left arrow seeks exactly ten seconds");
        await FrameStep();
        window.SetSpeed(1.5f);
        Check(Math.Abs(Player.Rate - 1.5f) < .01f, "Playback speed changes to 1.5x");
        Check(window.SetSpeed(4) && Math.Abs(Player.Rate - 4) < .01f && (string)window.SpeedButton.Content == "4×", "Playback speed goes up to 4x");
        window.SetSpeed(1.5f);
        window.Volume.Value = 125;
        await WaitFor(() => Player.Volume == 125 && window.VolumeLabel.Text == "125 %", "Volume goes up to 125 %", 3);
        window.ChangeVolume(-200);
        Check(window.Volume.Value == 0, "Volume stops at 0");
        Player.Mute = true;
        window.ChangeVolume(5);
        await WaitFor(() => !Player.Mute, "Turning the volume up ends mute");
        Player.Mute = true;
        // The timer must not move the thumb while the mouse holds it.
        Player.SetPause(false);
        await WaitFor(() => Player.IsPlaying, "Playing again");
        window.BeginScrub(); window.ScrubTo(.3);
        await Task.Delay(600);
        Check(Math.Abs(window.Seek.Value - .3) < .001, "Timeline is not overwritten while dragging");
        window.EndScrub();
        window.TestBubble(.5);
        Check(window.SeekBubble.IsOpen && window.BubbleTime.Text == Ui.Time(Player.Length / 2), "Hovering the timeline shows the time");
        await WaitFor(() => window.BubbleFrame.Background is ImageBrush, "Hovering the timeline shows a picture");
        window.TestBubble(null);
        Check(!window.SeekBubble.IsOpen, "The preview closes with the pointer");
        bool shown = false;
        for (int i = 0; i < 80 && !shown; i++) { window.TestBubble(.1 + i * .01); await Task.Delay(40); shown = window.BubbleFrame.Background is ImageBrush; }
        Check(shown, "Pictures appear while the pointer keeps moving");
        window.TestBubble(null);
        // Quick changes: only the last choice may play.
        window.PlayIndex(0); window.PlayIndex(2); window.PlayIndex(1); window.PlayIndex(2);
        Check(window.CurrentIndex == 2, "Selection follows quick changes at once");
        await WaitFor(() => Playing && Player.Media!.Mrl.Contains("Episode%2010"), "After quick changes the last chosen video plays");
        // The first video of a session must be audible even if Windows remembered "muted".
        window.Volume.Value = 0;
        Player.Mute = true;
        await WaitFor(() => Player.Mute, "Muted", 3);
        window.TestUnmuteOnPlay();
        window.PlayIndex(0);
        await WaitFor(() => Playing && !Player.Mute, "The first playback of a session ends a remembered mute");
        Player.Mute = true;
        await window.TestStop();
        Check(window.CurrentIndex == -1 && window.Welcome.IsVisible && !window.Video.IsVisible && Player.State == VLCState.Stopped, "Stop returns to the start screen");
        await window.OpenVideo(Path.Combine(folder, "missing.mp4"));
        Check(window.StatusLabel.Text.Contains(Loc.T("Could not open", "konnte nicht geöffnet")) && window.StatusToast.IsVisible, "Missing file produces friendly error");
    }
    private async Task FrameStep()
    {
        Player.SetPause(false);
        await Task.Delay(700);
        Player.SetPause(true);
        await Task.Delay(500);
        window.StepFrame();
        await Task.Delay(700);
        Check(Paused, "Frame button keeps video paused");
        var first = Path.ChangeExtension(reportPath, Guid.NewGuid().ToString("N") + ".frame1.png");
        var second = Path.ChangeExtension(reportPath, Guid.NewGuid().ToString("N") + ".frame2.png");
        Check(Player.TakeSnapshot(0, first, 0, 0), "Capture current frame");
        window.StepFrame();
        await Task.Delay(700);
        Check(Player.TakeSnapshot(0, second, 0, 0), "Capture stepped frame");
        await WaitFor(() => File.Exists(first) && File.Exists(second), "Frame images written");
        Check(!SHA256.HashData(File.ReadAllBytes(first)).SequenceEqual(SHA256.HashData(File.ReadAllBytes(second))), "Frame step changes the displayed frame");
        Check(Paused, "Frame step remains paused");
    }

    // ---- Folder list, sorting, bookmarks, settings, second process ----
    private async Task Library()
    {
        await Open("Episode 2.mp4");
        window.SetSpeed(1.5f);
        await PauseAt(20000);
        window.Width = 1100;
        window.Height = 700;
        window.Volume.Value = 43;
        window.SavePreferences();
        var saved = Preferences.Load(window.TestSettingsPath);
        Check(saved.Speed == 1.5f && saved.Volume == 43 && saved.WindowWidth == 1100 && saved.WindowHeight == 700, "Preferences persist to disk");
        var written = File.GetLastWriteTimeUtc(window.TestSettingsPath!);
        await Task.Delay(50);
        window.SavePreferences();
        Check(File.GetLastWriteTimeUtc(window.TestSettingsPath!) == written, "Unchanged settings are not written again");
        window.TestPreferences.SidebarVisible = false;
        window.TestPreferences.Maximized = true;
        window.TestPreferences.Save(window.TestSettingsPath);
        var restored = Preferences.Load(window.TestSettingsPath);
        Check(!restored.SidebarVisible && restored.Maximized, "Sidebar and maximized preferences persist");
        window.TestPreferences.SidebarVisible = true;
        Check(saved.ResumeTime(window.Files[1].Path) >= 19000, "Playback position persists to disk");
        Check(saved.Progress(window.Files[1].Path) is > .3 and < .9, "Watched part is stored with the position");
        var oldSettings = Path.ChangeExtension(reportPath, ".old.json");
        File.WriteAllText(oldSettings, "{\"Volume\":61,\"AutoNext\":false,\"SidebarVisible\":true,\"WindowWidth\":1000,\"WindowHeight\":700,\"Maximized\":false,\"Speed\":1.25,\"Repeat\":2,\"Positions\":{\"C:\\\\a.mp4\":{\"Time\":5000,\"FileSize\":1,\"ModifiedTicks\":2,\"SavedTicks\":3}}}");
        var old = Preferences.Load(oldSettings);
        Check(old is { Volume: 61, AutoNext: false, Speed: 1.25f, Repeat: RepeatMode.File, History: true, Resume: true } && old.Positions["c:\\A.mp4"].Time == 5000 && old.Sort.Key == SortKey.Explorer, "Settings of the previous version still load");

        // A settings file that is locked or damaged must not be lost.
        using (File.Open(oldSettings, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            var release = Task.Run(() => Preferences.Load(oldSettings));
            await Task.Delay(150);
            Check(!release.IsCompleted, "A locked settings file is tried again");
        }
        using (var hold = File.Open(oldSettings, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            var waiting = Task.Run(() => Preferences.Load(oldSettings));
            await Task.Delay(150);
            hold.Dispose();
            Check((await waiting).Volume == 61, "Settings load once a short lock ends");
        }
        Preferences unread;
        using (File.Open(oldSettings, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            unread = Preferences.Load(oldSettings);
            Check(!unread.Save(oldSettings), "Settings that are still locked are not overwritten");
        }
        Check(unread.Save(oldSettings) && Preferences.Load(oldSettings + ".bak").Volume == 61, "Unread settings are kept as a copy before the first save");
        File.WriteAllText(oldSettings, "{\"Volume\":61,\"Posit");
        Check(Preferences.Load(oldSettings).Save(oldSettings) && File.ReadAllText(oldSettings + ".bak").EndsWith("Posit"), "Damaged settings are kept as a copy");

        window.PlayIndex(2);
        Check(window.CurrentIndex == 2, "Next video");
        window.PlayIndex(3);
        Check(window.CurrentIndex == 2, "Last video does not wrap");
        window.PlayIndex(1);
        await WaitFor(() => Playing && Player.Time >= 19000, "Reopening video restores saved position");
        await WaitFor(() => Math.Abs(Player.Rate - 1.5f) < .01f, "Playback speed survives video change");
        await WaitFor(() => window.StatusToast.IsVisible && window.StatusAction.IsVisible, "Resuming offers to start over");
        Click(window.StatusAction);
        await WaitFor(() => Player.Time < 2000, "Start over returns to beginning");
        window.SetSpeed(1);

        await PauseAt(12000);
        var playing = window.Files[window.CurrentIndex].Path;
        window.TestPreferences.Sort = new(SortKey.Name, true);
        await window.RefreshFolder(true);
        Check(window.Files[0].Name == "Episode 10" && window.Files[window.CurrentIndex].Path == playing && window.Library.Rows[window.CurrentIndex].IsPlaying, "Re-sorting keeps the playing video selected");
        Check(Math.Abs(Player.Time - 12000) < 300 && Paused, "Re-sorting does not disturb playback");
        await window.RefreshFolder(true);
        foreach (var (sort, name) in new[] { (SortKey.DateModified, "Episode 10"), (SortKey.Size, "Episode 1") })
        {
            window.TestPreferences.Sort = new(sort, false);
            await window.RefreshFolder(true);
            Check(window.Files.Count == 3 && window.Files[window.CurrentIndex].Path == playing, $"Sorting by {sort} keeps all videos and the selection");
        }
        // Following Explorer without a matching window: the button names the order in use.
        window.TestPreferences.FolderSorts[folder] = new(SortKey.DateCreated, true);
        window.TestPreferences.Sort = new(SortKey.Explorer, false);
        await window.RefreshFolder(true);
        var tip = (string)window.Library.SortButton.ToolTip;
        Check(tip.StartsWith($"{LibraryPanel.KeyName(SortKey.Explorer)}: {LibraryPanel.KeyName(SortKey.DateCreated)}, {Loc.T("descending", "absteigend")}") && tip.Contains('\n'), "The sort button tells which order is really used");
        window.TestPreferences.Sort = new(SortKey.Name, false);
        await window.RefreshFolder(true);
        // A video starts with a click only: press and release on the same row.
        ListBoxItem Row(int i) => (ListBoxItem)window.Library.FileList.ItemContainerGenerator.ContainerFromIndex(i);
        window.UpdateLayout();
        int current = window.CurrentIndex, other = current == 0 ? 1 : 0;
        SendMouse(Row(other), Mouse.PreviewMouseUpEvent);
        Check(window.CurrentIndex == current, "Releasing the mouse over the list without a press starts nothing");
        SendMouse(Row(current), Mouse.PreviewMouseDownEvent);
        SendMouse(Row(other), Mouse.PreviewMouseUpEvent);
        Check(window.CurrentIndex == current, "Press and release on different rows start nothing");
        SendMouse(Row(other), Mouse.PreviewMouseDownEvent);
        SendMouse(Row(other), Mouse.PreviewMouseUpEvent);
        Check(window.CurrentIndex == other, "A click starts the video");
        window.PlayIndex(current);
        await WaitFor(() => Playing, "Back to the previous video");
        await PauseAt(12000);
        // Lengths are read after the video has started.
        var lengths = Path.Combine(folder, "lengths");
        Directory.CreateDirectory(lengths);
        foreach (int i in new[] { 1, 2, 3 }) File.Copy(playing, Path.Combine(lengths, $"{i}.mp4"), true);
        var quick = FolderQueue.Read(Path.Combine(lengths, "2.mp4"), new(SortKey.Duration, true), quick: true);
        Check(quick.Incomplete && quick.Files.All(f => f.Duration is null) && quick.Files.Select(f => f.Name).SequenceEqual(["1", "2", "3"]), "The list is available before the lengths are read");
        window.TestPreferences.Sort = new(SortKey.Duration, true);
        await window.OpenVideo(Path.Combine(lengths, "2.mp4"));
        Check(window.Files.Count == 3 && window.Files[window.CurrentIndex].Name == "2", "Opening does not wait for the lengths");
        await WaitFor(() => window.Files.All(f => f.Duration is not null) && window.Files[window.CurrentIndex].Name == "2", "The list is sorted by length afterwards");
        Check(!FolderQueue.Read(Path.Combine(lengths, "2.mp4"), new(SortKey.Duration, true), quick: true).Incomplete, "Known lengths are used at once");
        window.TestPreferences.Sort = new(SortKey.Name, false);
        await window.OpenVideo(playing);
        await WaitFor(() => Playing, "Back in the first folder");
        await PauseAt(12000);
        var added = Path.Combine(folder, "Episode 3.mp4");
        File.Copy(playing, added, true);
        await WaitFor(() => window.Files.Count == 4 && window.Files[2].Path == added && window.Files[window.CurrentIndex].Path == playing, "A new file appears in the list by itself");
        Check(Paused, "A folder change does not disturb playback");
        File.Delete(added);
        await WaitFor(() => window.Files.Count == 3, "A deleted file leaves the list by itself");
        window.Library.FilterBox.Text = "10";
        window.UpdateLayout();
        Check(window.Library.FilterBox.GetRectFromCharacterIndex(0).X is > 28 and < 36, "Typed text starts beside the search icon");
        Check(window.Library.VisibleCount == 1 && window.Files.Count == 3, "The filter only changes what the list shows");
        window.Library.FilterBox.Text = "zzz";
        Check(window.Library.NoMatch.Visibility == Visibility.Visible, "An empty filter result says so");
        window.Library.FilterBox.Clear();
        Check(window.Library.VisibleCount == 3, "Clearing the filter shows everything again");
        var menu = window.Library.BuildSortMenu();
        Check(menu.Items.OfType<MenuItem>().Count() == 9, "Sort menu offers seven keys and two directions");
        menu.Items.OfType<MenuItem>().Last().RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        await WaitFor(() => window.TestPreferences.Sort == new SortOrder(SortKey.Name, true) && window.Files[0].Name == "Episode 10", "Choosing descending in the menu sorts the list");

        await PauseAt(15000);
        window.SavePreferences();
        await window.TestStop();
        await WaitFor(() => window.Welcome.CardCount > 0 && window.Welcome.RecentPaths[0] == playing, "Start screen offers the last video to continue");
        window.TestPreferences.Resume = false;
        await window.OpenVideo(playing);
        await WaitFor(() => Playing && Player.Time is > 300 and < 8000, "With resume off a video starts at the beginning");
        window.TestPreferences.Resume = true;
        await window.OpenVideo(folder);
        Check(window.Files.Count == 3 && window.CurrentIndex == 0, "Opening a folder starts its first video");
        window.ShowPanel("settings");
        ((SettingsPanel)window.OpenPanel!.Body).History.IsChecked = false;
        await WaitFor(() => Playing && Player.Time > 2500, "Playing with history off");
        window.SavePreferences();
        saved = Preferences.Load(window.TestSettingsPath);
        Check(!saved.History && saved.Positions.Count > 0 && saved.Positions.Values.All(p => p.Hidden) && saved.Positions.ContainsKey(window.CurrentPath!), "With the history off Luma still knows where each video was stopped");
        window.ClosePanel();
        var unseen = window.CurrentPath!;
        await PauseAt(14000);
        window.SavePreferences();
        await window.TestStop();
        await Task.Delay(400);
        Check(window.Welcome.CardCount == 0, "The start screen shows no watched videos then");
        window.TestPreferences.History = true;
        await window.Welcome.Show(window.TestPreferences);
        Check(window.Welcome.CardCount == 0, "Switching the history on again does not bring the old ones back");
        await window.OpenVideo(unseen);
        await WaitFor(() => Playing && Player.Time > 12500, "The video goes on where it was stopped");
        window.SavePreferences();
        Check(!window.TestPreferences.Positions[unseen].Hidden, "Watched with the history on, a video appears again");
        window.ShowPanel("settings");
        Click(((SettingsPanel)window.OpenPanel!.Body).Forget);
        Check(window.TestPreferences.Positions.Count == 0 && window.TestPreferences.Finished.Count == 0, "All positions can be deleted");
        window.ClosePanel();

        string pipeName = "Luma-test-" + Guid.NewGuid().ToString("N");
        using (var primary = new SingleInstance(pipeName))
        {
            Check(primary.IsPrimary, "First instance owns the mutex");
            bool refuse = true;
            primary.Listen(args => { if (refuse) return false; window.Dispatcher.BeginInvoke(() => window.Receive(args)); return true; });
            bool refused = false;
            try { await SingleInstance.Forward(pipeName, []); } catch (IOException) { refused = true; }
            Check(refused, "A player that is closing refuses videos, so that a new one opens them");
            refuse = false;
            var unicodeFolder = Path.Combine(folder, "Übung & Test");
            Directory.CreateDirectory(unicodeFolder);
            var unicodeVideo = Path.Combine(unicodeFolder, "Größe 2.mp4");
            File.Copy(Path.Combine(folder, "Episode 2.mp4"), unicodeVideo, true);
            var start = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false, CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden };
            start.ArgumentList.Add("--forward-test"); start.ArgumentList.Add(pipeName); start.ArgumentList.Add(unicodeVideo);
            using var secondary = Process.Start(start)!;
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            await secondary.WaitForExitAsync(timeout.Token);
            Check(secondary.ExitCode == 0, "Second process hands over its video and exits");
            await WaitFor(() => window.Files.Count == 1 && window.Files[0].Path == unicodeVideo, "The existing window opens the forwarded Unicode path");
            // The answer must not wait for the window.
            var busy = Stopwatch.StartNew();
            var forward = Task.Run(async () => { await Task.Delay(100); await SingleInstance.Forward(pipeName, []); return busy.ElapsedMilliseconds; });
            Thread.Sleep(1500);
            Check(await forward < 1400, "The second process is answered while the window is busy");
            Check(!await Task.Run(() => { using var probe = new SingleInstance(pipeName); return probe.IsPrimary; }), "Another start finds the running player");
            primary.Dispose();
            Check(await Task.Run(() => { using var probe = new SingleInstance(pipeName); return probe.IsPrimary; }), "Once released, a new player can start");
        }
        bool left = false;
        window.Leaving += () => left = !window.IsVisible ? false : File.Exists(window.TestSettingsPath) && window.IsLeaving;
        window.Closed += (_, _) => { if (!left) { File.AppendAllText(reportPath, "\nFAIL The instance is not released right after saving"); Environment.ExitCode = 1; } };
        window.TestPreferences.Sort = new(SortKey.Name, false);
        await window.OpenVideo(Path.Combine(folder, "Episode 1.mp4"));
        window.PlayIndex(0);
        window.PlayIndex(-1);
        Check(window.CurrentIndex == 0, "Previous and first boundary");
        await WaitFor(() => Playing, "Playback after repeated navigation");
    }

    // ---- Repeat, auto next, end of video ----
    private async Task Repeat()
    {
        await Open("Episode 1.mp4");
        Click(window.RepeatButton);
        Check(!window.AutoNext.IsEnabled, "Repeat folder explicitly controls automatic playback");
        window.PlayIndex(window.Files.Count - 1, true);
        await WaitFor(() => Playing, "Last video starts for folder repeat");
        Player.Position = .98f;
        await WaitFor(() => window.CurrentIndex == 0, "Folder repeat wraps last video to first");
        Click(window.RepeatButton);
        int starts = 0;
        EventHandler<EventArgs> onPlaying = (_, _) => Interlocked.Increment(ref starts);
        Player.Playing += onPlaying;
        window.PlayIndex(1, true);
        await WaitFor(() => starts >= 1 && Playing, "Video starts for single-file repeat");
        await WaitFor(() => Player.IsSeekable, "Video can seek");
        starts = 0;
        Player.Position = .98f;
        await WaitFor(() => starts >= 1 && !window.IsSwitching && window.CurrentIndex == 1 && Player.Time < 2000, "Single-file repeat restarts the same video");
        Player.Playing -= onPlaying;
        window.SavePreferences();
        Check(Preferences.Load(window.TestSettingsPath).Repeat == RepeatMode.File, "Repeat mode persists");
        Click(window.RepeatButton);
        Check(window.AutoNext.IsEnabled, "Third repeat click returns to off");
        window.PlayIndex(0, true);
        await WaitFor(() => Playing, "Normal playback restored after repeat tests");
        window.AutoNext.IsChecked = true;
        Player.Position = .98f;
        await WaitFor(() => window.CurrentIndex == 1, "Automatically continue to next video at end");
        await WaitFor(() => Playing, "Next file starts playing");
        Check(window.TestPreferences.Progress(window.Files[0].Path) == 1 && window.Library.Rows[0].IsFinished, "A finished video is marked as watched");
        window.TestSleep.AtEndOfVideo = true;
        Player.Position = .98f;
        await WaitFor(() => Player.State == VLCState.Ended, "Sleep timer stops after the current video");
        await Task.Delay(400);
        Check(window.CurrentIndex == 1 && !window.TestSleep.AtEndOfVideo, "Sleep timer prevents the next video once");
        window.AutoNext.IsChecked = false;
        window.PlayIndex(1, true);
        await WaitFor(() => Playing, "Video plays again");
        Player.Position = .99f;
        await WaitFor(() => Player.State == VLCState.Ended, "Auto next can be disabled");
        await Task.Delay(300);
        Check(window.CurrentIndex == 1, "Disabled auto next keeps selected video");
        window.SavePreferences();
        Check(Preferences.Load(window.TestSettingsPath).ResumeTime(window.Files[1].Path) == 0, "Completed video has no resume bookmark");
        window.TogglePlay();
        await WaitFor(() => Playing && Player.Time < 5000, "Play restarts a finished video");
        window.TestSleep.Start(TimeSpan.FromMilliseconds(700));
        await WaitFor(() => Paused, "Sleep timer pauses playback");
        await PauseAt(5000);
        Player.SetPause(false);
        await WaitFor(() => Player.IsPlaying, "Playing before the jump to the end");
        window.SeekToTime(long.MaxValue);
        await WaitFor(() => window.TestPreferences.Progress(window.Files[1].Path) == 1 && !window.Interrupted, "Jumping to the very end counts as watched");
        await Interruption();
    }
    /// <summary>A file cut off in the middle ends like one on a drive that disappears: LibVLC only reports the end.</summary>
    private async Task Interruption()
    {
        var source = Path.Combine(folder, "features", "features.mkv");
        if (!File.Exists(source)) { _results.Add("SKIP interrupted playback: no features.mkv in the fixtures"); return; }
        var cut = Path.Combine(Path.GetDirectoryName(reportPath)!, "interrupted");
        Directory.CreateDirectory(cut);
        var bytes = File.ReadAllBytes(source);
        File.WriteAllBytes(Path.Combine(cut, "1.mkv"), bytes[..(bytes.Length * 2 / 5)]);
        File.Copy(source, Path.Combine(cut, "2.mkv"), true);
        window.AutoNext.IsChecked = true;
        await window.OpenVideo(Path.Combine(cut, "1.mkv"));
        await WaitFor(() => Playing, "Interrupted video starts");
        window.SetSpeed(4);
        await WaitFor(() => window.Interrupted, "An end long before the length is recognised as an interruption", 20);
        window.SetSpeed(1);
        await Task.Delay(400);
        var path = window.Files[0].Path;
        long at = window.TestPreferences.Positions.GetValueOrDefault(path)?.Time ?? 0;
        _results.Add($"INFO interrupted at {at} ms of {window.TestPreferences.Positions.GetValueOrDefault(path)?.Length}");
        Check(window.CurrentIndex == 0 && at > 5000 && !window.TestPreferences.Finished.ContainsKey(path), "An interruption keeps the bookmark and does not go to the next video");
        window.SavePreferences();
        Check(Preferences.Load(window.TestSettingsPath).Positions[path].Time == at, "Saving later does not lose that bookmark");
        Check(window.StatusToast.IsVisible && window.StatusAction.IsVisible && Math.Abs(window.Seek.Value - at / 40000d) < .1, "An interruption is explained and the timeline stays where it was");
        Click(window.StatusAction);
        Check(window.IsSwitching && !window.Interrupted && window.CurrentIndex == 0, "Trying again opens the same video");
        await window.TestStop();
    }

    // ---- Tracks, chapters, loop, picture, snapshot ----
    private async Task Features()
    {
        var special = Path.Combine(folder, "features", "features.mkv");
        if (!File.Exists(special)) { _results.Add("SKIP tracks and chapters: no features.mkv in the fixtures"); await Open("Episode 1.mp4"); }
        else
        {
            await Open(special);
            await WaitFor(() => window.TestFeatures.Chapters.Count == 3 && window.Seek.MarkCount == 2, "Chapters split the timeline");
            await WaitFor(() => window.PreviousChapterButton.IsVisible && window.NextChapterButton.IsVisible, "A video with chapters shows the chapter buttons");
            var second = window.TestFeatures.Chapters[1]; // VLC reports no chapters for a moment while it updates them
            await PauseAt(1000);
            window.Execute(PlayerCommand.NextChapter);
            await WaitFor(() => Math.Abs(Player.Time - second.StartMs) < 400, "Next chapter");
            Check(window.OsdText.Text == second.Name, "The chapter name is displayed");
            await WaitFor(() => window.NextChapterButton.IsEnabled, "There is a chapter after the second one");
            Click(window.NextChapterButton);
            await WaitFor(() => Player.Time > second.StartMs + 2000 && !window.NextChapterButton.IsEnabled, "The button goes to the last chapter and is off there");
            Click(window.PreviousChapterButton);
            await WaitFor(() => Math.Abs(Player.Time - second.StartMs) < 400, "The other one goes back");
            await window.OpenVideo(Path.Combine(folder, "Episode 1.mp4"));
            Player.Mute = true;
            await WaitFor(() => Playing && !window.PreviousChapterButton.IsVisible && !window.NextChapterButton.IsVisible, "A video without chapters does not show them");
            await window.OpenVideo(special);
            Player.Mute = true;
            await WaitFor(() => Playing && window.TestFeatures.Chapters.Count == 3, "Back in the video with chapters");
            Player.SetPause(false);
            await WaitFor(() => Playing, "Playing");
            int track = Player.AudioTrack;
            window.Execute(PlayerCommand.CycleAudioTrack);
            await WaitFor(() => Player.AudioTrack != track && Player.AudioTrack >= 0, "Next audio track");
            int before = Player.Spu;
            window.Execute(PlayerCommand.CycleSubtitle);
            await WaitFor(() => Player.Spu != before, "Subtitles can be switched");
            Check(window.MoreMenu().Items.OfType<MenuItem>().Any(i => i.Items.Count == 3 && i.IsEnabled), "Menu lists the chapters");
        }
        int subtitles = Player.SpuCount;
        var external = Path.ChangeExtension(reportPath, ".srt");
        File.WriteAllText(external, "1\n00:00:00,000 --> 00:00:30,000\nTest\n");
        await window.OpenDropped([external]);
        await WaitFor(() => Player.SpuCount > subtitles, "Dropping a subtitle file adds it to the video");
        await PauseAt(10000);
        window.CycleLoop();
        Check(window.TestFeatures.LoopA is not null && window.Seek.Loop.A is not null, "Loop start is marked on the timeline");
        await PauseAt(12000);
        window.CycleLoop();
        Check(window.TestFeatures.LoopB is not null && window.Seek.Loop.B > window.Seek.Loop.A, "Loop range is marked on the timeline");
        Player.SetPause(false);
        await Task.Delay(3500);
        Check(Player.Time is > 9500 and < 12600, "Playback stays inside the loop");
        window.CycleLoop();
        Check(window.TestFeatures.LoopA is null && window.Seek.Loop.A is null, "Loop is removed again");
        // While videos are switched the old file may still be closing: nothing may call into the player then.
        await window.OpenVideo(Path.Combine(folder, "Episode 1.mp4"));
        await WaitFor(() => Playing, "Playing before switching");
        window.ShowPanel("info");
        window.PlayIndex(1);
        Check(window.IsSwitching && ((MediaInfoPanel)window.OpenPanel!.Body).Children.OfType<Grid>().Count() == 2, "Media information shows only the new names while switching");
        window.TestFeatures.AspectRatio = "4:3";
        window.TestFeatures.Zoom = 1;
        window.TestFeatures.AudioDelayMs = 100;
        window.TestFeatures.Deinterlace = true;
        window.TestFeatures.Equalizer = PlaybackFeatures.EqualizerPresets[2].Settings with { Enabled = true };
        window.Execute(PlayerCommand.CycleAspectRatio);
        Check(window.TestFeatures.AspectRatio == "4:3" && Player.AspectRatio != "4:3" && Player.Scale == 0, "Settings made while switching are only stored");
        await window.OpenDropped([external]);
        window.PlayIndex(2);
        window.TestFeatures.Crop = "4:3";
        await WaitFor(() => Playing && Player.CropGeometry == "4:3" && Player.AspectRatio is null or "" && Player.Scale == 0, "The next video starts with its own format");
        await WaitFor(() => ((MediaInfoPanel)window.OpenPanel!.Body).Children.OfType<Grid>().Count() > 5, "Media information follows the video");
        await Task.Delay(400);
        Check(Player.SpuCount <= 0, "A subtitle waiting for one video is not added to the next");
        Check(!window.TestFeatures.MediaInfo().Any(r => r.Label == Loc.T("Size", "Größe")) && window.TestFeatures.MediaInfo(3L << 30).Any(r => r.Value == "3 GB"), "The file size is passed in and never read by the window");
        window.TestFeatures.Deinterlace = false;
        window.TestFeatures.Crop = null;
        window.ShowPanel("adjust", AdjustTab.Sync);
        var sync = window.OpenPanel!.Body;
        window.TestFeatures.AudioDelayMs = 300;
        ((AdjustPanel)sync).Reload();
        static LumaSlider? Slider(DependencyObject o) => o as LumaSlider ?? Enumerable.Range(0, VisualTreeHelper.GetChildrenCount(o)).Select(i => Slider(VisualTreeHelper.GetChild(o, i))).FirstOrDefault(s => s is not null);
        window.UpdateLayout();
        Check(Slider(sync)?.Value == 300, "The panel shows the delay of this video");
        window.PlayIndex(0);
        window.UpdateLayout();
        Check(Slider(sync)?.Value == 0, "An open panel shows the values of the new video");
        await WaitFor(() => Playing, "Playing after switching");
        window.ShowPanel("jump");
        window.PlayIndex(1);
        Check(window.OpenPanel is null, "Jump to time closes when another video starts");
        await WaitFor(() => Playing && Player.VoutCount > 0 && Player.Time > 500, "Playing for the snapshot");
        PlaybackFeatures.SnapshotFolder = Path.Combine(Path.GetDirectoryName(reportPath)!, "snapshots");
        await window.TakeSnapshot();
        Check(window.LastSnapshot is { } path && File.Exists(path) && window.StatusAction.IsVisible, "Snapshot is saved and can be shown in its folder");
        window.Execute(PlayerCommand.CycleAspectRatio);
        Check(Player.AspectRatio == "16:9" && window.Osd.Opacity >= 0 && window.OsdText.Text.Contains("16:9"), "Aspect ratio cycles");
        window.Execute(PlayerCommand.CycleCrop);
        Check(!string.IsNullOrEmpty(Player.CropGeometry), "Crop cycles");
        window.Execute(PlayerCommand.AudioDelayUp);
        Check(window.TestFeatures.AudioDelayMs == 50 && Player.AudioDelay == 50000, "Audio delay by command");
        window.Execute(PlayerCommand.SubtitleDelayDown);
        Check(window.TestFeatures.SubtitleDelayMs == -50, "Subtitle delay by command");
        Check(window.MoreMenu().Items.Count > 10 && window.VideoMenu().Items.Count > 10, "Menus can be built during playback");
        window.TestFeatures.Equalizer = PlaybackFeatures.EqualizerPresets[3].Settings with { Enabled = true };
        window.SavePreferences();
        Check(Preferences.Load(window.TestSettingsPath).Equalizer == window.TestFeatures.Equalizer, "Equalizer persists");
    }

    private async Task TextMenu()
    {
        var box = window.Library.FilterBox;
        box.Text = "Episode";
        box.Select(0, 0);
        var menu = box.ContextMenu!;
        menu.PlacementTarget = box;
        // WPF asks again which commands are possible after real input, for example the click that opens the menu. There is none here.
        bool Open() { if (!menu.IsOpen) menu.IsOpen = true; CommandManager.InvalidateRequerySuggested(); return true; }
        Open();
        var items = menu.Items.OfType<MenuItem>().ToList();
        await WaitFor(() => Open() && items.Last().IsEnabled && !items[1].IsEnabled, "Text fields have Luma's own menu, with nothing to copy yet");
        ((System.Windows.Input.RoutedCommand)items.Last().Command).Execute(null, items.Last().CommandTarget);
        menu.IsOpen = false;
        await WaitFor(() => Open() && box.SelectedText == "Episode" && items[0].IsEnabled && items[1].IsEnabled, "Its commands reach the text field");
        menu.IsOpen = false;
        box.Text = "";
    }
    // ---- Skipping in every format ----
    private async Task Formats()
    {
        await Open("Episode 1.mp4");
        var files = await FormatFixtures.Create(Path.Combine(folder, "Episode 1.mp4"), Path.Combine(Path.GetDirectoryName(ReportPath)!, "formats"));
        window.TestPreferences.Resume = false;
        var problems = new List<string>();
        foreach (var file in files.Prepend(Path.Combine(folder, "Episode 1.mp4")))
        {
            string name = Path.GetFileName(file);
            bool half = name.Contains("half");
            await window.OpenVideo(file);
            Player.Mute = true;
            await WaitFor(() => !window.IsSwitching && Player.IsPlaying && Player.IsSeekable && Player.Time is > 1500 and < 9000, $"{name} plays");
            var clock = window.TestClock;
            async Task Expect(string what, long target, long tolerance)
            {
                var end = DateTime.UtcNow.AddSeconds(4);
                long near = long.MaxValue;
                while (DateTime.UtcNow < end && near > tolerance) { await Task.Delay(60); near = Math.Min(near, Math.Abs(clock.Time - target)); }
                // It must also go on from there.
                long at = clock.Time;
                await WaitFor(() => clock.Time > at && clock.Time < at + 4000, $"{name}: goes on after {what}");
                if (near <= tolerance) _results.Add($"PASS {name}: {what}"); else problems.Add($"{name}: {what} wanted {target} missed by {near}, length {clock.Length} (VLC {Player.Length})");
            }
            long from = clock.Time;
            await Press(Key.Right);
            await Expect("Right skips 10 seconds", from + 10000, 3000);
            from = clock.Time;
            await Press(Key.Right, ModifierKeys.Shift);
            await Expect("Shift+Right skips 3 seconds", from + 3000, 1800);
            from = clock.Time;
            if (half) { window.SeekToTime(from = 14000); await Task.Delay(700); from = clock.Time; }
            await Press(Key.Left);
            await Expect("Left goes back 10 seconds", from - 10000, 3000);
            bool guess = name.StartsWith("no length");
            bool cut = name.Contains("cut");
            if (!guess) Check(half ? clock.Length is > 15000 and < 30000 : Math.Abs(clock.Length - (cut ? 34000 : 40000)) < 4000, $"{name}: length is right ({clock.Length} ms)");
            await Press(Key.D5);
            if (guess) await WaitFor(() => Math.Abs(Player.Position - .5) < .08, $"{name}: 5 jumps to the middle"); else await Expect("5 jumps to the middle", clock.Length / 2, 3500);
            window.BeginScrub(); window.ScrubTo(.25); window.EndScrub();
            if (guess) await WaitFor(() => Math.Abs(Player.Position - .25) < .08, $"{name}: Dragging the timeline"); else await Expect("Dragging the timeline", clock.Length / 4, 3500);
            Check(guess || Math.Abs(window.Seek.Value - (double)clock.Time / clock.Length) < .12, $"{name}: the timeline shows the place");
            if (!cut) continue;
            Check(window.StatusLabel.Text.Contains(Ui.Time(clock.Length)), "An incomplete file is explained");
            window.SeekToTime(long.MaxValue);
            await WaitFor(() => window.TestEnded || !window.IsSwitching && !string.Equals(window.Files[window.CurrentIndex].Path, file, StringComparison.OrdinalIgnoreCase), "An incomplete file ends properly");
            Check(!window.Interrupted, "Its end is not mistaken for a lost drive");
        }
        Check(problems.Count == 0, "Skipping works in every format" + string.Concat(problems.Select(p => "\n  " + p)));
    }

    // ---- Updates ----
    private sealed class FakeUpdates : IUpdateService
    {
        public string? Newest; public bool Offline; public TaskCompletionSource Loaded = new(); public Action<int>? Percent; public int Applied;
        public bool Installed => true;
        public Task<string?> CheckAsync() => Offline ? Task.FromException<string?>(new System.Net.Http.HttpRequestException()) : Task.FromResult(Newest);
        public Task DownloadAsync(Action<int> percent) { Percent = percent; return Loaded.Task; }
        public void ApplyAfterExit(bool restart, string[] arguments) => Applied++;
    }
    private async Task Updates()
    {
        Check(Version.TryParse(UpdateService.Version, out _) && UpdateService.Official, "The build knows its version and looks for updates at GitHub");
        var fake = new FakeUpdates { Offline = true };
        var updater = new Updater(fake);
        window.TestUpdates(updater);
        window.ShowPanel("settings");
        SettingsPanel Panel() => (SettingsPanel)window.OpenPanel!.Body;
        Check(!window.UpdateButton.IsVisible && Panel().UpdateText.Text.Contains(UpdateService.Version), "The settings show the version");
        Click(Panel().UpdateAction);
        await WaitFor(() => updater.State == UpdateState.Failed && !window.UpdateButton.IsVisible, "Without internet nothing happens in the title bar");
        fake.Offline = false;
        await updater.Check();
        Check(updater.State == UpdateState.Latest && !window.UpdateButton.IsVisible, "The latest version offers nothing");
        fake.Newest = "9.9.9";
        await updater.Check();
        await WaitFor(() => window.UpdateButton.IsVisible && Panel().UpdateText.Text.Contains("9.9.9"), "A new version is offered in the title bar and the settings");
        updater.ApplyAfterExit(false);
        Check(fake.Applied == 0, "Nothing is installed without a download");
        Click(window.UpdateButton);
        await WaitFor(() => updater.State == UpdateState.Downloading && fake.Percent is not null && !window.UpdateButton.IsEnabled, "The download starts with a click");
        fake.Percent!(40);
        await WaitFor(() => (string)window.UpdateButton.Content == "40 %", "The progress is shown");
        if (!Player.IsPlaying) window.TogglePlay();
        await WaitFor(() => Player.IsPlaying, "A video plays during the download");
        fake.Loaded.SetResult();
        await WaitFor(() => updater.State == UpdateState.Ready && window.StatusAction.IsVisible, "A finished download only offers the restart while a video plays");
        Check(window.IsVisible && fake.Applied == 0, "The video is not interrupted");
        window.TestUpdates(new Updater(new NoUpdates()));
        window.ShowPanel("settings");
        Check(!window.UpdateButton.IsVisible && !Panel().UpdateAction.IsVisible, "A copy that was not installed does not offer updates");
        string name = @"Software\LumaTest-" + Guid.NewGuid().ToString("N");
        using (var root = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(name))
        {
            AppRegistration.Register(root, @"C:\Test folder\Luma.exe");
            string? Value(string path, string? value = null) { using var key = root.OpenSubKey(path); return key?.GetValue(value) as string; }
            Check(Value(@"Software\Classes\Luma.Video\shell\open\command") == "\"C:\\Test folder\\Luma.exe\" \"%1\"" && Value(@"Software\LumaPlayer\Capabilities\FileAssociations", ".mkv") == "Luma.Video" && Value(@"Software\RegisteredApplications", "Luma") is not null, "Windows learns which videos Luma can open");
            Check(Value(@"Software\Classes\Luma.Playlist\shell\open\command") is not null && Value(@"Software\Classes\.m3u8\OpenWithProgids", "Luma.Playlist") is not null && Value(@"Software\LumaPlayer\Capabilities\FileAssociations", ".m3u8") is null, "Playlists are only offered under Open with");
            AppRegistration.Unregister(root);
            Check(root.OpenSubKey(@"Software\Classes\Luma.Playlist") is null && Value(@"Software\Classes\.xspf\OpenWithProgids", "Luma.Playlist") is null, "Uninstalling removes the playlists as well");
            Check(Value(@"Software\RegisteredApplications", "Luma") is null && root.OpenSubKey(@"Software\LumaPlayer") is null && root.OpenSubKey(@"Software\Classes\Luma.Video") is null, "Uninstalling removes the registration");
        }
        Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(name, false);
    }

    // ---- Panels, language, scale ----
    private async Task Panels()
    {
        Check(UiScale.Automatic(new(1920, 1040)) == 1 && UiScale.Automatic(new(2560, 1392)) == 1 && UiScale.Automatic(new(3840, 2112)) == 1.2 && UiScale.Automatic(new(1366, 720)) == .9, "Automatic scale suits the screen");
        Check(JumpPanel.Parse("1:02:03") == 3723000 && JumpPanel.Parse("12:30") == 750000 && JumpPanel.Parse("5") == 300000 && JumpPanel.Parse("1:75") is null && JumpPanel.Parse("abc") is null && JumpPanel.Parse("") is null, "Jump understands the usual ways to write a time");
        window.ShowPanel("settings");
        Check(window.PanelHost.IsVisible && PresentationSource.FromVisual(window.PanelHost) == PresentationSource.FromVisual(window), "Panels open on the start screen");
        await Open("Episode 1.mp4");
        window.UpdateLayout();
        Check(window.PanelHost.IsVisible && PresentationSource.FromVisual(window.PanelHost) == PresentationSource.FromVisual(window.VideoOverlay) && window.TestOverlayHandle != MainHandle, "Panels move above the video when it starts");
        var settings = (SettingsPanel)window.OpenPanel!.Body;
        settings.Scale.SelectedIndex = 4;
        await WaitFor(() => UiScale.Value == 1.3 && Math.Abs(window.Header.ActualHeight - 40) < .1 && Math.Abs(window.Header.TranslatePoint(new(0, 40), window).Y - 53) < 2, "Interface size changes at once");
        var chrome = System.Windows.Shell.WindowChrome.GetWindowChrome(window);
        double caption = chrome.CaptionHeight + chrome.ResizeBorderThickness.Top;
        Check(Math.Abs(caption - window.Header.TranslatePoint(new(0, window.Header.ActualHeight), window).Y) < 1.5, "Only the header moves the window, not the buttons below it");
        var video = window.Video.PointToScreen(new());
        var overlay = WindowAppearance.Bounds(window.TestOverlayHandle);
        Check(Math.Abs(video.X - overlay.X) < 2 && Math.Abs(video.Y - overlay.Y) < 2, "The overlay follows the video");
        await TextMenu();
        await Updates();
        settings = (SettingsPanel)window.OpenPanel!.Body;
        settings.Scale.SelectedIndex = 0;
        await WaitFor(() => UiScale.Value != 1.3, "Automatic size again");
        bool german = Loc.German;
        ((SettingsPanel)window.OpenPanel!.Body).Language.SelectedIndex = german ? 2 : 1;
        await WaitFor(() => Loc.German != german && window.OpenPanel?.Body is SettingsPanel && ((string)window.PlayButton.ToolTip).Contains(german ? "Play" : "Wiedergabe"), "Language changes at once");
        Check((string)window.Welcome.OpenButton.Content == (german ? "Open video" : "Video öffnen"), "Texts in the layout follow the language");
        ((SettingsPanel)window.OpenPanel!.Body).Language.SelectedIndex = 0;
        await WaitFor(() => Loc.German == german, "Automatic language again");
        window.ShowPanel("adjust", AdjustTab.Equalizer);
        var adjust = (AdjustPanel)window.OpenPanel!.Body;
        adjust.Bands[0].Value = 6;
        Check(window.TestFeatures.Equalizer.Enabled && window.TestFeatures.Equalizer.Bands[0] == 6 && adjust.EqualizerSwitch!.IsChecked == true && adjust.Presets!.SelectedIndex == PlaybackFeatures.EqualizerPresets.Count, "Moving a band turns the equalizer on");
        adjust.Presets!.SelectedIndex = 2;
        Check(window.TestFeatures.Equalizer.Bands.SequenceEqual(PlaybackFeatures.EqualizerPresets[2].Settings.Bands), "Equalizer preset is applied");
        foreach (var tab in Enum.GetValues<AdjustTab>()) { window.ShowPanel("adjust", tab); window.UpdateLayout(); Check(((AdjustPanel)window.OpenPanel!.Body).ActualHeight > 100, $"Panel {tab} has content"); }
        window.ShowPanel("adjust", AdjustTab.Picture);
        adjust = (AdjustPanel)window.OpenPanel!.Body;
        adjust.Colours[0].Value = 1.4;
        adjust.DeinterlaceSwitch!.IsChecked = true;
        Check(window.TestFeatures.Deinterlace && window.TestFeatures.Picture == PictureSettings.Default && adjust.Colours[0].Value == 1, "Removing interlacing resets the colours, also on the sliders");
        adjust.Colours[2].Value = 1.5;
        Check(!window.TestFeatures.Deinterlace && adjust.DeinterlaceSwitch.IsChecked == false && Math.Abs(window.TestFeatures.Picture.Saturation - 1.5) < .01 && adjust.Colours[2].Value == 1.5, "Changing a colour switches interlacing removal off");
        adjust.Colours[2].Value = 1;
        foreach (var id in new[] { "shortcuts", "info" }) { window.ShowPanel(id); window.UpdateLayout(); Check(((Panel)window.OpenPanel!.Body).Children.Count > 5, $"Panel {id} has content"); }
        Check(window.PanelHost.ActualHeight * UiScale.Value <= window.Stage.ActualHeight, "A long panel stays inside the video area and scrolls");
        await PauseAt(5000);
        window.Execute(PlayerCommand.JumpToTime);
        await Task.Delay(100);
        var jump = (JumpPanel)window.OpenPanel!.Body;
        Check(jump.Input.IsKeyboardFocused || !window.IsActive, "Time can be typed right away");
        jump.Input.Text = "0:25";
        Click(jump.Children.OfType<DockPanel>().First().Children.OfType<Button>().First());
        await WaitFor(() => Math.Abs(Player.Time - 25000) < 300 && window.OpenPanel is null, "Jump to a typed time");
        window.ShowPanel("jump");
        window.UpdateLayout();
        SendKey(((JumpPanel)window.OpenPanel!.Body).Input, Key.Escape);
        Check(window.OpenPanel is null, "Escape closes the jump panel while its text box has the focus");
        var filter = window.Library.FilterBox;
        filter.Focus();
        filter.Text = "Episode";
        int shown = window.CurrentIndex;
        SendKey(filter, Key.Enter);
        Check(window.CurrentIndex == 0 && !ReferenceEquals(FocusManager.GetFocusedElement(window), filter) && !filter.IsKeyboardFocused, "Enter in the filter plays the first match and leaves the box");
        filter.Focus();
        SendKey(filter, Key.Escape);
        Check(filter.Text.Length == 0 && !ReferenceEquals(FocusManager.GetFocusedElement(window), filter) && !filter.IsKeyboardFocused, "Escape clears the filter and leaves the box");
        window.PlayIndex(shown);
        await WaitFor(() => Playing, "Playing after filtering");
        // Small and large windows: nothing in the bar may overlap.
        foreach (double width in new[] { window.MinWidth, 1000d, 1280d, 1700d })
        {
            window.Width = width;
            await Task.Delay(120);
            window.UpdateLayout();
            Rect Area(FrameworkElement e) => e.TransformToAncestor(window.Controls).TransformBounds(new Rect(e.RenderSize));
            Rect left = Area(window.LeftGroup), centre = Area(window.CenterGroup), right = Area(window.RightGroup);
            Check(left.Right <= centre.Left && centre.Right <= right.Left && right.Right <= window.Controls.ActualWidth && window.FrameButton.IsVisible && window.RepeatButton.IsVisible && window.MoreButton.IsVisible, $"Control bar fits at width {width:0}");
        }
        window.Width = window.MinWidth;
        await Task.Delay(120);
        Check(!window.MiniButton.IsVisible && window.MoreMenu().Items.OfType<MenuItem>().Any(i => (string)i.Header == Loc.T("Mini player", "Mini-Player")), "Buttons without room move into the menu");
    }

    // ---- Maximized, fullscreen, mini player ----
    private async Task WindowStates()
    {
        (window.Left, window.Top) = (80, 60);
        await Open("Episode 1.mp4");
        window.WindowState = WindowState.Maximized;
        await Task.Delay(300);
        var work = WindowAppearance.WorkArea(window);
        var bounds = WindowAppearance.Bounds(window);
        Check(bounds.Top >= work.Top && bounds.Left >= work.Left && bounds.Right <= work.Right && bounds.Bottom <= work.Bottom, "Maximized window respects Windows taskbar work area");
        window.WindowState = WindowState.Normal;
        await Task.Delay(100);
        var normal = WindowAppearance.Bounds(window);
        window.TestFullscreen();
        Check(window.WindowStyle == WindowStyle.None && window.IsFullscreen, "Enter fullscreen");
        await Task.Delay(400);
        window.UpdateLayout();
        bounds = WindowAppearance.Bounds(window);
        Check(bounds.Bottom >= work.Bottom && bounds.Right >= work.Right && bounds.Height >= work.Height, "Fullscreen covers the whole monitor");
        var videoSize = window.Video.RenderSize;
        Check(ReferenceEquals(window.Controls.Parent, window.FullscreenControlsHost), "Fullscreen controls are overlaid on the video");
        window.TestHideControls(true);
        await Task.Delay(250);
        window.UpdateLayout();
        Check(window.Video.RenderSize == videoSize, "Hiding fullscreen controls preserves video dimensions");
        Check(window.VideoOverlay.Cursor == Cursors.None && window.Controls.Opacity < .05, "Pointer and controls disappear together");
        window.TestHideControls(false);
        await Task.Delay(250);
        window.UpdateLayout();
        Check(window.Video.RenderSize == videoSize, "Showing fullscreen controls preserves video dimensions");
        window.ToggleSidebar();
        await Task.Delay(300);
        Check(window.FullscreenSidebarOpen && window.Library.IsVisible && window.Video.RenderSize == videoSize, "Folder list slides over the fullscreen video");
        window.Seek.Focus();
        long time = Player.Time;
        await Press(Key.Right, target: window.TestOverlayHandle);
        await WaitFor(() => Player.Time > time + 8000, "Keyboard shortcuts work in the floating controls");
        await Press(Key.Escape, target: window.TestOverlayHandle);
        Check(window.IsFullscreen && !window.FullscreenSidebarOpen, "Escape closes the list first");
        window.ShowPanel("adjust");
        await Task.Delay(200);
        Check(window.PanelHost.IsVisible && window.Video.RenderSize == videoSize, "Panels work in fullscreen without resizing the video");
        await Press(Key.Escape, target: window.TestOverlayHandle);
        Check(window.IsFullscreen && window.OpenPanel is null, "Escape closes a panel first");
        window.TestFullscreen();
        Check(window.ResizeMode == ResizeMode.CanResize && ReferenceEquals(window.Controls.Parent, window.DockedControlsHost), "Leave fullscreen and restore docked controls");
        await Task.Delay(300);
        Check(Close(WindowAppearance.Bounds(window), normal), "Leaving fullscreen restores the window exactly");
        Check(window.Library.IsVisible && ReferenceEquals(window.Sidebar.Child, window.SidebarContent), "Folder list returns to its place");
        await IdleHide();

        window.ToggleMini();
        await Task.Delay(300);
        bounds = WindowAppearance.Bounds(window);
        Check(window.IsMini && window.Topmost && !window.Header.IsVisible && !window.Controls.IsVisible, "Mini player is frameless and on top");
        Check(Math.Abs(bounds.Width / bounds.Height - window.TestVideoAspect()) < .02, "Mini player has the shape of the video");
        var overlay = WindowAppearance.Bounds(window.TestOverlayHandle);
        Check(Close(overlay, bounds), "Mini controls cover the small window");
        window.SavePreferences();
        Check(Math.Abs(Preferences.Load(window.TestSettingsPath).WindowWidth - 1180) < 2, "Mini player size is not saved as window size");
        if (!Player.IsPlaying) window.TogglePlay();
        await WaitFor(() => window.ControlsHidden, "Mini controls hide by themselves, wherever the pointer is", 8);
        (window.Left, window.Top) = (window.Left - 200, window.Top - 150);
        window.ToggleMini();
        await Task.Delay(300);
        Check(!window.IsMini && !window.Topmost && Close(WindowAppearance.Bounds(window), normal), "Leaving the mini player restores the window exactly");
        window.WindowState = WindowState.Maximized;
        await Task.Delay(200);
        window.ToggleMini();
        await Task.Delay(200);
        window.ToggleMini();
        await Task.Delay(300);
        Check(window.WindowState == WindowState.Maximized, "Mini player returns to a maximized window");
        Check(window.WindowFrame.BorderThickness.Top == 0 && window.Video.PointToScreen(new()).X == WindowAppearance.WorkArea(window).Left, "A maximized window has no edge");
        window.WindowState = WindowState.Minimized;
        await Task.Delay(300);
        window.SavePreferences();
        Check(Preferences.Load(window.TestSettingsPath).Maximized, "A minimized window is remembered as maximized if it was");
        window.Receive([]);
        await Task.Delay(300);
        Check(window.WindowState == WindowState.Maximized, "A second start restores the maximized window");
        window.WindowState = WindowState.Normal;
        await Task.Delay(200);
        Check(Close(WindowAppearance.Bounds(window), normal), "The normal size survives the mini player and maximizing");
        Check(window.WindowFrame.BorderThickness.Top == 1, "A floating window has its edge again");
        window.OsdText.Text = "";
        window.Execute(PlayerCommand.SeekForwardSmall);
        Check(window.OsdText.Text == "", "Skipping shows no message above the visible timeline");
        window.TestFullscreen();
        await Task.Delay(300);
        var full = WindowAppearance.Bounds(window);
        window.Execute(PlayerCommand.SeekBackSmall);
        Check(window.OsdText.Text.Contains(" / "), "Skipping in fullscreen shows the position");
        window.WindowState = WindowState.Minimized;
        await Task.Delay(300);
        window.Receive([]);
        await Task.Delay(400);
        Check(window.IsFullscreen && Close(WindowAppearance.Bounds(window), full), "A second start restores fullscreen");
        window.TestFullscreen();
        await Task.Delay(300);
        Check(WindowAppearance.KeepVisible(normal) == normal, "A visible place is kept");
        var rescued = WindowAppearance.KeepVisible(new(-9000, 7000, 1200, 800));
        Check(rescued.Size == new Size(1200, 800) && WindowAppearance.KeepVisible(rescued) == rescued && rescued.X > -9000, "A place outside all screens is moved back");
        window.Execute(PlayerCommand.AlwaysOnTop);
        Check(window.Topmost && window.PinButton.IsVisible, "Always on top is shown in the title bar");
        window.Execute(PlayerCommand.AlwaysOnTop);
        Check(!window.Topmost, "Always on top can be turned off");
        // Menus are real windows; their size must follow the interface scale.
        Click(window.MoreButton);
        await Task.Delay(300);
        var item = window.OpenedMenu!.Items.OfType<MenuItem>().First();
        Check(window.OpenedMenu.IsOpen && Math.Abs(item.PointToScreen(new(0, item.ActualHeight)).Y - item.PointToScreen(new()).Y - item.ActualHeight * UiScale.Value * VisualTreeHelper.GetDpi(window).DpiScaleY) < 2, "Menus use the interface size");
        window.OpenedMenu.IsOpen = false;
        static bool Close(Rect a, Rect b) => Math.Abs(a.X - b.X) + Math.Abs(a.Y - b.Y) + Math.Abs(a.Width - b.Width) + Math.Abs(a.Height - b.Height) <= 4;
    }
    private async Task IdleHide()
    {
        window.TestFullscreen();
        if (!Player.IsPlaying) window.TogglePlay();
        // Only the owner's resting pointer could keep the bar visible, so this check depends on where it is.
        if (window.Controls.IsMouseOver) _results.Add("SKIP automatic hiding: the pointer rests on the bar");
        else await WaitFor(() => window.ControlsHidden, "Controls hide by themselves in fullscreen", 8);
        window.TestFullscreen();
        await Task.Delay(300);
    }

    // ---- Every shortcut, from every place the focus can be ----
    private async Task KeyboardInput()
    {
        await Open("Episode 2.mp4");
        await PauseAt(20000);
        var overlay = window.TestOverlayHandle;
        foreach (var (name, handle) in new[] { ("main window", MainHandle), ("video overlay", overlay) })
        {
            SetFocus(handle);
            await PauseAt(20000);
            await Press(Key.Right, target: handle);
            await WaitFor(() => Math.Abs(Player.Time - 30000) < 250, $"Right arrow with focus in the {name}");
            await Press(Key.Left, ModifierKeys.Shift, handle);
            await WaitFor(() => Math.Abs(Player.Time - 27000) < 250, $"Shift+Left with focus in the {name}");
            await Press(Key.D1, target: handle);
            await WaitFor(() => Math.Abs(Player.Position - .1) < .02, $"Digit jumps with focus in the {name}");
            window.Volume.Value = 50;
            await Press(Key.Up, target: handle);
            Check(window.Volume.Value == 55, $"Volume key works exactly once with focus in the {name}");
            await Press(Key.Space, target: handle);
            await WaitFor(() => Player.IsPlaying, $"Space starts playback with focus in the {name}");
            await Press(Key.MediaPlayPause, target: handle);
            await WaitFor(() => Paused, $"Media key pauses with focus in the {name}");
            await Press(Key.OemPlus, target: handle);
            Check(window.Speed == 1.25f, $"Speed key with focus in the {name}");
            window.SetSpeed(1);
        }
        window.PlayButton.Focus();
        await Press(Key.Space);
        await WaitFor(() => Player.IsPlaying, "Space on a focused button is handled once");
        await Press(Key.Space);
        await WaitFor(() => Paused, "Space pauses again");
        // Typing belongs to the text box.
        window.Library.FilterBox.Focus();
        if (window.Library.FilterBox.IsKeyboardFocused)
        {
            int index = window.CurrentIndex;
            await Press(Key.N);
            Check(window.CurrentIndex == index, "Letters typed into the filter are not shortcuts");
            window.Library.FilterBox.Clear();
        }
        else _results.Add("SKIP typing into the filter: another program has the focus");
        window.VideoOverlay.Focus();
        SetFocus(overlay);
        await Press(Key.MediaNextTrack, target: overlay);
        Check(window.CurrentIndex == 2, "Media key next");
        await WaitFor(() => Playing, "Next video plays");
        await Press(Key.MediaPreviousTrack, target: overlay);
        Check(window.CurrentIndex == 1, "Media key previous");
        await WaitFor(() => Playing, "Previous video plays");
        foreach (var (key, modifiers, panel) in new[] { (Key.F1, ModifierKeys.None, "shortcuts"), (Key.I, ModifierKeys.Control, "info"), (Key.T, ModifierKeys.Control, "jump") })
        {
            await Press(key, modifiers, overlay);
            Check(window.OpenPanel?.Id == panel, $"{modifiers} {key} opens {panel}");
            window.ClosePanel();
        }
        bool sidebar = window.Library.IsVisible;
        await Press(Key.L, ModifierKeys.Control, overlay);
        window.UpdateLayout();
        Check(window.Library.IsVisible != sidebar, "Ctrl+L toggles the folder list");
        if (sidebar) await Press(Key.L, ModifierKeys.Control, overlay);
        await Press(Key.P, ModifierKeys.Control, overlay);
        Check(window.PlaylistShown && window.CurrentIndex == 1, "Ctrl+P shows the playlist and does not change the video");
        await Press(Key.Q, target: overlay);
        Check(window.TestPlaylist.Entries.Count == 1, "Q adds the video to the playlist");
        await Press(Key.Z, ModifierKeys.Control, overlay);
        Check(window.TestPlaylist.Entries.Count == 0, "Ctrl+Z takes it out again");
        await Press(Key.P, ModifierKeys.Control, overlay);
        Check(!window.PlaylistShown, "Ctrl+P goes back to the folder");
        await Press(Key.R, target: overlay);
        Check(Ui.GetActive(window.RepeatButton), "R changes repeat");
        bool muted = Player.Mute;
        await Press(Key.M, target: overlay);
        await WaitFor(() => Player.Mute != muted, "M toggles mute", 3);
        Player.Mute = true;
        // Every command must be accepted while a video plays. Open and SavePlaylist show a dialog; Stop comes last.
        foreach (var command in Enum.GetValues<PlayerCommand>())
        {
            if (command is PlayerCommand.Open or PlayerCommand.Stop or PlayerCommand.ExitFullscreen or PlayerCommand.Fullscreen or PlayerCommand.MiniPlayer or PlayerCommand.Snapshot or PlayerCommand.SavePlaylist) continue;
            await WaitFor(() => !window.IsSwitching && Player.IsSeekable && Player.State is VLCState.Playing or VLCState.Paused, $"Ready for {command}");
            Check(window.Execute(command), $"Command {command} is handled");
        }
        Check(Shortcuts.All.Select(s => s.Command).Distinct().Count() == Enum.GetValues<PlayerCommand>().Length, "Every command has a shortcut");
        window.ClosePanel();
        if (window.Topmost) window.Execute(PlayerCommand.AlwaysOnTop);
        await Press(Key.S, target: overlay);
        await WaitFor(() => window.CurrentIndex == -1, "S stops");
        await WaitFor(() => !window.IsSwitching, "Player is free after stopping");
        await Press(Key.Up);
        Check(window.Welcome.IsVisible, "Keys on the start screen are harmless");
    }
    [DllImport("user32.dll")] private static extern bool PostMessage(nint window, int message, nint wParam, nint lParam);
    [DllImport("user32.dll")] private static extern nint SetFocus(nint window);
    private delegate bool WindowProc(nint window, nint parameter);
    [DllImport("user32.dll")] private static extern bool EnumWindows(WindowProc callback, nint parameter);
    [DllImport("user32.dll")] private static extern int GetWindowThreadProcessId(nint window, out int process);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint window);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(nint window, System.Text.StringBuilder text, int length);
    [DllImport("user32.dll")] private static extern bool GetKeyboardState(byte[] state);
    [DllImport("user32.dll")] private static extern bool SetKeyboardState(byte[] state);
}
/// <summary>
/// Tests run muted, but Windows remembers "muted" per program file, so also for the real use of the same Luma.exe. The state found is put back.
/// Several test processes run at the same time: the first one notes the state before any of them has muted anything.
/// </summary>
internal static class TestSound
{
    private static string Note(string output) => Path.Combine(Path.GetDirectoryName(Path.GetFullPath(output))!, "muted-before.txt");
    private static async Task<bool> Until(Func<bool> done) { for (int i = 0; i < 200 && !done(); i++) await Task.Delay(50); return done(); }
    private static bool Ready(MainWindow window) => !window.IsSwitching && window.TestPlayer.State is VLCState.Playing or VLCState.Paused && window.TestPlayer.Time > 300;
    /// <summary>Starts the video at volume 0, because the state is only known once there is a sound output, and mutes it then.</summary>
    public static async Task Silence(MainWindow window, string video, string output)
    {
        double volume = window.Volume.Value;
        window.Volume.Value = 0;
        await window.OpenVideo(video);
        if (!await Until(() => Ready(window))) throw new Exception("The first video does not play: " + video);
        try { using var note = new StreamWriter(new FileStream(Note(output), FileMode.CreateNew)); note.Write(window.TestPlayer.Mute); } catch (IOException) { }
        window.TestPlayer.Mute = true;
        window.Volume.Value = volume;
    }
    public static async Task<string> Restore(MainWindow window, string video, string output)
    {
        try
        {
            if (!File.Exists(Note(output))) return "INFO nothing was muted";
            bool muted = File.ReadAllText(Note(output)) == "True";
            window.Volume.Value = 0;
            if (!Ready(window)) await window.OpenVideo(video);
            await Until(() => Ready(window));
            window.TestPlayer.SetPause(true);
            window.TestPlayer.Mute = muted;
            await Until(() => window.TestPlayer.Mute == muted);
            await Task.Delay(200);
            return $"INFO sound muted before the tests: {muted}, now: {window.TestPlayer.Mute}";
        }
        catch (Exception ex) { return "INFO mute state not restored: " + ex.Message; }
    }
}
