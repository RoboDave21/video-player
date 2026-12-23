using System.Collections.Concurrent;
using System.IO;

namespace Luma;
/// <summary>Video lengths from the Windows property store (Explorer's "Length" column).</summary>
internal static class MediaDurations
{
    private static readonly ConcurrentDictionary<(string Path, long Size, DateTime Modified), TimeSpan?> Known = new();

    /// <summary>True when <see cref="Fill"/> would not have to open a file.</summary>
    public static bool AllKnown(IEnumerable<VideoFile> files) => files.All(f => f.Duration is not null || Known.ContainsKey((f.Path, f.Size, f.Modified)));
    public static List<VideoFile> Fill(IEnumerable<VideoFile> files)
    {
        var list = files.ToArray();
        if (Known.Count > 10_000) Known.Clear();
        // Usually runs while a video from the same drive is playing, so leave it some room.
        Parallel.For(0, list.Length, new ParallelOptions { MaxDegreeOfParallelism = 3 }, i =>
        {
            var file = list[i];
            if (file.Duration is null)
                list[i] = file with { Duration = Known.GetOrAdd((file.Path, file.Size, file.Modified), key => Read(key.Path)) };
        });
        return [.. list];
    }

    private static TimeSpan? Read(string path)
    {
        const FileAttributes onlineOnly = FileAttributes.Offline | (FileAttributes)0x400000;   // RECALL_ON_DATA_ACCESS: reading would download it
        IShellItem2? item = null;
        try
        {
            if ((File.GetAttributes(path) & onlineOnly) != 0) return null;
            item = Shell.Item<IShellItem2>(path);
            return item is not null && item.GetUInt64(PropertyKey.Duration, out var ticks) >= 0 && ticks is > 0 and < long.MaxValue
                ? TimeSpan.FromTicks((long)ticks) : null;
        }
        catch { return null; }   // a faulty codec or property handler must not cost the whole list
        finally { Shell.Release(item); }
    }
}