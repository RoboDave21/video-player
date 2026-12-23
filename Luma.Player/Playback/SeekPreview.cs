using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using LibVLCSharp.Shared;
using MediaPlayer = LibVLCSharp.Shared.MediaPlayer;

namespace Luma;
/// <summary>
/// Small frames for hovering the timeline, from a second, silent player that renders into memory. One background thread owns that player, so slow
/// disks and network shares never block the UI. The file is opened on the first request and closed again after some idle time.
/// </summary>
public sealed class SeekPreview : IDisposable
{
    private const int MaxWidth = 320, MaxHeight = 320, CacheSize = 80;
    private const int AnswerTimeoutMs = 2500, FrameTimeoutMs = 8000, IdleMs = 3000, ThrottleMs = 100;
    private sealed record Request(string Path, StreamLength? Measured, int Generation, long TimeMs, TaskCompletionSource<BitmapSource?> Result);

    private readonly object _gate = new();
    private readonly Thread _worker;
    private Request? _pending;
    private string? _path;
    private StreamLength? _measured;
    private volatile int _generation;
    private volatile bool _disposed;

    // Worker thread only
    private LibVLC? _vlc;
    private MediaPlayer? _player;
    private int _playerGeneration = -1, _failures;
    private bool _everDelivered;
    private readonly LinkedList<(long Key, BitmapSource Frame)> _cache = new();

    // Written by LibVLC's video thread. The buffer lives as long as this object, so a late frame can never hit freed memory.
    private readonly object _frameGate = new();
    private readonly IntPtr _buffer = Marshal.AllocHGlobal(MaxWidth * MaxHeight * 4);
    private int _width, _height, _frameCount;
    private long _bufferedAt;
    private byte[]? _frame;
    // LibVLC keeps only the native pointers; these fields keep the delegates alive.
    private readonly MediaPlayer.LibVLCVideoFormatCb _format;
    private readonly MediaPlayer.LibVLCVideoCleanupCb _cleanup;
    private readonly MediaPlayer.LibVLCVideoLockCb _lock;
    private readonly MediaPlayer.LibVLCVideoDisplayCb _display;

    /// <summary>
    /// The main instance is not used: fast scaling, without which 5K files keep a CPU core busy, can only be set for a whole LibVLC instance and must
    /// not affect the real video. It also guarantees that the preview has no audio output at all.
    /// </summary>
    public SeekPreview(LibVLC vlc)
    {
        _format = OnFormat;
        _cleanup = static (ref IntPtr _) => { };
        _lock = OnLock;
        _display = OnDisplay;
        _worker = new Thread(Work) { IsBackground = true, Name = "Luma seek preview", Priority = ThreadPriority.BelowNormal };
        _worker.Start();
    }

    /// <summary>Only remembers the file. Null closes the current one.</summary>
    public void SetMedia(string? path, StreamLength? measured)
    {
        lock (_gate)
        {
            if (_disposed || (path == _path && measured == _measured)) return;
            (_path, _measured) = (path, measured);
            _generation++;
            _pending?.Result.TrySetResult(null);
            _pending = null;
            Monitor.PulseAll(_gate);
        }
    }
    /// <summary>
    /// Any thread. Null when the request was cancelled, overtaken by a newer one, or the file is too slow. A frame that comes too late is kept, so
    /// asking for the same position again returns it.
    /// </summary>
    public Task<BitmapSource?> GetFrameAsync(long timeMs, CancellationToken ct)
    {
        if (ct.IsCancellationRequested) return Task.FromResult<BitmapSource?>(null);
        var result = new TaskCompletionSource<BitmapSource?>(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_gate)
        {
            if (_disposed || _path is null) return Task.FromResult<BitmapSource?>(null);
            _pending?.Result.TrySetResult(null);
            _pending = new(_path, _measured, _generation, Math.Max(0, timeMs), result);
            Monitor.PulseAll(_gate);
        }
        return Limit(result, ct);
    }
    private static async Task<BitmapSource?> Limit(TaskCompletionSource<BitmapSource?> result, CancellationToken ct)
    {
        try { return await result.Task.WaitAsync(TimeSpan.FromMilliseconds(AnswerTimeoutMs), ct).ConfigureAwait(false); }
        catch (Exception ex) when (ex is TimeoutException or OperationCanceledException) { result.TrySetResult(null); return null; }
    }

