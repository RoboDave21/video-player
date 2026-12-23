namespace Luma;

public enum LoopState { Off, WaitingForB, Active }
public sealed record ChapterMark(int Index, string Name, long StartMs);

/// <summary>Ranges: brightness and contrast 0..2, saturation 0..3, gamma 0.01..10 (all neutral at 1), hue -180..180 degrees.</summary>
public sealed record PictureSettings(float Brightness = 1, float Contrast = 1, float Saturation = 1, float Gamma = 1, float Hue = 0)
{
    public static PictureSettings Default { get; } = new();
}

/// <summary>Preamp and bands are in dB, -20..20. VLC attenuates its equalizer input by 12 dB, so a preamp of 12 keeps the original loudness.</summary>
public sealed record EqualizerSettings(bool Enabled, float Preamp, float[] Bands)
{
    public static EqualizerSettings Off { get; } = new(false, 12, new float[10]);
    public bool Equals(EqualizerSettings? other) => other is not null && Enabled == other.Enabled && Preamp == other.Preamp && (Bands ?? []).SequenceEqual(other.Bands ?? []);
    public override int GetHashCode() => HashCode.Combine(Enabled, Preamp, Bands?.Length);
}
