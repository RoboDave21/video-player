using System.IO;
using System.Runtime.InteropServices;

namespace Luma;
public sealed record VideoFile(string Path)
{
    public string Name => System.IO.Path.GetFileNameWithoutExtension(Path);
    public string Extension => System.IO.Path.GetExtension(Path).TrimStart('.').ToUpperInvariant();
}
public static class FolderQueue
{
    private static readonly HashSet<string> Extensions = new(StringComparer.OrdinalIgnoreCase)
    { ".mp4", ".mkv", ".avi", ".mov", ".wmv", ".webm", ".m4v", ".mpg", ".mpeg", ".ts", ".mts", ".m2ts", ".vob", ".flv", ".ogv", ".3gp", ".m2v", ".divx", ".asf" };
    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)]
    private static extern int StrCmpLogicalW(string left, string right);
    public static bool IsVideo(string path) => Extensions.Contains(System.IO.Path.GetExtension(path));
    public static List<VideoFile> Read(string selected)
    {
        selected = System.IO.Path.GetFullPath(selected);
        if (!File.Exists(selected)) throw new FileNotFoundException("This video has moved or is no longer available.", selected);
        var files = Directory.EnumerateFiles(System.IO.Path.GetDirectoryName(selected)!)
            .Where(p => IsVideo(p) || string.Equals(p, selected, StringComparison.OrdinalIgnoreCase))
            .Select(p => new VideoFile(p)).ToList();
        files.Sort((a, b) =>
        {
            var result = StrCmpLogicalW(System.IO.Path.GetFileName(a.Path), System.IO.Path.GetFileName(b.Path));
            return result == 0 ? StringComparer.OrdinalIgnoreCase.Compare(a.Path, b.Path) : result;
        });
        return files;
    }
}
