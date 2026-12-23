using System.Diagnostics;
using System.IO;
using System.Windows.Threading;
using LibVLCSharp.Shared;

namespace Luma;
/// <summary>
/// Everything beyond plain play/pause/seek for the main player. UI thread only. LibVLC forgets some settings whenever a file or its video
/// output starts, so the wanted values live here and are sent again when that happens (dispatched by the events, or by the next Tick).
/// </summary>
public sealed class PlaybackFeatures : IDisposable
{
    private const long MinimumLoopMs = 500, EndMarginMs = 250;
    private readonly LibVLC _vlc;
    private readonly MediaPlayer _player;
    private readonly VideoClock _clock;
    private readonly Dispatcher _dispatcher = Dispatcher.CurrentDispatcher;
    private readonly DispatcherTimer _loopTimer = new(DispatcherPriority.Send);
    private volatile bool _inputChanged = true, _videoChanged = true, _suspended, _disposed;
    private long _audioDelay, _subtitleDelay;
    private string? _aspect, _crop, _path, _audioDevice;
    private float _zoom;
    private bool _deinterlace, _automaticDeinterlace = true, _pictureActive, _pictureSuspended, _deviceTouched, _deinterlaceChanged, _equalizerChanged;
    private PictureSettings _picture = PictureSettings.Default;
    private EqualizerSettings _equalizer = EqualizerSettings.Off;
    private Task _snapshot = Task.CompletedTask;

    public PlaybackFeatures(LibVLC vlc, MediaPlayer player, VideoClock clock)
    {
        _clock = clock;
        _vlc = vlc;
        _player = player;
        _player.Playing += OnPlaying;
        _player.Vout += OnVideoOutput;
        _loopTimer.Tick += (_, _) => { _loopTimer.Stop(); RunLoop(); };
    }

    // Raised on LibVLC threads, where calling back into LibVLC can deadlock: only flag and dispatch.
    private void OnPlaying(object? sender, EventArgs e) { _inputChanged = true; QueueApply(); }
    private void OnVideoOutput(object? sender, MediaPlayerVoutEventArgs e) { if (e.Count > 0) { _videoChanged = true; QueueApply(); } }
    private void QueueApply() { if (!_disposed) _dispatcher.BeginInvoke(Tick); }

    /// <summary>
    /// Call before the old file is stopped. Stopping can take seconds on a slow or lost drive, and any call into the player would wait for it on
    /// the UI thread. Until <see cref="MediaChanged"/> or <see cref="Resume"/> everything set here is only stored, and belongs to the next file.
    /// </summary>
    public void Suspend()
    {
        if (_disposed) return;
        _suspended = true;
        ForgetFile();
    }
    public void Resume()
    {
        if (_disposed) return;
        _suspended = false;
        // These three survive a file change inside LibVLC, so the reset ones have to be sent too.
        (AspectRatio, Crop, Zoom) = (_aspect, _crop, _zoom);
        if (_deinterlaceChanged) SetDeinterlace(_deinterlace);
        if (_equalizerChanged) SendEqualizer();
    }
    public void MediaChanged(string path)
    {
        if (_disposed) return;
        if (!_suspended) ForgetFile();
        _path = path;
        _inputChanged = _videoChanged = true;
        Resume();
        ApplyPending();
    }
    private void ForgetFile()
    {
        ClearLoop();
        _path = null;
        _chapters = [];
        _audioDelay = _subtitleDelay = 0;
        (_aspect, _crop, _zoom) = (null, null, 0);
    }
    public void Tick()
    {
        if (Idle) return;
        ApplyPending();
        RunLoop();
    }
    /// <summary>The player must not be touched.</summary>
    private bool Idle => _disposed || _suspended;
    private bool HasInput => !Idle && _player.State is VLCState.Playing or VLCState.Paused;
    private void ApplyPending()
    {
        if (Idle) return;
        if (_inputChanged && HasInput)
        {
            _inputChanged = false;
            _chaptersStale = true;
            _player.SetAudioDelay(_audioDelay * 1000);
            _player.SetSpuDelay(_subtitleDelay * 1000);
            if (_audioDevice is not null || _deviceTouched) ApplyAudioDevice();
        }
        if (_videoChanged && _player.VoutCount > 0)
        {
            _videoChanged = false;
            _pictureActive = false;
            ApplyPicture();
        }
    }

