using System.IO;

namespace Luma;
/// <summary>
/// Length of transport streams (.m2ts, .mts, .ts) and program streams (.mpg, .vob), read from the time stamps in the file. These formats store no
/// length. VLC looks for it at the end of the file and reports 0 when the end is damaged or missing, and sometimes a wrong value for .mpg.
/// </summary>
public sealed class StreamLength
{
    private const int Chunk = 1 << 20;
    private const long Wrap = 1L << 33; // 90 kHz clock
    private static readonly string[] Transport = [".m2ts", ".mts", ".ts"], ProgramTypes = [".mpg", ".mpeg", ".vob"];
    private readonly string _path;
    private long _first, _end, _size;

    public long Ms { get; private set; }
    public bool Program { get; }
    /// <summary>The video data stops before the end of the file, for example after an interrupted download.</summary>
    public bool Cut { get; private set; }

    private StreamLength(string path, bool program) => (_path, Program) = (path, program);

    /// <summary>Null for other formats and for files without a usable clock. Reads a few megabytes, so call it in the background.</summary>
    public static StreamLength? Read(string path)
    {
        var type = Path.GetExtension(path);
        bool program = ProgramTypes.Contains(type, StringComparer.OrdinalIgnoreCase);
        if (!program && !Transport.Contains(type, StringComparer.OrdinalIgnoreCase)) return null;
        var result = new StreamLength(path, program);
        try { return result.Measure() ? result : null; }
        catch (Exception ex) when (Unreadable(ex)) { return null; }
    }
    private static bool Unreadable(Exception ex) => ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException;

    private bool Measure()
    {
        using var clock = new Reader(_path, Program);
        if (clock.At(0) is not { } start) return false;
        (_first, _size) = (start.First, clock.Length);
        _end = Math.Max(0, _size - Chunk);
        var last = clock.At(_end);
        if (Cut = last is null)
        {
            // Find the last part that still holds video.
            long good = 0, bad = _end;
            last = start;
            while (bad - good > Chunk / 2)
            {
                long middle = good + (bad - good) / 2;
                if (clock.At(middle) is { } found) (good, last) = (middle, found); else bad = middle;
            }
            _end = good;
        }
        long length = Since(last!.Value.Last), before = 0;
        // Joined recordings start their clock again; then the difference says nothing.
        for (int part = 1; part < 8; part++)
        {
            if (clock.At(_end / 8 * part) is not { } found) return false;
            long time = Since(found.First);
            if (time < before || time > length) return false;
            before = time;
        }
        Ms = length / 90;
        return Ms > 1000;
    }
    private long Since(long time) => (time - _first + Wrap) % Wrap;

    /// <summary>Where in the file this time is, from 0 to 1. Null if the file cannot be read any more. Reads about ten megabytes.</summary>
    public double? PlaceOf(long ms)
    {
        long target = Math.Clamp(ms, 0, Ms) * 90, good = 0, bad = _end + Chunk;
        try
        {
            using var clock = new Reader(_path, Program);
            var part = clock.At(0);
            while (bad - good > Chunk / 2)
            {
                long middle = good + (bad - good) / 2;
                if (clock.At(middle) is { } found && Since(found.First) <= target) (good, part) = (middle, found); else bad = middle;
            }
            if (part is null) return null;
            long from = Since(part.Value.First), to = Since(part.Value.Last);
            double inside = to > from ? Math.Clamp((double)(target - from) / (to - from), 0, 1) : 0;
            return Math.Min((good + inside * Math.Min(Chunk, _size - good)) / _size, .99999);
        }
        catch (Exception ex) when (Unreadable(ex)) { return null; }
    }

    /// <summary>First and last clock value in one part of the file.</summary>
    private sealed class Reader(string path, bool program) : IDisposable
    {
        private readonly FileStream _file = new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1, FileOptions.RandomAccess);
        private readonly byte[] _buffer = new byte[Chunk];
        private int _stream = -1; // the one that carries the clock
        public long Length => _file.Length;
        public (long First, long Last)? At(long place)
        {
            _file.Position = place;
            var data = _buffer.AsSpan(0, _file.ReadAtLeast(_buffer, Chunk, false));
            return program ? ProgramClock(data) : TransportClock(data);
        }
        private (long, long)? TransportClock(ReadOnlySpan<byte> data)
        {
            // Packets have 188 bytes; .m2ts puts 4 more in front of each.
            foreach (int size in (ReadOnlySpan<int>)[192, 188, 204])
                for (int offset = 0; offset < size && offset + 8 * size < data.Length; offset++)
                {
                    int packets = 0;
                    while (packets < 8 && data[offset + packets * size] == 0x47) packets++;
                    if (packets < 8) continue;
                    long first = -1, last = -1;
                    for (int i = offset; i + 188 <= data.Length; i += size)
                    {
                        var p = data.Slice(i, 188);
                        // An adaptation field with a program clock reference
                        if (p[0] != 0x47 || (p[3] & 0x20) == 0 || p[4] < 7 || (p[5] & 0x10) == 0) continue;
                        int stream = (p[1] & 0x1F) << 8 | p[2];
                        if (_stream < 0) _stream = stream;
                        if (stream != _stream) continue;
                        last = (long)p[6] << 25 | (long)p[7] << 17 | (long)p[8] << 9 | (long)p[9] << 1 | (long)p[10] >> 7;
                        if (first < 0) first = last;
                    }
                    return first < 0 ? null : (first, last);
                }
            return null;
        }
        private static (long, long)? ProgramClock(ReadOnlySpan<byte> data)
        {
            long first = -1, last = -1;
            for (int i = 0; i + 14 <= data.Length; i++)
            {
                int next = data[i..].IndexOf((ReadOnlySpan<byte>)[0, 0, 1, 0xBA]); // pack header
                if (next < 0 || i + next + 14 > data.Length) break;
                i += next;
                var p = data.Slice(i + 4, 6);
                if (p[0] >> 6 == 1) last = (long)(p[0] >> 3 & 7) << 30 | (long)(p[0] & 3) << 28 | (long)p[1] << 20 | (long)(p[2] >> 3) << 15 | (long)(p[2] & 3) << 13 | (long)p[3] << 5 | (long)p[4] >> 3;
                else if (p[0] >> 4 == 2) last = (long)(p[0] >> 1 & 7) << 30 | (long)p[1] << 22 | (long)(p[2] >> 1) << 15 | (long)p[3] << 7 | (long)p[4] >> 1; // MPEG-1
                else continue;
                if (first < 0) first = last;
            }
            return first < 0 ? null : (first, last);
        }
        public void Dispose() => _file.Dispose();
    }
}
