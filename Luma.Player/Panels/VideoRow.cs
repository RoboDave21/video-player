using System.ComponentModel;
using System.Globalization;

namespace Luma;
/// <summary>One line of the folder list or of the playlist.</summary>
public sealed class VideoRow(VideoFile file, PlaylistEntry? entry = null) : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;
    private void Changed(string name) => PropertyChanged?.Invoke(this, new(name));
    public VideoFile File { get; private set; } = file;
    public string Path => File.Path;
    public string Name => Entry?.Name ?? File.Name;
    /// <summary>Set in the playlist only.</summary>
    public PlaylistEntry? Entry { get; } = entry;
    /// <summary>The folder of a playlist entry, as much of it as is needed to tell it from others.</summary>
    public string Place { get; set; } = "";
    public bool Unplayable => Entry is { Playable: false };
    /// <summary>Nothing is loaded for a file that is not there; asking a server that is switched off takes long.</summary>
    public string? Picture => Unplayable ? null : Path;
    public string Tip => Entry is null ? Name : Path;
    private bool _included;
    /// <summary>A video of the folder that is in the playlist as well.</summary>
    public bool Included { get => _included; set { if (_included == value) return; _included = value; Changed(nameof(Included)); Changed(nameof(ActionIcon)); Changed(nameof(ActionTip)); } }
    public string IncludedTip => Loc.T("In the playlist", "In der Playlist");
    public string ActionIcon => Entry is not null ? "\uE711" : _included ? "\uE73E" : "\uE710";
    public string ActionTip => Entry is not null ? Loc.T("Remove from the playlist", "Aus der Playlist entfernen") : _included ? Loc.T("In the playlist – click to remove", "In der Playlist – zum Entfernen klicken") : Loc.T("Add to the playlist", "Zur Playlist hinzufügen");
    private SortKey _sort;
    private bool _playing;
    private double _progress;
    private long _length;
    public bool IsPlaying { get => _playing; set { if (_playing == value) return; _playing = value; Changed(nameof(IsPlaying)); Changed(nameof(Detail)); } }
    /// <summary>Watched part, 0 to 1.</summary>
    public double Progress { get => _progress; set { if (Math.Abs(_progress - value) < .001) return; _progress = value; Changed(nameof(Progress)); Changed(nameof(IsStarted)); Changed(nameof(IsFinished)); } }
    public bool IsStarted => _progress is > 0 and < 1;
    public bool IsFinished => _progress >= 1;
    public long Length { get => _length; set { if (_length == value) return; _length = value; Changed(nameof(LengthText)); } }
    public string LengthText => File.Duration is { } d ? Ui.Time((long)d.TotalMilliseconds) : _length > 0 ? Ui.Time(_length) : Entry is { Length: > 0 } known ? Ui.Time(known.Length) : "";
    public string Detail
    {
        get
        {
            if (Entry is not null) return string.Join("  ·  ", (Entry.IsLocal ? Entry.Missing ? [Loc.T("File is missing", "Datei fehlt"), Place] : new[] { Place, SizeText(File.Size), File.Extension } : [Loc.T("Internet address", "Internetadresse"), Place]).Where(t => t.Length > 0));
            var date = _sort == SortKey.DateCreated ? File.Created : File.Modified;
            return string.Join("  ·  ", new[] { date == default ? "" : date.ToString("d", Culture), SizeText(File.Size), File.Extension }.Where(t => t.Length > 0));
        }
    }
    internal static CultureInfo Culture => CultureInfo.GetCultureInfo(Loc.German ? "de-DE" : "en-GB");
    internal static string SizeText(long bytes) => bytes switch
    {
        <= 0 => "",
        >= 1L << 30 => (bytes / (double)(1L << 30)).ToString("0.0", Culture) + " GB",
        >= 1L << 20 => (bytes / (double)(1L << 20)).ToString("0", Culture) + " MB",
        _ => Math.Max(1, bytes >> 10).ToString(Culture) + " KB"
    };
    public void Update(VideoFile file, SortKey sort)
    {
        bool same = File == file && _sort == sort;
        (File, _sort) = (file, sort);
        if (!same) Refresh();
    }
    public void Refresh() { foreach (var name in new[] { nameof(Name), nameof(Detail), nameof(LengthText), nameof(Unplayable), nameof(Picture), nameof(Tip), nameof(ActionTip), nameof(IncludedTip) }) Changed(name); }
}
