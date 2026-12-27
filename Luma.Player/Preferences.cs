using System.IO;
using System.Text.Json;
namespace Luma;
public sealed class Preferences
{
    public int Volume { get; set; } = 75;
    public bool AutoNext { get; set; } = true;
    public bool SidebarVisible { get; set; } = true;
    public double SidebarWidth { get; set; } = 300;
    public double WindowWidth { get; set; } = 1180;
    public double WindowHeight { get; set; } = 760;
    public bool Maximized { get; set; }
    public double MiniWidth { get; set; } = 480;
    public float Speed { get; set; } = 1;
    public RepeatMode Repeat { get; set; }
    /// <summary>0 follows the screen; otherwise one of UiScale.Choices.</summary>
    public double UiScale { get; set; }
    /// <summary>"de", "en" or null for the language of Windows.</summary>
    public string? Language { get; set; }
    public bool Resume { get; set; } = true;
    /// <summary>The start screen shows the videos watched last. Where a video was stopped is remembered in any case.</summary>
    public bool History { get; set; } = true;
    /// <summary>The start screen shows the playlists.</summary>
    public bool ShowPlaylists { get; set; } = true;
    /// <summary>Ask GitHub for a newer Luma when starting (installed copies only).</summary>
    public bool CheckUpdates { get; set; } = true;
    public bool ShowRemaining { get; set; } = true;
    public SortOrder Sort { get; set; } = new(SortKey.Explorer, false);
    public EqualizerSettings? Equalizer { get; set; }
    public Dictionary<string, PlaybackBookmark> Positions { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Videos watched to the end, with the time that happened.</summary>
    public Dictionary<string, long> Finished { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>The sort Explorer last had per folder, used while no Explorer window shows it.</summary>
    public Dictionary<string, SortOrder> FolderSorts { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Playlist files used lately, the newest first.</summary>
    public List<RecentPlaylist> Playlists { get; set; } = [];
    private string? _onDisk;
    private bool _unread; // the file exists but could not be used
    private static string FilePath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LumaPlayer", "settings.json");
    public static Preferences Load(string? path = null)
    {
        try
        {
            string text;
            // A virus scanner or a backup may hold the file for a moment.
            for (int attempt = 0; ; attempt++)
                try { text = File.ReadAllText(path ?? FilePath); break; }
                catch (Exception ex) when (attempt < 10 && ex is IOException and not (FileNotFoundException or DirectoryNotFoundException) or UnauthorizedAccessException) { Thread.Sleep(50); }
            var settings = JsonSerializer.Deserialize<Preferences>(text) ?? new();
            settings._onDisk = text;
            settings.Positions = new(settings.Positions ?? [], StringComparer.OrdinalIgnoreCase);
            settings.Finished = new(settings.Finished ?? [], StringComparer.OrdinalIgnoreCase);
            settings.FolderSorts = new(settings.FolderSorts ?? [], StringComparer.OrdinalIgnoreCase);
            settings.Playlists = (settings.Playlists ?? []).Where(p => !string.IsNullOrEmpty(p?.Path)).ToList();
            settings.Sort ??= new(SortKey.Explorer, false);
            return settings;
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException) { return new(); }
        catch { return new() { _unread = true }; }
    }
    /// <summary>Returns true when the file was written; unchanged settings cost no disk access.</summary>
    public bool Save(string? path = null)
    {
        try
        {
            path ??= FilePath;
            var text = JsonSerializer.Serialize(this);
            if (text == _onDisk) return false;
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            // Keep what could not be read. While even copying fails, nothing is saved.
            if (_unread && File.Exists(path)) File.Copy(path, path + ".bak", true);
            _unread = false;
            File.WriteAllText(path + ".tmp", text);
            File.Move(path + ".tmp", path, true);
            _onDisk = text;
            return true;
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        return false;
    }
    public long ResumeTime(string path) => Positions.ContainsKey(path) ? ResumeTime(path, FileStamp.Of(path)) : 0;
    /// <summary>A replaced file loses its bookmark; an unreachable one keeps it.</summary>
    public long ResumeTime(string path, FileStamp? stamp)
    {
        if (stamp is null || !Positions.TryGetValue(path, out var mark)) return 0;
        if (stamp.Size == mark.FileSize && stamp.ModifiedTicks == mark.ModifiedTicks) return Math.Max(0, mark.Time);
        Positions.Remove(path);
        return 0;
    }
    public void Remember(string path, FileStamp? stamp, long time, long length, bool ended)
    {
        if (ended || (length > 0 && time >= length - 2000))
        {
            Positions.Remove(path);
            if (Finished.TryAdd(path, DateTime.UtcNow.Ticks) && Finished.Count > 1000) Finished.Remove(Finished.MinBy(p => p.Value).Key);
            return;
        }
        if (length <= 0) return;
        if (time < 2000) { Positions.Remove(path); return; }
        if (stamp is null || (Positions.TryGetValue(path, out var old) && old.Time == time && old.FileSize == stamp.Size && old.Hidden != History)) return;
        Positions[path] = new(time, stamp.Size, stamp.ModifiedTicks, DateTime.UtcNow.Ticks) { Length = length, Hidden = !History };
        while (Positions.Count > 300) Positions.Remove(Positions.MinBy(p => p.Value.SavedTicks).Key);
    }
    /// <summary>Watched part from 0 to 1, or null when unknown.</summary>
    public double? Progress(string path) =>
        Positions.TryGetValue(path, out var mark) && mark.Length > 0 ? Math.Clamp((double)mark.Time / mark.Length, 0, 1) : Finished.ContainsKey(path) ? 1 : null;
    public void HideHistory() { foreach (var path in Positions.Keys.ToList()) HideFromHistory(path); }
    public void HideFromHistory(string path) { if (Positions.TryGetValue(path, out var mark)) Positions[path] = mark with { Hidden = true }; }
    public void ForgetPositions() { Positions.Clear(); Finished.Clear(); }
    public void Remember(RecentPlaylist playlist)
    {
        Playlists.RemoveAll(p => string.Equals(p.Path, playlist.Path, StringComparison.OrdinalIgnoreCase));
        Playlists.Insert(0, playlist);
        if (Playlists.Count > 12) Playlists.RemoveRange(12, Playlists.Count - 12);
    }
}
/// <param name="Current">The video that played last, counted from 0; -1 when none did.</param>
public sealed record RecentPlaylist(string Path, int Count, int Current);
public sealed record PlaybackBookmark(long Time, long FileSize, long ModifiedTicks, long SavedTicks) 
{
    public long Length { get; init; }
    /// <summary>Only for going on at this place; the start screen does not show it.</summary>
    public bool Hidden { get; init; }
}
/// <summary>Size and date that identify a file's content. Reading them can take long on a network drive, so do it once per video, in the background.</summary>
public sealed record FileStamp(long Size, long ModifiedTicks)
{
    public static FileStamp? Of(string path)
    {
        try { var file = new FileInfo(path); return file.Exists ? new(file.Length, file.LastWriteTimeUtc.Ticks) : null; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { return null; }
    }
}
public enum RepeatMode { Off, Folder, File }
