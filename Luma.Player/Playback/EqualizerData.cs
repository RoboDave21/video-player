using LibVLCSharp.Shared;

namespace Luma;
/// <summary>VLC's built-in equalizer bands and presets with localized names.</summary>
internal static class EqualizerData
{
    private static readonly Dictionary<string, string> German = new()
    {
        ["Flat"] = "Neutral", ["Classical"] = "Klassik", ["Club"] = "Club", ["Dance"] = "Dance", ["Full bass"] = "Viel Bass", ["Full bass and treble"] = "Viel Bass und Höhen",
        ["Full treble"] = "Viel Höhen", ["Headphones"] = "Kopfhörer", ["Large Hall"] = "Großer Saal", ["Live"] = "Live", ["Party"] = "Party", ["Pop"] = "Pop", ["Reggae"] = "Reggae",
        ["Rock"] = "Rock", ["Ska"] = "Ska", ["Soft"] = "Sanft", ["Soft rock"] = "Soft Rock", ["Techno"] = "Techno"
    };
    private static readonly Lazy<(IReadOnlyList<(string, EqualizerSettings)> Presets, IReadOnlyList<string> Labels)> Data = new(Load);
    public static IReadOnlyList<(string Name, EqualizerSettings Settings)> Presets => Data.Value.Presets;
    public static IReadOnlyList<string> BandLabels => Data.Value.Labels;
    private static (IReadOnlyList<(string, EqualizerSettings)>, IReadOnlyList<string>) Load()
    {
        Core.Initialize(); // harmless when already done; the presets need no LibVLC instance
        using var flat = new Equalizer();
        uint count = flat.BandCount;
        var labels = Enumerable.Range(0, (int)count).Select(i => flat.BandFrequency((uint)i)).Select(f => f >= 1000 ? $"{f / 1000:0.#} kHz" : $"{f:0} Hz").ToList();
        var presets = new List<(string, EqualizerSettings)>();
        for (uint i = 0; i < flat.PresetCount; i++)
        {
            using var preset = new Equalizer(i);
            string name = flat.PresetName(i) ?? $"{i + 1}";
            presets.Add((Loc.T(name, German.GetValueOrDefault(name, name)), new(true, preset.Preamp, [.. Enumerable.Range(0, (int)count).Select(b => preset.Amp((uint)b))])));
        }
        return (presets, labels);
    }
}