    public long AudioDelayMs
    {
        get => _audioDelay;
        set { _audioDelay = value; if (HasInput) _player.SetAudioDelay(value * 1000); }
    }
    public long SubtitleDelayMs
    {
        get => _subtitleDelay;
        set { _subtitleDelay = value; if (HasInput) _player.SetSpuDelay(value * 1000); }
    }
    public string? AspectRatio
    {
        get => _aspect;
        set { _aspect = string.IsNullOrWhiteSpace(value) ? null : value; if (!Idle) _player.AspectRatio = _aspect; }
    }
    public string? Crop
    {
        get => _crop;
        set { _crop = string.IsNullOrWhiteSpace(value) ? null : value; if (!Idle) _player.CropGeometry = _crop ?? ""; }
    }
    /// <summary>1 = one video pixel per screen pixel, 0 = fit the window.</summary>
    public float Zoom
    {
        get => _zoom;
        set { _zoom = float.IsFinite(value) ? Math.Clamp(value, 0, 10) : 0; if (!Idle) _player.Scale = _zoom; }
    }
    // VLC leaks its decoder and can hang or crash (reproduced with 3.0.24) when deinterlacing and picture adjustment run together.
    // They therefore exclude each other: the one set last wins and resets the other, so read both back after setting one.
    /// <summary>
    /// Off by default means VLC's automatic mode, which still deinterlaces video marked as interlaced. It ends, for this run, once this was
    /// switched off again or a picture adjustment was used. Switching on resets <see cref="Picture"/>.
    /// </summary>
    public bool Deinterlace
    {
        get => _deinterlace;
        set
        {
            if (_deinterlace == value || _disposed) return;
            if (value) Picture = PictureSettings.Default;
            SetDeinterlace(value);
        }
    }
    private void SetDeinterlace(bool value)
    {
        _deinterlace = value;
        _automaticDeinterlace = false;
        _deinterlaceChanged = Idle;
        if (!Idle) _player.SetDeinterlace(value ? "yadif" : null);
    }
    /// <summary>Anything but the default switches <see cref="Deinterlace"/> off.</summary>
    public PictureSettings Picture
    {
        get => _picture;
        set
        {
            value ??= PictureSettings.Default;
            _picture = new(Limit(value.Brightness, 0, 2, 1), Limit(value.Contrast, 0, 2, 1), Limit(value.Saturation, 0, 3, 1), Limit(value.Gamma, .01f, 10, 1), Limit(value.Hue, -180, 180, 0));
            if (!_disposed && _picture != PictureSettings.Default && (_deinterlace || _automaticDeinterlace)) SetDeinterlace(false);
            ApplyPicture();
        }
    }
    private static float Limit(float value, float min, float max, float fallback) => float.IsFinite(value) ? Math.Clamp(value, min, max) : fallback;
    private void ApplyPicture()
    {
        if (Idle) return; // sent again with the next video output
        _player.SetAdjustFloat(VideoAdjustOption.Brightness, _picture.Brightness);
        _player.SetAdjustFloat(VideoAdjustOption.Contrast, _picture.Contrast);
        _player.SetAdjustFloat(VideoAdjustOption.Saturation, _picture.Saturation);
        _player.SetAdjustFloat(VideoAdjustOption.Gamma, _picture.Gamma);
        _player.SetAdjustFloat(VideoAdjustOption.Hue, _picture.Hue);
        // Toggling rebuilds the filter chain, so only do it on a real change. Without a video output it has no effect and is repeated later.
        bool active = !_pictureSuspended && _picture != PictureSettings.Default;
        if (active == _pictureActive || _player.VoutCount == 0) return;
        _player.SetAdjustInt(VideoAdjustOption.Enable, active ? 1 : 0);
        _pictureActive = active;
    }
    public EqualizerSettings Equalizer
    {
        get => _equalizer;
        set
        {
            value ??= EqualizerSettings.Off;
            var bands = new float[10];
            for (int i = 0; i < bands.Length && i < (value.Bands?.Length ?? 0); i++) bands[i] = Limit(value.Bands![i], -20, 20, 0);
            var next = new EqualizerSettings(value.Enabled, Limit(value.Preamp, -20, 20, 12), bands);
            bool wasEnabled = _equalizer.Enabled;
            _equalizer = next;
            if (next.Enabled || wasEnabled) SendEqualizer();
        }
    }
    private void SendEqualizer()
    {
        _equalizerChanged = Idle;
        if (Idle) return;
        if (!_equalizer.Enabled) { _player.UnsetEqualizer(); return; }
        using var native = new Equalizer(); // the player copies the values and keeps them for later files
        native.SetPreamp(_equalizer.Preamp);
        for (uint i = 0; i < _equalizer.Bands.Length; i++) native.SetAmp(_equalizer.Bands[i], i);
        _player.SetEqualizer(native);
    }
    public static IReadOnlyList<(string Name, EqualizerSettings Settings)> EqualizerPresets => EqualizerData.Presets;
    public static IReadOnlyList<string> BandLabels => EqualizerData.BandLabels;

