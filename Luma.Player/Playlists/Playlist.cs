using System.IO;

namespace Luma;
/// <summary>One line of a playlist. Identity counts, not the path: the same video may be in a playlist twice.</summary>
public sealed class PlaylistEntry(string location)
{
    /// <summary>The full path of a file, or an address such as https://… that Luma keeps but does not play.</summary>
    public string Location { get; } = location;
    public bool IsLocal { get; } = !PlaylistFile.IsAddress(location);
    /// <summary>The title from a playlist file; written back when saving.</summary>
    public string? Title { get; init; }
    /// <summary>Lines of an .m3u8 file that Luma does not know, for example VLC's options for this video. They are written back.</summary>
    public IReadOnlyList<string> Extra { get; init; } = [];
    /// <summary>In milliseconds; 0 when unknown.</summary>
    public long Length { get; set; }
    /// <summary>The file was not there when Luma last looked.</summary>
    public bool Missing { get; set; }
    public VideoFile File { get; set; } = new(location);
    public bool Playable => IsLocal && !Missing;
    public string Name => IsLocal ? File.Name : Title is { Length: > 0 } title ? title : Location;
}
public enum PlaylistEdit { Add, Remove, Clear, Move, Sort }

/// <summary>The user's own list of videos. It only holds the list; MainWindow decides what plays. UI thread only.</summary>
public sealed class Playlist
{
    private List<PlaylistEntry> _entries = [];
    /// <summary>What the file on disk holds; null when that is unknown, for example after a restart with unsaved changes.</summary>
    private PlaylistEntry[]? _saved = [];
    private readonly List<(PlaylistEdit Kind, PlaylistEntry[] Before)> _undo = [];
    /// <summary>Raised after every change, with the entries there were before.</summary>
    public event Action<IReadOnlyList<PlaylistEntry>>? Changed;
    public IReadOnlyList<PlaylistEntry> Entries => _entries;
    public IReadOnlyList<VideoFile> Files { get; private set; } = [];
    /// <summary>The file it was opened from or saved to.</summary>
    public string? Path { get; private set; }
    public string Name => Path is null ? Loc.T("New playlist", "Neue Playlist") : System.IO.Path.GetFileNameWithoutExtension(Path);
    /// <summary>True while something would be lost by replacing this playlist.</summary>
    public bool Unsaved => Path is null ? _entries.Count > 0 : _saved is null || !_saved.SequenceEqual(_entries);
    public PlaylistEdit? Undoable => _undo.Count > 0 ? _undo[^1].Kind : null;

    public int IndexOf(PlaylistEntry? entry) => entry is null ? -1 : _entries.IndexOf(entry);
    public bool Contains(string path) => _entries.Exists(e => string.Equals(e.Location, path, StringComparison.OrdinalIgnoreCase));

    /// <summary>Another playlist, or an empty new one when <paramref name="path"/> is null.</summary>
    /// <param name="unsaved">The entries differ from the file, as they did when Luma was closed.</param>
    public void Load(string? path, IEnumerable<PlaylistEntry> entries, bool unsaved = false)
    {
        var before = _entries;
        _undo.Clear();
        (Path, _entries) = (path, entries.ToList());
        _saved = unsaved ? null : [.. _entries];
        Report(before);
    }
    public void Saved(string path, IReadOnlyList<PlaylistEntry> written) { (Path, _saved) = (path, [.. written]); Report(_entries); }

