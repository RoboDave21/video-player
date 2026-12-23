using System.IO;

namespace Luma;
/// <summary>Reports added, removed, renamed or rewritten videos in one folder. Changed arrives on a background thread.</summary>
public sealed class FolderWatcher : IDisposable
{
    private const int QuietMs = 500, LongestWaitMs = 3000, RetryMs = 5000;
    private readonly object _gate = new();
    private readonly Timer _notify, _retry;
    private FileSystemWatcher? _watcher;
    private string? _folder;
    private long _pendingSince;
    private bool _lost, _disposed;

    public event Action? Changed;

    public FolderWatcher()
    {
        _notify = new(_ => { lock (_gate) { if (_pendingSince == 0) return; _pendingSince = 0; } Changed?.Invoke(); });
        _retry = new(_ => { string? folder; lock (_gate) folder = _folder; if (folder is not null) Start(folder); });
    }

    public void Watch(string? folder)
    {
        lock (_gate)
        {
            if (_disposed || string.Equals(folder, _folder, StringComparison.OrdinalIgnoreCase)) return;
            _folder = folder;
            _lost = false;
            _pendingSince = 0;
            Drop();
            // Opening a sleeping disk or a dead network share can take seconds, so never on the caller's (UI) thread.
            _retry.Change(folder is null ? Timeout.Infinite : 0, Timeout.Infinite);
        }
    }

    private void Start(string folder)
    {
        FileSystemWatcher? watcher = null;
        try
        {
            watcher = new(folder) { NotifyFilter = NotifyFilters.FileName | NotifyFilters.Size | NotifyFilters.LastWrite | NotifyFilters.CreationTime };
            watcher.Created += OnChange; watcher.Deleted += OnChange; watcher.Changed += OnChange;
            watcher.Renamed += (sender, e) => { if (FolderQueue.IsVideo(e.OldFullPath) || FolderQueue.IsVideo(e.FullPath)) Report(sender); };
            watcher.Error += OnError;
            watcher.EnableRaisingEvents = true;
        }
        catch (Exception error) when (error is IOException or ArgumentException or UnauthorizedAccessException)
        {
            watcher?.Dispose();
            watcher = null;
        }
        lock (_gate)
        {
            if (_disposed || _folder != folder || _watcher is not null) { watcher?.Dispose(); return; }
            _watcher = watcher;
            if (watcher is null) { _lost = true; _retry.Change(RetryMs, Timeout.Infinite); }
            else if (_lost) { _lost = false; Report(watcher); }
        }
    }

    private void OnChange(object sender, FileSystemEventArgs e) { if (FolderQueue.IsVideo(e.FullPath)) Report(sender); }

    // Too many changes at once, or the folder/drive disappeared: tell the list, then keep trying to watch again.
    private void OnError(object sender, ErrorEventArgs e)
    {
        lock (_gate)
        {
            if (sender != _watcher) return;
            Report(sender);
            Drop();
            _lost = true;
            _retry.Change(QuietMs, Timeout.Infinite);
        }
    }

    private void Report(object sender)
    {
        lock (_gate)
        {
            if (_disposed || sender != _watcher) return;
            var now = Environment.TickCount64;
            if (_pendingSince == 0) _pendingSince = now;
            // A running download changes its file constantly; it may postpone the message, but not forever.
            _notify.Change(Math.Clamp(_pendingSince + LongestWaitMs - now, 0, QuietMs), Timeout.Infinite);
        }
    }

    private void Drop()
    {
        if (_watcher is { } old) ThreadPool.QueueUserWorkItem(_ => old.Dispose());
        _watcher = null;
    }

    public void Dispose()
    {
        lock (_gate) { _disposed = true; _folder = null; _pendingSince = 0; Drop(); }
        _notify.Dispose();
        _retry.Dispose();
    }
}