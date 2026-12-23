using System.Windows.Threading;

namespace Luma;
/// <summary>One-shot timer for the UI thread. A running time and "at end of video" exclude each other; the UI acts on the latter itself.</summary>
public sealed class SleepTimer
{
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(500) };
    private DateTime? _due;
    private bool _atEnd;
    public SleepTimer() => _timer.Tick += (_, _) =>
    {
        if (_due is not { } due || DateTime.UtcNow < due) return;
        Stop();
        Elapsed?.Invoke();
    };
    public event Action? Elapsed;
    public TimeSpan? Remaining => _due is { } due ? TimeSpan.FromTicks(Math.Max(0, (due - DateTime.UtcNow).Ticks)) : null;
    public bool AtEndOfVideo
    {
        get => _atEnd;
        set { if (value) Stop(); _atEnd = value; }
    }
    /// <summary>Null turns the timer off.</summary>
    public void Start(TimeSpan? time)
    {
        Stop();
        _atEnd = false;
        if (time is not { } t || t <= TimeSpan.Zero) return;
        _due = DateTime.UtcNow + t;
        _timer.Start();
    }
    private void Stop() { _due = null; _timer.Stop(); }
}