    private void Work()
    {
        long lastSeek = 0;
        while (true)
        {
            Request? request;
            lock (_gate)
            {
                while (!_disposed && _pending is null && (_player is null || _playerGeneration == _generation))
                    if (!Monitor.Wait(_gate, _player is null ? Timeout.Infinite : IdleMs) && _pending is null) break;
                if (_disposed) break;
                request = _pending;
                _pending = null;
            }
            if (request is null || request.Generation != _playerGeneration) Close();
            if (request is null) continue;
            BitmapSource? frame = null;
            try
            {
                if (_playerGeneration != request.Generation) { _playerGeneration = request.Generation; _failures = 0; _everDelivered = false; _cache.Clear(); }
                long key = request.TimeMs / 1000;
                frame = _cache.FirstOrDefault(c => c.Key == key).Frame;
                // Files without a usable picture are given up on instead of being opened again on every mouse move.
                if (frame is null && !request.Result.Task.IsCompleted && (_everDelivered || _failures < 2))
                {
                    int rest = ThrottleMs - (int)Math.Min(ThrottleMs, Stopwatch.GetElapsedTime(lastSeek).TotalMilliseconds);
                    if (rest > 0) Thread.Sleep(rest);
                    frame = Fetch(request);
                    lastSeek = Stopwatch.GetTimestamp();
                    if (frame is not null)
                    {
                        _everDelivered = true;
                        _cache.AddFirst((key, frame));
                        if (_cache.Count > CacheSize) _cache.RemoveLast();
                    }
                    else if (request.Generation == _generation) { _failures++; Close(); }
                }
            }
            catch (Exception ex) when (ex is VLCException or IOException or ObjectDisposedException) { Close(); }
            request.Result.TrySetResult(frame);
        }
        Close();
        _vlc?.Dispose();
        Marshal.FreeHGlobal(_buffer);
    }
    private BitmapSource? Fetch(Request request)
    {
        long time = request.TimeMs;
        if (_player is { State: VLCState.Ended or VLCState.Error or VLCState.Stopped }) Close();
        if (request.Measured is { } length) time = Math.Min(time, Math.Max(0, length.Ms - 1000));
        else if (_player is { Length: > 0 } known) time = Math.Min(time, Math.Max(0, known.Length - 500));
        byte[]? previous;
        int seen;
        lock (_frameGate) { previous = _frame; seen = _frameCount; _bufferedAt = 0; }
        if (_player is null)
        {
            previous = null;
            _vlc ??= new LibVLC("--no-video-title-show", "--no-audio", "--aout=dummy", "--no-osd", "--no-spu", "--swscale-mode=0");
            var player = new MediaPlayer(_vlc) { EnableHardwareDecoding = true };
            _player = player;
            player.SetVideoFormatCallbacks(_format, _cleanup);
            player.SetVideoCallbacks(_lock, null, _display);
            player.Buffering += OnBuffering;
            // One decoder thread: with several, the decoder wants more frames than a paused player reads and a seek would never show a picture.
            // VLC may miss times in these files, so start at the beginning and go to the place in the file.
            bool byPlace = request.Measured is { Program: true } or { Cut: true };
            using var media = new Media(_vlc, request.Path, FromType.FromPath, ":no-audio", ":no-spu", ":no-sub-autodetect-file", ":input-fast-seek", ":avcodec-threads=1",
                ":file-caching=400", ":network-caching=400", ":start-time=" + (byPlace ? 0 : time / 1000.0).ToString("0.###", CultureInfo.InvariantCulture));
            if (!player.Play(media)) return null;
            var first = WaitForFrame(request, previous, seen);
            // Starting paused would not deliver a picture. Paused, every seek shows exactly one new picture.
            player.SetPause(true);
            for (int i = 0; i < 50 && player.State == VLCState.Playing; i++) Thread.Sleep(10);
            if (!byPlace || first is null) return first;
            lock (_frameGate) { previous = _frame; seen = _frameCount; _bufferedAt = 0; }
        }
        if (VideoClock.Distrust(_player, request.Measured) && request.Measured!.PlaceOf(time) is { } place) _player.Position = (float)place;
        else _player.Time = time;
        return WaitForFrame(request, previous, seen);
    }
    private BitmapSource? WaitForFrame(Request request, byte[]? previous, int seen)
    {
        long started = Stopwatch.GetTimestamp();
        while (true)
        {
            byte[]? frame;
            int width, height;
            lock (_frameGate)
            {
                if (_frameCount == seen) Monitor.Wait(_frameGate, 50);
                (frame, width, height) = (_frameCount == seen ? null : _frame, _width, _height);
            }
            double waited = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
            // A paused player keeps repeating its picture. Only believe an unchanged one if nothing new follows although the seek has finished.
            if (frame is not null && (previous is null || !frame.AsSpan().SequenceEqual(previous) || waited > 2000
                || Volatile.Read(ref _bufferedAt) is > 0 and var buffered && Stopwatch.GetElapsedTime(buffered).TotalMilliseconds > 250)) return ToBitmap(frame, width, height);
            if (_disposed || request.Generation != _generation || waited > FrameTimeoutMs || _player!.State is VLCState.Error or VLCState.Ended) return null;
        }
    }
    private BitmapSource ToBitmap(byte[] frame, int width, int height)
    {
        // VLC reports padded sizes to the format callback and ignores non-square pixels. Correct both through the DPI: an Image then shows the right shape.
        double pixelShape = 1;
        using (var media = _player!.Media)
            foreach (var track in media?.Tracks ?? [])
                if (track.TrackType == TrackType.Video && track.Data.Video is { Width: > 0, Height: > 0 } video)
                {
                    double shape = (double)video.Width / video.Height * (video is { SarNum: > 0, SarDen: > 0 } ? (double)video.SarNum / video.SarDen : 1);
                    if (video.Orientation >= VideoOrientation.LeftTop) shape = 1 / shape; // turned by 90 degrees
                    pixelShape = shape * height / width;
                    break;
                }
        var bitmap = BitmapSource.Create(width, height, 96 / pixelShape, 96, PixelFormats.Bgr32, null, frame, width * 4);
        bitmap.Freeze();
        return bitmap;
    }
    private void Close()
    {
        if (_player is not { } player) return;
        _player = null;
        player.Stop();
        player.Dispose();
        lock (_frameGate) _frame = null;
    }

