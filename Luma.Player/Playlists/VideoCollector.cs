using System.IO;

namespace Luma;
/// <summary>Turns files and folders dropped on the playlist into videos, in the order their folder has in Luma.</summary>
internal static class VideoCollector
{
    /// <summary>A whole drive dropped by mistake must not fill the list endlessly.</summary>
    internal const int Limit = 5000;
    /// <summary>Folders include their subfolders, playlist files the videos they name. Touches the disk: call it off the UI thread.</summary>
    /// <param name="any">Also take files without a known video extension, because they were picked one by one.</param>
    public static List<PlaylistEntry> Collect(IReadOnlyList<string> paths, Func<string, FolderListing> read, bool any = false)
    {
        var files = new List<string>();
        var result = new List<PlaylistEntry>();
        // Explorer puts the file that was grabbed first, whatever its place in the folder is.
        void AddFiles()
        {
            foreach (var folder in files.GroupBy(f => Path.GetDirectoryName(f)!, StringComparer.OrdinalIgnoreCase))
            {
                IReadOnlyList<VideoFile> listing = [];
                if (folder.Skip(1).Any()) try { listing = read(folder.Key).Files; } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
                var places = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                foreach (var file in listing) places.TryAdd(file.Path, places.Count);
                foreach (var file in folder.OrderBy(f => places.GetValueOrDefault(f, int.MaxValue)))
                {
                    FileInfo? info = null;
                    try { info = new FileInfo(file); } catch (Exception ex) when (ex is ArgumentException or NotSupportedException or IOException) { }
                    if (info?.Exists == true) result.Add(new(file) { File = FolderQueue.Describe(info) with { Path = file } });
                }
            }
            files.Clear();
        }
        foreach (var path in paths.Select(Path.GetFullPath))
        {
            if (result.Count >= Limit) break;
            if (Directory.Exists(path)) { AddFiles(); AddFolder(path, result, read); }
            else if (PlaylistFile.IsPlaylist(path)) { AddFiles(); result.AddRange(PlaylistFile.Read(path)); }
            else if (any || FolderQueue.IsVideo(path)) files.Add(path);
        }
        AddFiles();
        return result;
    }
    private static void AddFolder(string folder, List<PlaylistEntry> result, Func<string, FolderListing> read)
    {
        if (result.Count >= Limit) return;
        try { result.AddRange(read(folder).Files.Take(Limit - result.Count).Select(f => new PlaylistEntry(f.Path) { File = f })); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return; }
        var folders = new List<string>();
        // Links to other folders could lead in circles.
        try { folders = Directory.EnumerateDirectories(folder, "*", new EnumerationOptions { AttributesToSkip = FileAttributes.ReparsePoint | FileAttributes.Hidden | FileAttributes.System }).ToList(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        folders.Sort((a, b) => FolderQueue.CompareText(Path.GetFileName(a), Path.GetFileName(b)));
        foreach (var child in folders) AddFolder(child, result, read);
    }
}
