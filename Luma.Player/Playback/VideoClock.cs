using System.Diagnostics;
using LibVLCSharp.Shared;

namespace Luma;
/// <summary>
/// Length, position and seeking of the current video. Use this instead of MediaPlayer.Length, Position and Time: VLC does not know the length of every
/// file, and a jump must never depend on it. UI thread only.
/// </summary>
public sealed class VideoClock(MediaPlayer player)
{
    private StreamLength? _measured;
    private long _estimate, _target = -1, _targetSince;
    private int _request;
    /// <summary>Call before playing a file.</summary>
    public void Reset(StreamLength? measured) { (_measured, _estimate, _target) = (measured, 0, -1); _request++; }
    public bool CanSeek => player.IsSeekable;
    /// <summary>0 while nothing is known. Without a reliable length this is an estimate that always lies ahead of the current time.</summary>
    public long Length => KnownLength is > 0 and var known ? known : _estimate > 0 ? Math.Max(_estimate, Time + 5000) : 0;
    /// <summary>0 when there is no reliable length.</summary>
    public long KnownLength => UseMeasured ? _measured!.Ms : Math.Max(0, player.Length);
    public long Time
    {
        get
        {
            long time = Math.Max(0, player.Time);
            // Until VLC has arrived, the target counts. Otherwise a second key press would start from the old place.
            if (_target >= 0 && (Math.Abs(time - _target) < 2000 || Stopwatch.GetElapsedTime(_targetSince).TotalSeconds > 2)) _target = -1;
            return _target >= 0 ? _target : time;
        }
    }
    /// <summary>From 0 to 1.</summary>
    public double Position => UseMeasured ? Math.Clamp((double)Time / _measured!.Ms, 0, 1) : player.Position;
    private bool UseMeasured => Distrust(player, _measured);
    /// <summary>True when VLC does not know the length of this file, or gets it wrong. Then its jumps to a time go wrong as well.</summary>
    public static bool Distrust(MediaPlayer player, StreamLength? measured) =>
        measured is not null && (measured.Cut || player.Length <= 0 || (measured.Program && Math.Abs(player.Length - measured.Ms) > Math.Max(5000, measured.Ms / 20)));

    /// <summary>Returns the time that was really asked for.</summary>
    public long Seek(long time)
    {
        time = Math.Max(0, KnownLength is > 0 and var length ? Math.Min(time, length - 1) : time);
        int request = ++_request;
        if (!UseMeasured) { _target = -1; player.Time = time; return time; }
        time = Math.Max(0, Math.Min(time, _measured!.Ms - 1000));
        (_target, _targetSince) = (time, Stopwatch.GetTimestamp());
        _ = SeekByPlace(_measured, time, request);
        return time;
    }
    private async Task SeekByPlace(StreamLength measured, long time, int request)
    {
        var place = await Task.Run(() => measured.PlaceOf(time));
        if (request != _request || !player.IsSeekable) return; // a newer jump or another video
        player.Position = (float)(place ?? (double)time / measured.Ms);
        _targetSince = Stopwatch.GetTimestamp();
    }
    public long SeekTo(double position)
    {
        position = Math.Clamp(position, 0, .99999);
        if (UseMeasured) return Seek((long)(position * Length));
        _request++;
        _target = -1;
        player.Position = (float)position;
        return (long)(position * Length);
    }
    /// <summary>Call regularly. Without any length, for example in an unfinished recording, the place in the file tells roughly how long it is.</summary>
    public void Tick()
    {
        if (player.Length > 0 || _measured is not null || player.Position is not (> .0005f and var position) || Time < 1000) return;
        long estimate = (long)(Time / (double)position);
        if (Math.Abs(estimate - _estimate) > _estimate / 50) _estimate = estimate; // small corrections would only make the display restless
    }
}