    // ---- LibVLC threads: copy and signal only, never call LibVLC here ----
    private void OnBuffering(object? sender, MediaPlayerBufferingEventArgs e) { if (e.Cache >= 100) Volatile.Write(ref _bufferedAt, Stopwatch.GetTimestamp()); }
    private uint OnFormat(ref IntPtr opaque, IntPtr chroma, ref uint width, ref uint height, ref uint pitches, ref uint lines)
    {
        if (width == 0 || height == 0) return 0;
        double scale = Math.Min(1, Math.Min((double)MaxWidth / width, (double)MaxHeight / height));
        lock (_frameGate)
        {
            _width = Math.Clamp((int)Math.Round(width * scale / 2) * 2, 2, MaxWidth);
            _height = Math.Clamp((int)Math.Round(height * scale / 2) * 2, 2, MaxHeight);
            width = (uint)_width;
            height = lines = (uint)_height;
            pitches = width * 4;
        }
        Marshal.Copy("RV32"u8.ToArray(), 0, chroma, 4);
        return 1;
    }
    private IntPtr OnLock(IntPtr opaque, IntPtr planes) { Marshal.WriteIntPtr(planes, _buffer); return IntPtr.Zero; }
    private void OnDisplay(IntPtr opaque, IntPtr picture)
    {
        lock (_frameGate)
        {
            var frame = new byte[_width * _height * 4];
            Marshal.Copy(_buffer, frame, 0, frame.Length);
            _frame = frame;
            _frameCount++;
            Monitor.PulseAll(_frameGate);
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            _pending?.Result.TrySetResult(null);
            _pending = null;
            Monitor.PulseAll(_gate);
        }
        _worker.Join(3000); // LibVLC is disposed next; a hung network drive must not keep the app open, though
    }
}
