using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace Luma;
/// <summary>Reads .m3u8, .m3u and VLC's .xspf, writes .m3u8. May touch slow drives: call it off the UI thread.</summary>
public static partial class PlaylistFile
{
    public const string Extension = ".m3u8";
    internal static readonly string[] Extensions = [Extension, ".m3u", ".xspf"];
    public static bool IsPlaylist(string path) => Extensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase);
    /// <summary>Something like https:// or rtsp://; "C:\" and "\\server" are files.</summary>
    public static bool IsAddress(string location) => Scheme().IsMatch(location);
    [GeneratedRegex(@"^[A-Za-z][A-Za-z0-9+.\-]+:(?=//)")] private static partial Regex Scheme();
    [GeneratedRegex("%[0-9A-Fa-f]{2}")] private static partial Regex Escaped();

    // ---- Reading ----
    /// <summary>Also finds out which files exist.</summary>
    /// <exception cref="InvalidDataException">The file is not a playlist; the message can be shown.</exception>
    public static List<PlaylistEntry> Read(string path)
    {
        path = Path.GetFullPath(path);
        var folder = Path.GetDirectoryName(path)!;
        var entries = Path.GetExtension(path).Equals(".xspf", StringComparison.OrdinalIgnoreCase) ? ReadXspf(path, folder) : ReadM3u(Decode(File.ReadAllBytes(path)), folder);
        Apply(Look(entries));
        return entries;
    }
    /// <summary>Everything written in recent years is UTF-8. Old .m3u files use the code page of the PC they come from.</summary>
    internal static string Decode(byte[] bytes)
    {
        if (bytes.AsSpan().StartsWith((byte[])[0xFF, 0xFE])) return Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2);
        if (bytes.AsSpan().StartsWith((byte[])[0xFE, 0xFF])) return Encoding.BigEndianUnicode.GetString(bytes, 2, bytes.Length - 2);
        int start = bytes.AsSpan().StartsWith((byte[])[0xEF, 0xBB, 0xBF]) ? 3 : 0;
        try { return new UTF8Encoding(false, true).GetString(bytes, start, bytes.Length - start); }
        catch (DecoderFallbackException) { return CodePagesEncodingProvider.Instance.GetEncoding(CultureInfo.InstalledUICulture.TextInfo.ANSICodePage is > 0 and not 65001 and var page ? page : 1252)!.GetString(bytes); }
    }
    internal static List<PlaylistEntry> ReadM3u(string text, string folder)
    {
        var entries = new List<PlaylistEntry>();
        var extra = new List<string>();
        string? title = null;
        long length = 0;
        foreach (var raw in text.Split('\n', '\r'))
        {
            var line = raw.Trim();
            if (line.Length == 0) continue;
            if (line[0] != '#')
            {
                entries.Add(new(Locate(line, folder)) { Title = title, Length = length, Extra = [.. extra] });
                (title, length) = (null, 0);
                extra.Clear();
            }
            else if (line.StartsWith("#EXT-X-TARGETDURATION", StringComparison.OrdinalIgnoreCase) || line.StartsWith("#EXT-X-STREAM-INF", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException(Loc.T("This file describes an internet stream, not a list of videos.", "Diese Datei beschreibt einen Internet-Stream und keine Liste von Videos."));
            else if (line.StartsWith("#EXTINF:", StringComparison.OrdinalIgnoreCase))
            {
                // "#EXTINF:123,Title"; some programs put attributes between the seconds and the comma.
                var info = line[8..];
                int comma = Comma(info);
                var seconds = (comma < 0 ? info : info[..comma]).Split(' ')[0];
                length = double.TryParse(seconds, NumberStyles.Float, CultureInfo.InvariantCulture, out var s) && s is > 0 and < 10_000_000 ? (long)(s * 1000) : 0;
                title = comma >= 0 && info[(comma + 1)..].Trim() is { Length: > 0 } rest ? rest : null;
            }
            else if (!line.StartsWith("#EXTM3U", StringComparison.OrdinalIgnoreCase)) extra.Add(line);
        }
        return entries;
        static int Comma(string info)
        {
            bool quoted = false;
            for (int i = 0; i < info.Length; i++) { if (info[i] == '"') quoted = !quoted; else if (info[i] == ',' && !quoted) return i; }
            return info.IndexOf(',');
        }
    }
    private static List<PlaylistEntry> ReadXspf(string path, string folder)
    {
        try
        {
            using var reader = XmlReader.Create(path, new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore, XmlResolver = null });
            var entries = new List<PlaylistEntry>();
            foreach (var track in XDocument.Load(reader).Descendants().Where(e => e.Name.LocalName == "track"))
            {
                string? Value(string name) => track.Elements().FirstOrDefault(e => e.Name.LocalName == name)?.Value.Trim() is { Length: > 0 } value ? value : null;
                if (Value("location") is { } location)
                    entries.Add(new(Locate(location, folder)) { Title = Value("title"), Length = long.TryParse(Value("duration"), out var ms) && ms > 0 ? ms : 0 });
            }
            return entries;
        }
        catch (XmlException) { throw new InvalidDataException(Loc.T("This is not a playlist, or it is damaged.", "Das ist keine Playlist, oder sie ist beschädigt.")); }
    }
    /// <summary>A line of a playlist as a full path, or unchanged when it is the address of something else.</summary>
    internal static string Locate(string line, string folder)
    {
        if (line.StartsWith("file:", StringComparison.OrdinalIgnoreCase)) return FromFileUri(line) is var file && Path.IsPathFullyQualified(file) ? Full(file, folder) : line;
        if (IsAddress(line)) return line;
        if (line.Length > 1 && line[1] == ':' || line.StartsWith(@"\\")) return Full(line, folder);
        // VLC writes and reads relative lines like parts of a web address ("My%20film.mp4"), most other programs as plain names. The file on disk decides.
        var plain = Full(line, folder);
        if (!Escaped().IsMatch(line) || File.Exists(plain)) return plain;
        return Full(Uri.UnescapeDataString(line), folder);
    }
    private static string Full(string path, string folder)
    {
        try { return Path.GetFullPath(path.Replace('/', '\\'), folder); }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { return path; }
    }
    /// <summary>Not through Uri.LocalPath: that would cut names at an unescaped "#", which many programs write.</summary>
    private static string FromFileUri(string uri)
    {
        var rest = Uri.UnescapeDataString(uri[5..]).Replace('/', '\\');
        if (!rest.StartsWith(@"\\")) return rest.TrimStart('\\'); // file:/C:/…
        rest = rest[2..];
        if (rest.StartsWith(@"localhost\", StringComparison.OrdinalIgnoreCase)) rest = rest[9..];
        if (rest.StartsWith(@"\\")) return @"\\" + rest.TrimStart('\\'); // file:////server/share
        if (rest.StartsWith('\\')) return rest.TrimStart('\\');          // file:///C:/…
        return rest.Length > 1 && rest[1] == ':' ? rest : @"\\" + rest;  // file://server/share
    }

    // ---- Writing ----
    public static void Write(string path, IReadOnlyList<PlaylistEntry> entries)
    {
        path = Path.GetFullPath(path);
        // The same name in the same folder, so that an interrupted write never leaves half a playlist.
        var temporary = path + ".tmp";
        File.WriteAllText(temporary, Text(entries, Path.GetDirectoryName(path)!), new UTF8Encoding(false));
        try { File.Move(temporary, path, true); }
        catch { try { File.Delete(temporary); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { } throw; }
    }
    internal static string Text(IReadOnlyList<PlaylistEntry> entries, string folder)
    {
        var text = new StringBuilder("#EXTM3U\r\n");
        foreach (var entry in entries)
        {
            long seconds = entry.Length > 0 ? Math.Max(1, (entry.Length + 500) / 1000) : -1;
            text.Append(CultureInfo.InvariantCulture, $"#EXTINF:{seconds},{(entry.Title ?? entry.Name).ReplaceLineEndings(" ")}\r\n");
            foreach (var line in entry.Extra) text.Append(line).Append("\r\n");
            text.Append(entry.IsLocal ? Line(entry.Location, folder) : entry.Location).Append("\r\n");
        }
        return text.ToString();
    }
    /// <summary>Files below the playlist are named relative to it, so that a folder can be moved as a whole.</summary>
    private static string Line(string file, string folder)
    {
        folder = folder.TrimEnd('\\') + '\\';
        if (!file.StartsWith(folder, StringComparison.OrdinalIgnoreCase)) return file;
        var relative = file[folder.Length..].Replace('\\', '/');
        // VLC would cut a relative name at "#" and decode "%20"; a plain name must not begin with "#" or a space either.
        return relative.IndexOfAny(['#', '%']) >= 0 || relative[0] == ' ' ? string.Join('/', relative.Split('/').Select(Uri.EscapeDataString)) : relative;
    }

    // ---- Files on disk ----
    /// <summary>Which files exist, with size and date. A server or drive that does not answer is asked only once. Changes nothing: entries in use belong to the UI thread.</summary>
    public static IReadOnlyList<(PlaylistEntry Entry, VideoFile? File)> Look(IReadOnlyList<PlaylistEntry> entries)
    {
        var found = new System.Collections.Concurrent.ConcurrentBag<(PlaylistEntry, VideoFile?)>();
        foreach (var drive in entries.Where(e => e.IsLocal).GroupBy(e => Path.GetPathRoot(e.Location) ?? "", StringComparer.OrdinalIgnoreCase))
        {
            bool reachable = Directory.Exists(drive.Key);
            Parallel.ForEach(drive, new ParallelOptions { MaxDegreeOfParallelism = 8 }, entry =>
            {
                FileInfo? info = null;
                try { if (reachable) info = new FileInfo(entry.Location); } catch (Exception ex) when (ex is ArgumentException or NotSupportedException or IOException) { }
                try { found.Add((entry, info?.Exists == true ? FolderQueue.Describe(info) : null)); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { found.Add((entry, null)); }
            });
        }
        return [.. found];
    }
    /// <summary>True when something changed.</summary>
    public static bool Apply(IReadOnlyList<(PlaylistEntry Entry, VideoFile? File)> found)
    {
        bool changed = false;
        foreach (var (entry, file) in found)
        {
            if (entry.Missing != file is null) { entry.Missing = file is null; changed = true; }
            // The path stays as the playlist has it; only the details are taken over.
            if (file is not null && entry.File is var old && (old.Size != file.Size || old.Modified != file.Modified)) { entry.File = file with { Path = entry.Location }; changed = true; }
        }
        return changed;
    }
}