    public void Insert(int index, IReadOnlyCollection<PlaylistEntry> entries)
    {
        if (entries.Count == 0) return;
        Edit(PlaylistEdit.Add, list => list.InsertRange(Math.Clamp(index, 0, list.Count), entries));
    }
    public void Remove(IReadOnlyCollection<PlaylistEntry> entries)
    {
        if (entries.Count == 0) return;
        var gone = entries.ToHashSet();
        Edit(PlaylistEdit.Remove, list => list.RemoveAll(gone.Contains));
    }
    public void Clear() { if (_entries.Count > 0) Edit(PlaylistEdit.Clear, list => list.Clear()); }
    /// <summary>Puts the entries, in the order they have, in front of the one that is at <paramref name="index"/> now.</summary>
    public void Move(IReadOnlyCollection<PlaylistEntry> entries, int index)
    {
        var moving = entries.ToHashSet();
        var after = _entries.Where(e => !moving.Contains(e)).ToList();
        after.InsertRange(_entries.Take(index).Count(e => !moving.Contains(e)), _entries.Where(moving.Contains));
        if (!after.SequenceEqual(_entries)) Edit(PlaylistEdit.Move, list => { list.Clear(); list.AddRange(after); });
    }
    /// <summary>One place up or down. False when they are already at the end.</summary>
    /// <param name="shown">What a filter leaves visible; the others are passed over.</param>
    public bool Step(IReadOnlyCollection<PlaylistEntry> entries, int direction, IReadOnlyList<PlaylistEntry>? shown = null)
    {
        var list = (shown ?? _entries).ToList();
        var places = entries.Select(e => list.IndexOf(e)).Where(i => i >= 0).ToList();
        if (places.Count == 0) return false;
        int neighbour = direction < 0 ? places.Min() - 1 : places.Max() + 1;
        if (neighbour < 0 || neighbour >= list.Count) return false;
        Move(entries, IndexOf(list[neighbour]) + (direction < 0 ? 0 : 1));
        return true;
    }
    public void SortByName()
    {
        var sorted = _entries.OrderBy(e => e, Comparer<PlaylistEntry>.Create((a, b) => FolderQueue.CompareText(a.Name, b.Name))).ToList();
        if (!sorted.SequenceEqual(_entries)) Edit(PlaylistEdit.Sort, list => { list.Clear(); list.AddRange(sorted); });
    }
    public bool Undo()
    {
        if (_undo.Count == 0) return false;
        var before = _entries;
        _entries = [.. _undo[^1].Before];
        _undo.RemoveAt(_undo.Count - 1);
        Report(before);
        return true;
    }
    /// <summary>File details such as size or date were read; the list itself is the same.</summary>
    public void RefreshFiles() => Files = _entries.Select(e => e.File).ToList();

    private void Edit(PlaylistEdit kind, Action<List<PlaylistEntry>> change)
    {
        var before = _entries;
        _undo.Add((kind, [.. before]));
        if (_undo.Count > 50) _undo.RemoveAt(0);
        _entries = [.. before];
        change(_entries);
        Report(before);
    }
    private void Report(IReadOnlyList<PlaylistEntry> before) { RefreshFiles(); Changed?.Invoke(before); }

    /// <summary>
    /// The folder of each entry, as short as possible. Where videos of the same name are in folders of the same name, as many folders above are added as it takes to tell them apart.
    /// </summary>
    public static IReadOnlyList<string> Places(IReadOnlyList<PlaylistEntry> entries)
    {
        var places = new string[entries.Count];
        foreach (var group in entries.Select((entry, i) => (entry, i)).GroupBy(p => p.entry.Name, StringComparer.CurrentCultureIgnoreCase))
        {
            var folders = group.Where(p => p.entry.IsLocal).Select(p => (p.i, Parts: (System.IO.Path.GetDirectoryName(p.entry.Location) ?? "").Split('\\', StringSplitOptions.RemoveEmptyEntries))).ToList();
            int different = folders.Select(f => string.Join('\\', f.Parts)).Distinct(StringComparer.OrdinalIgnoreCase).Count(), depth = 1;
            string Short(string[] parts) => string.Join('\\', parts.TakeLast(depth));
            while (depth < 40 && folders.Select(f => Short(f.Parts)).Distinct(StringComparer.OrdinalIgnoreCase).Count() < different) depth++;
            foreach (var (i, parts) in folders) places[i] = Short(parts);
            foreach (var (entry, i) in group.Where(p => !p.entry.IsLocal)) places[i] = Uri.TryCreate(entry.Location, UriKind.Absolute, out var uri) ? uri.Host : "";
        }
        return places;
    }
}
