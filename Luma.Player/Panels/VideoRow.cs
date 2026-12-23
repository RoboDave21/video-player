using System.ComponentModel;
using System.Globalization;

namespace Luma;
/// <summary>One line of the folder list.</summary>
public sealed class VideoRow(VideoFile file) : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;
    private void Changed(string name) => PropertyChanged?.Invoke(this, new(name));
    public VideoFile File { get; private set; } = file;
    public string Path => File.Path;
    public string Name => File.Name;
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
    public string LengthText => File.Duration is { } d ? Ui.Time((long)d.TotalMilliseconds) : _length > 0 ? Ui.Time(_length) : "";
    public string Detail
    {
        get
        {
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
    public void Refresh() { Changed(nameof(Detail)); Changed(nameof(LengthText)); }
}
