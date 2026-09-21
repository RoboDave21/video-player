using System.IO;
using System.Text.Json;
namespace Luma;
public sealed class Preferences
{
    public int Volume { get; set; } = 75;
    public bool AutoNext { get; set; } = true;
    public bool SidebarVisible { get; set; } = true;
    public double WindowWidth { get; set; } = 1180;
    public double WindowHeight { get; set; } = 760;
    public bool Maximized { get; set; }
    public float Speed { get; set; } = 1;
    public RepeatMode Repeat { get; set; }
    public Dictionary<string, PlaybackBookmark> Positions { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    private static string FilePath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LumaPlayer", "settings.json");
    public static Preferences Load(string? path = null)
    {
        try
        {
            var settings = JsonSerializer.Deserialize<Preferences>(File.ReadAllText(path ?? FilePath)) ?? new();
            settings.Positions = new(settings.Positions ?? [], StringComparer.OrdinalIgnoreCase);
            return settings;
        }
        catch { return new(); }
    }
    public void Save(string? path = null)
    {
        try
        {
            path ??= FilePath;
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path + ".tmp", JsonSerializer.Serialize(this));
            File.Move(path + ".tmp", path, true);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
    public long ResumeTime(string path)
    {
        if (!Positions.TryGetValue(path, out var mark)) return 0;
        try
        {
            var file = new FileInfo(path);
            if (file.Length == mark.FileSize && file.LastWriteTimeUtc.Ticks == mark.ModifiedTicks)
                return Math.Max(0, mark.Time);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        Positions.Remove(path);
        return 0;
    }
    public void Remember(string path, long time, long length, bool ended)
    {
        if (ended || (length > 0 && time >= length - 2000)) { Positions.Remove(path); return; }
        if (length <= 0) return;
        if (time < 2000) { Positions.Remove(path); return; }
        try
        {
            var file = new FileInfo(path);
            Positions[path] = new(time, file.Length, file.LastWriteTimeUtc.Ticks, DateTime.UtcNow.Ticks);
            foreach (var old in Positions.OrderByDescending(p => p.Value.SavedTicks).Skip(300).Select(p => p.Key).ToArray()) Positions.Remove(old);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
public sealed record PlaybackBookmark(long Time, long FileSize, long ModifiedTicks, long SavedTicks);
public enum RepeatMode { Off, Folder, File }
