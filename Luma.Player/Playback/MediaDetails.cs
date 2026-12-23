using System.Globalization;
using System.IO;
using System.Text;
using LibVLCSharp.Shared;

namespace Luma;
/// <summary>Turns LibVLC's track data into localized rows for the media information panel.</summary>
internal static class MediaDetails
{
    public static IReadOnlyList<(string Label, string Value)> Describe(string path, Media? media, long lengthMs, float fps, long size)
    {
        var rows = new List<(string, string)> { (Loc.T("File", "Datei"), Path.GetFileName(path)), (Loc.T("Folder", "Ordner"), Path.GetDirectoryName(path) ?? "") };
        if (size > 0) rows.Add((Loc.T("Size", "Größe"), FileSize(size)));
        rows.Add((Loc.T("Container", "Container"), Container(path)));
        if (lengthMs > 0)
        {
            rows.Add((Loc.T("Duration", "Dauer"), TimeSpan.FromMilliseconds(lengthMs).ToString(lengthMs >= 3600000 ? @"h\:mm\:ss" : @"m\:ss")));
            if (size > 0) rows.Add((Loc.T("Total bitrate", "Gesamtbitrate"), BitRate(size * 8000.0 / lengthMs)));
        }
        var tracks = media?.Tracks ?? [];
        foreach (var track in tracks.Where(t => t.TrackType == TrackType.Video))
        {
            var video = track.Data.Video;
            double rate = video.FrameRateDen > 0 && video.FrameRateNum > 0 ? (double)video.FrameRateNum / video.FrameRateDen : fps;
            rows.Add((Loc.T("Video", "Video"), Join(Codec(media, track), $"{video.Width} × {video.Height}", rate > 0 ? Number(rate, "0.###") + Loc.T(" fps", " Bilder/s") : "", track.Bitrate > 0 ? BitRate(track.Bitrate) : "")));
        }
        Add(TrackType.Audio, Loc.T("Audio", "Ton"), t => Join(Codec(media, t), Channels(t.Data.Audio.Channels), t.Data.Audio.Rate > 0 ? Number(t.Data.Audio.Rate / 1000.0, "0.###") + " kHz" : "", t.Bitrate > 0 ? BitRate(t.Bitrate) : "", Language(t.Language), t.Description ?? ""));
        Add(TrackType.Text, Loc.T("Subtitles", "Untertitel"), t => Join(Language(t.Language), t.Description ?? "", Codec(media, t)));
        return rows;

        void Add(TrackType type, string label, Func<MediaTrack, string> describe)
        {
            var matches = tracks.Where(t => t.TrackType == type).ToList();
            for (int i = 0; i < matches.Count; i++) rows.Add((matches.Count > 1 ? $"{label} {i + 1}" : label, describe(matches[i])));
        }
    }
    private static string Join(params string[] parts) => string.Join(" · ", parts.Where(p => !string.IsNullOrWhiteSpace(p)).Distinct());
    private static string Number(double value, string format) => value.ToString(format, CultureInfo.CurrentCulture);
    private static string BitRate(double bits) => bits >= 1e6 ? Number(bits / 1e6, "0.0") + Loc.T(" Mbps", " Mbit/s") : Number(bits / 1e3, "0") + Loc.T(" kbps", " kbit/s");
    private static string FileSize(long bytes)
    {
        string[] units = ["Bytes", "KB", "MB", "GB", "TB"];
        double value = bytes;
        int unit = 0;
        while (value >= 1024 && unit < units.Length - 1) { value /= 1024; unit++; }
        return Number(value, unit < 2 ? "0" : value < 100 ? "0.##" : "0") + " " + units[unit];
    }
    private static string Codec(Media? media, MediaTrack track)
    {
        string fourcc = Encoding.ASCII.GetString(BitConverter.GetBytes(track.Codec)).Trim('\0', ' ');
        string? known = fourcc.ToLowerInvariant() switch
        {
            "h264" => "H.264 (AVC)", "hevc" => "H.265 (HEVC)", "av01" => "AV1", "vp80" => "VP8", "vp90" => "VP9", "mp4v" => "MPEG-4 Visual", "mpgv" or "mp2v" => "MPEG-2", "vc-1" => "VC-1",
            "mp4a" => "AAC", "a52" => "Dolby Digital (AC-3)", "eac3" => "Dolby Digital Plus (E-AC-3)", "trhd" => "Dolby TrueHD", "mlp" => "MLP", "dts" => "DTS", "mpga" or "mp3" => "MP3", "flac" => "FLAC",
            "opus" => "Opus", "vorb" => "Vorbis", "subt" => "SRT/Text", "ssa" => "SSA/ASS", "bdpg" => "PGS", "spu" => "VobSub", _ => null
        };
        if (known is not null) return known;
        var description = media?.CodecDescription(track.TrackType, track.Codec);
        return string.IsNullOrWhiteSpace(description) ? fourcc.ToUpperInvariant() : description;
    }
    private static string Channels(uint count) => count switch { 0 => "", 1 => "Mono", 2 => "Stereo", 6 => "5.1", 7 => "6.1", 8 => "7.1", _ => count + Loc.T(" channels", " Kanäle") };
    private static string Language(string? code)
    {
        if (string.IsNullOrWhiteSpace(code) || code is "und") return "";
        // Files often use the older bibliographic codes, which Windows does not know.
        string normal = code.ToLowerInvariant() switch { "ger" => "deu", "fre" => "fra", "dut" => "nld", "chi" => "zho", "cze" => "ces", "gre" => "ell", "per" => "fas", "rum" => "ron", "slo" => "slk", "ice" => "isl", var c => c };
        try
        {
            var culture = CultureInfo.GetCultureInfo(normal, true);
            // Names follow Luma's language, not .NET's: only German and English are offered.
            return Loc.German ? culture.TwoLetterISOLanguageName switch { "de" => "Deutsch", "en" => "Englisch", "fr" => "Französisch", "es" => "Spanisch", "it" => "Italienisch", "ja" => "Japanisch", "ko" => "Koreanisch",
                "zh" => "Chinesisch", "ru" => "Russisch", "pt" => "Portugiesisch", "nl" => "Niederländisch", "pl" => "Polnisch", "tr" => "Türkisch", "hr" => "Kroatisch", "sr" => "Serbisch", "bs" => "Bosnisch", "sl" => "Slowenisch",
                "cs" => "Tschechisch", "hu" => "Ungarisch", "sv" => "Schwedisch", "da" => "Dänisch", "nb" or "no" => "Norwegisch", "fi" => "Finnisch", "ar" => "Arabisch", "hi" => "Hindi", "uk" => "Ukrainisch", _ => culture.EnglishName } : culture.EnglishName;
        }
        catch (CultureNotFoundException) { return code; }
    }
    private static string Container(string path)
    {
        string extension = Path.GetExtension(path).TrimStart('.').ToUpperInvariant();
        string? name = extension switch
        {
            "MKV" => "Matroska", "WEBM" => "WebM", "MP4" or "M4V" => "MPEG-4", "MOV" => "QuickTime", "AVI" => "Audio Video Interleave", "WMV" or "ASF" => "Windows Media", "TS" or "MTS" or "M2TS" => "MPEG Transport Stream",
            "MPG" or "MPEG" or "VOB" => "MPEG Program Stream", "FLV" => "Flash Video", "OGV" => "Ogg", "3GP" => "3GPP", _ => null
        };
        return name is null || name.Equals(extension, StringComparison.OrdinalIgnoreCase) ? name ?? extension : $"{name} ({extension})";
    }
}