    // ---- A-B loop ----
    public long? LoopA { get; private set; }
    public long? LoopB { get; private set; }
    private long _jumpStamp, _jumpFrom = -1, _clockTime = -1, _clockStamp;
    public LoopState CycleLoop()
    {
        if (LoopB is not null) { ClearLoop(); return LoopState.Off; }
        if (!HasInput || !_clock.CanSeek) { ClearLoop(); return LoopState.Off; }
        long now = _clock.Time, length = _clock.Length;
        if (LoopA is not { } a) { LoopA = now; return LoopState.WaitingForB; }
        var (start, end) = now < a ? (now, a) : (a, now);
        if (end - start < MinimumLoopMs) end = start + MinimumLoopMs;
        if (length > 0 && end > length) { end = length; start = Math.Max(0, Math.Min(start, end - MinimumLoopMs)); }
        LoopA = start;
        LoopB = end;
        _jumpFrom = -1;
        if (_player.IsPlaying) RunLoop(); else if (now >= LoopEnd(start, end)) _clock.Seek(start);
        return LoopState.Active;
    }
    public void ClearLoop() { LoopA = LoopB = null; _loopTimer.Stop(); }
    // Once the end is reached the file is closed and cannot be sought any more, so stop short of it.
    private long LoopEnd(long a, long b) => _clock.Length is > 0 and var length ? Math.Max(a + 100, Math.Min(b, length - (long)(EndMarginMs * Math.Max(1, _player.Rate)))) : b;
    private void RunLoop()
    {
        if (Idle || LoopA is not { } a || LoopB is not { } b || !_player.IsPlaying) { _clockTime = -1; return; }
        long time = _clock.Time, now = Stopwatch.GetTimestamp();
        // LibVLC only updates its time a few times per second, so continue it with our own clock.
        if (time != _clockTime) { _clockTime = time; _clockStamp = now; }
        float rate = Math.Max(.1f, _player.Rate);
        double position = time + Math.Min(1000, Stopwatch.GetElapsedTime(_clockStamp, now).TotalMilliseconds) * rate;
        // After a jump the old time is still reported for a moment (long on slow drives); do not jump again because of it.
        if (_jumpFrom >= 0)
        {
            if (time >= _jumpFrom && Stopwatch.GetElapsedTime(_jumpStamp, now).TotalMilliseconds < 1500) return;
            _jumpFrom = -1;
        }
        double wait = (LoopEnd(a, b) - position) / rate;
        if (wait <= 5)
        {
            (_jumpStamp, _jumpFrom) = (now, time);
            _clockTime = -1;
            _clock.Seek(a);
        }
        else if (wait < 300) { _loopTimer.Interval = TimeSpan.FromMilliseconds(wait); _loopTimer.Start(); }
    }

    // ---- Chapters ----
    private IReadOnlyList<ChapterMark> _chapters = [];
    private bool _chaptersStale = true;
    public IReadOnlyList<ChapterMark> Chapters
    {
        get
        {
            if (!HasInput) return _chapters;
            int count = Math.Max(0, _player.ChapterCount);
            if (!_chaptersStale && count == _chapters.Count) return _chapters;
            _chaptersStale = false;
            if (count == 0) return _chapters = [];
            return _chapters = [.. _player.FullChapterDescriptions(-1).Select((c, i) => new ChapterMark(i,
                string.IsNullOrWhiteSpace(c.Name) ? Loc.T("Chapter ", "Kapitel ") + (i + 1) : c.Name.Trim(), Math.Max(0, c.TimeOffset)))];
        }
    }
    public void GoToChapter(int index)
    {
        var chapters = Chapters;
        if (index >= 0 && index < chapters.Count && HasInput && _clock.CanSeek) _clock.Seek(chapters[index].StartMs);
    }
    /// <summary>Backwards first returns to the start of the current chapter, like the previous button of a music player.</summary>
    public void StepChapter(int direction)
    {
        var chapters = Chapters;
        if (Idle || chapters.Count == 0 || direction == 0) return;
        long time = _clock.Time;
        int target = direction > 0 ? chapters.ToList().FindIndex(c => c.StartMs > time + 250) : Math.Max(0, chapters.ToList().FindLastIndex(c => c.StartMs < time - 3000));
        if (target >= 0) GoToChapter(target);
    }

