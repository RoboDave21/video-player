using System.IO;
using LibVLCSharp.Shared;

namespace Luma;
/// <summary>Test videos in other formats, converted from the sample with the VLC engine that ships with Luma.</summary>
internal static class FormatFixtures
{
    public static async Task<IReadOnlyList<string>> Create(string sample, string folder)
    {
        Directory.CreateDirectory(folder);
        using var vlc = new LibVLC("--no-video-title-show");
        const string mpeg = "transcode{vcodec=mp2v,vb=4000,acodec=mpga,ab=192}:";
        string[] files = [.. await Task.WhenAll(
            Convert("stream.ts", "", "ts"),
            Convert("program.mpg", mpeg, "ps"),
            Convert("program.vob", "transcode{vcodec=mp2v,vb=3000,acodec=a52,ab=192}:", "ps"),
            Convert("divx.avi", "transcode{vcodec=mp4v,vb=2000,acodec=mp3,ab=128}:", "avi"),
            Convert("windows.wmv", "transcode{vcodec=WMV2,vb=2000,acodec=wma2,ab=128}:", "asf"),
            Convert("matroska.mkv", "", "avformat{mux=matroska}"),
            Convert("apple.mov", "", "mp4"),
            Convert("flash.flv", "", "avformat{mux=flv}"))];
        var stream = await File.ReadAllBytesAsync(files[0]);
        var disc = Disc(stream);
        string whole = Path.Combine(folder, "disc.m2ts"), cut = Path.Combine(folder, "disc cut.m2ts"), half = Path.Combine(folder, "disc half cut.m2ts"), unknown = Path.Combine(folder, "no length.divx");
        await File.WriteAllBytesAsync(whole, disc);
        // Like an interrupted download: full size, but the last part was never written.
        disc.AsSpan(disc.Length / 100 * 85).Clear();
        Array.Resize(ref disc, disc.Length + (8 << 20));
        await File.WriteAllBytesAsync(cut, disc);
        await File.WriteAllBytesAsync(unknown, disc); // the same without the help of the file type
        disc.AsSpan(disc.Length / 100 * 38).Clear(); // VLC alone cannot jump in this one at all
        await File.WriteAllBytesAsync(half, disc);
        return [.. files, whole, cut, half, unknown];

        async Task<string> Convert(string name, string transcode, string mux)
        {
            var path = Path.Combine(folder, name);
            using var media = new Media(vlc, sample, FromType.FromPath, $":sout=#{transcode}std{{access=file,mux={mux},dst='{path.Replace("'", "\\'")}'}}", ":sout-all", ":no-sout-spu");
            using var player = new MediaPlayer(vlc);
            var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            player.EndReached += (_, _) => done.TrySetResult();
            player.EncounteredError += (_, _) => done.TrySetException(new IOException("Could not convert to " + name));
            player.Play(media);
            await done.Task.WaitAsync(TimeSpan.FromSeconds(60));
            await Task.Run(player.Stop);
            return path;
        }
    }
    /// <summary>The 192 byte packets of discs and cameras: four more bytes in front of each packet.</summary>
    private static byte[] Disc(byte[] stream)
    {
        var disc = new byte[stream.Length / 188 * 192];
        for (int i = 0; i < stream.Length / 188; i++) stream.AsSpan(i * 188, 188).CopyTo(disc.AsSpan(i * 192 + 4));
        return disc;
    }
}
