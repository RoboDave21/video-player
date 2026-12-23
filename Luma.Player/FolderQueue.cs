using System.IO;
using System.Runtime.InteropServices;
using IOPath = System.IO.Path;

namespace Luma;
public enum SortKey { Explorer, Name, DateModified, DateCreated, Size, Type, Duration }
public sealed record SortOrder(SortKey Key, bool Descending);
public sealed record VideoFile(string Path)
{
    public string Name => IOPath.GetFileNameWithoutExtension(Path);
    public string Extension => IOPath.GetExtension(Path).TrimStart('.').ToUpperInvariant();
    public long Size { get; init; }
    public DateTime Modified { get; init; }
    public DateTime Created { get; init; }
    /// <summary>Only filled in when the list was sorted by duration; reading it means opening every file.</summary>
    public TimeSpan? Duration { get; init; }
}
/// <param name="Incomplete">Sorted by name for now, because the lengths needed for <paramref name="Applied"/> have not been read yet.</param>
public sealed record FolderListing(IReadOnlyList<VideoFile> Files, SortOrder Applied, bool FromExplorer, bool Incomplete = false);
public static class FolderQueue
{
    internal static readonly string[] Extensions =
    [ ".mp4", ".mkv", ".avi", ".mov", ".wmv", ".webm", ".m4v", ".mpg", ".mpeg", ".ts", ".mts", ".m2ts", ".vob", ".flv", ".ogv", ".3gp", ".m2v", ".divx", ".asf" ];
    private static readonly SortOrder ByName = new(SortKey.Name, false);

    public static string DialogFilter =>
        $"{Loc.T("Videos and playlists", "Videos und Playlists")}|{string.Join(';', Extensions.Concat(PlaylistFile.Extensions).Select(e => "*" + e))}|{AddFilter}";
    public static string AddFilter =>
        $"{Loc.T("Videos", "Videos")}|{string.Join(';', Extensions.Select(e => "*" + e))}|{Loc.T("All files", "Alle Dateien")}|*.*";
    public static bool IsVideo(string path) => Extensions.Contains(IOPath.GetExtension(path), StringComparer.OrdinalIgnoreCase);

    /// <summary>Lists the videos next to <paramref name="selected"/>. May touch slow drives: call it off the UI thread.</summary>
    /// <param name="quick">Do not open every file to sort by length; the listing is then marked as incomplete.</param>
    public static FolderListing Read(string selected, SortOrder requested, SortOrder? remembered = null, bool quick = false)
    {
        selected = IOPath.GetFullPath(selected);
        if (!File.Exists(selected))
            throw new FileNotFoundException(Loc.T("This video has moved or is no longer available.", "Dieses Video wurde verschoben oder ist nicht mehr verfügbar."), selected);
        var folder = IOPath.GetDirectoryName(selected)!;
        return Order(folder, List(folder, selected), requested, remembered, quick);
    }
    /// <summary>All videos of a folder, perhaps none.</summary>
    public static FolderListing ReadFolder(string folder, SortOrder requested, SortOrder? remembered = null, bool quick = false)
    {
        folder = IOPath.GetFullPath(folder);
        if (!Directory.Exists(folder)) throw new DirectoryNotFoundException(Loc.T("This folder has moved or is no longer available.", "Dieser Ordner wurde verschoben oder ist nicht mehr verfügbar."));
        return Order(folder, List(folder, null), requested, remembered, quick);
    }
    private static FolderListing Order(string folder, List<VideoFile> files, SortOrder requested, SortOrder? remembered, bool quick)
    {
        if (requested.Key != SortKey.Explorer) return Ordered(files, requested, quick);
        if (ExplorerView.Find(folder) is { } view) return Arrange(files, view, quick);
        return Ordered(files, remembered is { Key: not SortKey.Explorer } ? remembered : ByName, quick);
    }
    private static FolderListing Ordered(List<VideoFile> files, SortOrder order, bool quick)
    {
        bool later = quick && order.Key == SortKey.Duration && !MediaDurations.AllKnown(files);
        return new(Sort(files, later ? ByName : order), order, false, later);
    }