    // ---- Snapshot ----
    internal static string SnapshotFolder { get; set; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "Luma");
    /// <summary>Saves the original picture. Null if there is none, it failed, or another snapshot is still being written.</summary>
    public async Task<string?> SnapshotAsync()
    {
        if (Idle || _pictureSuspended || !_snapshot.IsCompleted || _player.VoutCount == 0) return null;
        string name = SafeName(_path), folder = SnapshotFolder;
        try
        {
            if (_pictureActive)
            {
                // With hardware decoding VLC saves an empty green image while the picture adjustment is on, so switch that off for a moment.
                _pictureSuspended = true;
                ApplyPicture();
                await Task.Delay(150);
                if (Idle) return null;
            }
            var task = Task.Run(() => TakeSnapshot(folder, name));
            _snapshot = task;
            return await task;
        }
        finally
        {
            if (_pictureSuspended) { _pictureSuspended = false; ApplyPicture(); }
        }
    }
    private string? TakeSnapshot(string folder, string name)
    {
        // VLC alters unusual characters in the target name and reports success even when nothing was written: use a neutral name, check, then rename.
        string temporary = Path.Combine(folder, "snapshot-" + Guid.NewGuid().ToString("N") + ".tmp.png");
        try
        {
            Directory.CreateDirectory(folder);
            for (int attempt = 0; attempt < 3; attempt++)
            {
                if (_disposed) return null;
                if (_player.TakeSnapshot(0, temporary, 0, 0) && IsCompletePng(temporary))
                {
                    string stem = Path.Combine(folder, name + " " + DateTime.Now.ToString("yyyy-MM-dd HH-mm-ss")), target = stem + ".png";
                    for (int i = 2; File.Exists(target); i++) target = $"{stem} ({i}).png";
                    File.Move(temporary, target);
                    return target;
                }
                Thread.Sleep(100);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or VLCException) { }
        try { File.Delete(temporary); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return null;
    }
    private static bool IsCompletePng(string path)
    {
        if (!File.Exists(path)) return false;
        using var stream = File.OpenRead(path);
        if (stream.Length < 57) return false;
        stream.Seek(-8, SeekOrigin.End);
        Span<byte> tail = stackalloc byte[8];
        stream.ReadExactly(tail);
        return tail[..4].SequenceEqual("IEND"u8);
    }
    private static string SafeName(string? path)
    {
        var name = string.Concat((Path.GetFileNameWithoutExtension(path) ?? "").Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c)).Trim();
        if (name.Length > 120) name = name[..(char.IsHighSurrogate(name[119]) ? 119 : 120)].Trim();
        return name.Length == 0 ? "Luma" : name;
    }

    // ---- Audio output ----
    /// <summary>The first entry, with an empty Id, is the Windows default device.</summary>
    public IReadOnlyList<(string Id, string Name)> AudioDevices
    {
        get
        {
            if (_disposed) return [];
            var devices = Idle ? null : _player.AudioOutputDeviceEnum;
            if (devices is null || devices.Length == 0) devices = _vlc.AudioOutputDevices("mmdevice"); // before the first playback
            return [("", Loc.T("Windows default", "Windows-Standard")),
                .. (devices ?? []).Where(d => !string.IsNullOrEmpty(d.DeviceIdentifier)).Select(d => (d.DeviceIdentifier, d.Description ?? d.DeviceIdentifier))];
        }
    }
    /// <summary>Null (or empty) follows the Windows default. A device that is not connected is remembered, but the default is used.</summary>
    public string? AudioDevice
    {
        get => _audioDevice;
        set
        {
            value = string.IsNullOrEmpty(value) ? null : value;
            if (_disposed || value == _audioDevice) return;
            _audioDevice = value;
            if (HasInput) ApplyAudioDevice(); else _inputChanged = true;
        }
    }
    private void ApplyAudioDevice()
    {
        _deviceTouched = true;
        string id = _audioDevice is not null && AudioDevices.Any(d => d.Id == _audioDevice) ? _audioDevice : "";
        _player.SetOutputDevice(id, "mmdevice"); // for outputs opened from now on
        _player.SetOutputDevice(id);             // moves the current one
    }

    /// <param name="size">File size if known. It is not read here, because a lost network drive would block the window.</param>
    public IReadOnlyList<(string Label, string Value)> MediaInfo(long size = 0)
    {
        if (Idle || _path is null) return [];
        using var media = _player.Media;
        return MediaDetails.Describe(_path, media, _clock.Length, _player.Fps, size);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        ClearLoop();
        _player.Playing -= OnPlaying;
        _player.Vout -= OnVideoOutput;
        _snapshot.Wait(5000); // it still uses the player, which the owner disposes next
    }
}
