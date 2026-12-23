using System.IO;
using System.Text.Json;

namespace Luma;
/// <summary>The playlist as it was when Luma was closed, with or without a file of its own. Kept next to the settings, so nothing has to be saved before closing.</summary>
internal sealed class PlaylistSession
{
    public string? Path { get; set; }
    public bool Unsaved { get; set; }
    /// <summary>Last change of the file, to notice that another program has changed it.</summary>
    public long FileTicks { get; set; }
    /// <summary>The video that played last, or -1.</summary>
    public int Current { get; set; } = -1;
    /// <summary>It was playing when Luma restarted for an update.</summary>
    public bool Continue { get; set; }
    public List<Line> Entries { get; set; } = [];
    public sealed record Line(string Location, string? Title, long Length, IReadOnlyList<string>? Extra);

    public static PlaylistSession Of(Playlist playlist, int current, long fileTicks) => new()
    {
        Path = playlist.Path, Unsaved = playlist.Unsaved, Current = current, FileTicks = fileTicks,
        Entries = playlist.Entries.Select(e => new Line(e.Location, e.Title, e.Length, e.Extra.Count > 0 ? e.Extra : null)).ToList()
    };
    public List<PlaylistEntry> ToEntries() => Entries.Where(e => !string.IsNullOrEmpty(e?.Location)).Select(e => new PlaylistEntry(e.Location) { Title = e.Title, Length = e.Length, Extra = e.Extra ?? [] }).ToList();

    /// <summary>Null when there is none. What cannot be read is kept as a copy instead of being overwritten.</summary>
    public static PlaylistSession? Load(string file)
    {
        for (int attempt = 0; ; attempt++)
        {
            try { return JsonSerializer.Deserialize<PlaylistSession>(File.ReadAllText(file)); }
            catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException) { return null; }
            catch (Exception ex) when (attempt < 10 && ex is IOException or UnauthorizedAccessException) { Thread.Sleep(50); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            {
                try { File.Copy(file, file + ".bak", true); } catch (Exception copy) when (copy is IOException or UnauthorizedAccessException) { }
                return null;
            }
        }
    }
    public bool Save(string file, ref string? written)
    {
        var text = JsonSerializer.Serialize(this);
        if (text == written) return true;
        try
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(file)!);
            File.WriteAllText(file + ".tmp", text);
            File.Move(file + ".tmp", file, true);
            written = text;
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }
}