    public static List<VideoFile> Sort(IEnumerable<VideoFile> files, SortOrder order)
    {
        Comparison<VideoFile> compare = order.Key switch
        {
            SortKey.DateModified => (a, b) => a.Modified.CompareTo(b.Modified),
            SortKey.DateCreated => (a, b) => a.Created.CompareTo(b.Created),
            SortKey.Size => (a, b) => a.Size.CompareTo(b.Size),
            SortKey.Type => (a, b) => StrCmpLogicalW(FileTypes.Describe(a.Path), FileTypes.Describe(b.Path)),
            SortKey.Duration => (a, b) => Nullable.Compare(a.Duration, b.Duration),
            _ => CompareNames
        };
        var list = order.Key == SortKey.Duration ? MediaDurations.Fill(files) : files.ToList();
        list.Sort((a, b) =>
        {
            if (order.Key == SortKey.Duration && a.Duration.HasValue != b.Duration.HasValue) return a.Duration.HasValue ? -1 : 1;
            var result = compare(a, b);
            if (result != 0) return order.Descending ? -result : result;
            result = CompareNames(a, b);
            return result != 0 ? result : string.CompareOrdinal(a.Path, b.Path);
        });
        return list;
    }

    private static List<VideoFile> List(string folder, string? selected)
    {
        var files = new List<VideoFile>();
        try
        {
            // The FileInfo objects carry size and dates from the directory listing itself, so there is no extra call per file.
            foreach (var info in new DirectoryInfo(folder).EnumerateFiles())
                if (IsVideo(info.Name) || IsSelected(info.FullName)) files.Add(Describe(info));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }   // still play the one file that was opened
        if (selected is not null && !files.Exists(f => IsSelected(f.Path))) files.Add(Describe(new FileInfo(selected)));
        return files;

        bool IsSelected(string path) => string.Equals(path, selected, StringComparison.OrdinalIgnoreCase);
    }
    internal static VideoFile Describe(FileInfo info) => info.Exists
        ? new(info.FullName) { Size = info.Length, Modified = info.LastWriteTime, Created = info.CreationTime }
        : new(info.FullName);

    private static FolderListing Arrange(List<VideoFile> files, ExplorerView view, bool quick)
    {
        var hidden = files.ToDictionary(f => IOPath.GetFileName(f.Path), StringComparer.Ordinal);
        var shown = new List<VideoFile>(files.Count);
        foreach (var name in view.Names) if (hidden.Remove(name, out var file)) shown.Add(file);
        var applied = view.Exact ? new SortOrder(view.Key, view.Descending) : Guess(shown, new(view.Key, view.Descending));
        if (shown.Count == 0) return Ordered(files, applied, quick);
        var rest = Ordered([.. hidden.Values], applied, quick);
        return new([.. shown, .. rest.Files], applied, true, rest.Incomplete);
    }

    // Explorer sorts by a column Luma has no equivalent for: name the own sort that gives the same result, if there is one.
    private static SortOrder Guess(List<VideoFile> shown, SortOrder fallback)
    {
        SortKey[] keys = [fallback.Key, SortKey.DateModified, SortKey.DateCreated, SortKey.Name, SortKey.Size, SortKey.Type];
        return keys.SelectMany(k => new[] { new SortOrder(k, fallback.Descending), new SortOrder(k, !fallback.Descending) })
            .FirstOrDefault(o => Sort(shown, o).SequenceEqual(shown), fallback);
    }

    /// <summary>Like Explorer: "2" comes before "10".</summary>
    internal static int CompareText(string a, string b) => StrCmpLogicalW(a, b);
    private static int CompareNames(VideoFile a, VideoFile b) => StrCmpLogicalW(IOPath.GetFileName(a.Path), IOPath.GetFileName(b.Path));
    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)]
    private static extern int StrCmpLogicalW(string left, string right);
}