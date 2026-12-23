using System.Collections.Concurrent;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Luma;
/// <summary>Video thumbnails from Windows' own cache, the same pictures Explorer shows.</summary>
public static class ShellThumbnails
{
    private const long MemoryLimit = 64L << 20;
    private readonly record struct Key(string Path, int Width, long Modified, long Size);
    private sealed record Request(string Path, int Width, CancellationToken Cancel, TaskCompletionSource<BitmapSource?> Result);

    private static readonly BlockingCollection<Request> Queue = [];
    private static readonly Dictionary<Key, LinkedListNode<(Key Key, BitmapSource? Image)>> Cache = [];
    private static readonly LinkedList<(Key Key, BitmapSource? Image)> Recent = [];
    private static long _used;

    static ShellThumbnails()
    {
        // Own STA threads: shell extensions expect them, and WPF would tie a hidden window to every pool thread it saw.
        for (var i = 0; i < 3; i++)
        {
            var thread = new Thread(Work) { IsBackground = true, Name = "Thumbnails", Priority = ThreadPriority.BelowNormal };
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
        }
    }

    /// <summary>
    /// The picture is frozen and fits into a square of <paramref name="pixelWidth"/> physical pixels.
    /// Null when Windows has no thumbnail or the request was cancelled; never throws.
    /// </summary>
    public static Task<BitmapSource?> GetAsync(string path, int pixelWidth, CancellationToken ct)
    {
        if (ct.IsCancellationRequested) return Task.FromResult<BitmapSource?>(null);
        var request = new Request(path, Math.Clamp(pixelWidth, 16, 1024), ct, new(TaskCreationOptions.RunContinuationsAsynchronously));
        Queue.Add(request, CancellationToken.None);
        return request.Result.Task;
    }

    private static void Work()
    {
        foreach (var request in Queue.GetConsumingEnumerable())
        {
            BitmapSource? image = null;
            try { if (!request.Cancel.IsCancellationRequested) image = Load(request); }
            catch { }   // deleted file, faulty thumbnail handler, ...
            request.Result.SetResult(image);
        }
    }

    private static BitmapSource? Load(Request request)
    {
        var info = new FileInfo(request.Path);
        if (!info.Exists) return null;
        var key = new Key(request.Path, request.Width, info.LastWriteTimeUtc.Ticks, info.Length);
        lock (Cache)
            if (Cache.TryGetValue(key, out var hit)) { Recent.Remove(hit); Recent.AddFirst(hit); return hit.Value.Image; }

        const int thumbnailOnly = 8, extractionPending = unchecked((int)0x8004B205), pending = unchecked((int)0x8000000A);
        var factory = Shell.Item<IShellItemImageFactory>(request.Path);
        if (factory is null) return null;
        BitmapSource? image = null;
        nint bitmap = 0;
        try
        {
            var result = factory.GetImage((long)request.Width << 32 | (uint)request.Width, thumbnailOnly, out bitmap);
            if (result is extractionPending or pending) return null;   // ask again next time
            if (result >= 0 && bitmap != 0) image = Copy(bitmap);
        }
        finally
        {
            if (bitmap != 0) DeleteObject(bitmap);
            Shell.Release(factory);
        }
        Remember(key, image);
        return image;
    }

    // Bgr32 also discards the alpha channel, which some video handlers leave at zero (= invisible).
    private static BitmapSource Copy(nint bitmap)
    {
        var source = new FormatConvertedBitmap(Imaging.CreateBitmapSourceFromHBitmap(bitmap, 0, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions()), PixelFormats.Bgr32, null, 0);
        var stride = source.PixelWidth * 4;
        var pixels = new byte[stride * source.PixelHeight];
        source.CopyPixels(pixels, stride, 0);
        var copy = BitmapSource.Create(source.PixelWidth, source.PixelHeight, 96, 96, PixelFormats.Bgr32, null, pixels, stride);
        copy.Freeze();
        return copy;
    }

    private static void Remember(Key key, BitmapSource? image)
    {
        lock (Cache)
        {
            if (Cache.ContainsKey(key)) return;
            Cache[key] = Recent.AddFirst((key, image));
            _used += Cost(image);
            while (_used > MemoryLimit && Recent.Last is { } oldest)
            {
                Recent.RemoveLast();
                Cache.Remove(oldest.Value.Key);
                _used -= Cost(oldest.Value.Image);
            }
        }
        static long Cost(BitmapSource? image) => 512 + (image is null ? 0 : 4L * image.PixelWidth * image.PixelHeight);
    }

    [DllImport("gdi32.dll")] private static extern bool DeleteObject(nint handle);
}