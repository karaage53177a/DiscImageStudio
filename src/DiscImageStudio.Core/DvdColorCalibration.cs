namespace DiscImageStudio.Core;

/// <summary>Visually measured DVD-R texture assignment, bound to the tested geometry.
/// Texture numbers are one-based, from the innermost to the outermost calibration ring.</summary>
public sealed record DvdColorCalibration(
    long Sectors, long UsableSectors, double InnerRadiusMm, double OuterRadiusMm,
    double PitchLinear, double PitchQuadratic, double PitchCubic,
    int Red = 1, int Green = 2, int Blue = 3, int Black = 4,
    uint[]? MeasuredColors = null)
{
    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsValid => Sectors is > 0 and <= 2_298_496
        && UsableSectors > 0 && UsableSectors <= Sectors && UsableSectors % 16 == 0
        && double.IsFinite(InnerRadiusMm) && double.IsFinite(OuterRadiusMm)
        && InnerRadiusMm > 0 && OuterRadiusMm > InnerRadiusMm && OuterRadiusMm <= 60
        && double.IsFinite(PitchLinear) && double.IsFinite(PitchQuadratic) && double.IsFinite(PitchCubic)
        && (MeasuredColors is null || (MeasuredColors.Length == 4 && MeasuredColors.All(c => c <= 0xFFFFFF)))
        && new[] { Red, Green, Blue, Black }.Order().SequenceEqual(new[] { 1, 2, 3, 4 });

    public bool Matches(long sectors, long usable, double inner, double outer,
        double linear, double quadratic, double cubic) => IsValid
        && Sectors == sectors && UsableSectors == usable && InnerRadiusMm == inner && OuterRadiusMm == outer
        && PitchLinear == linear && PitchQuadratic == quadratic && PitchCubic == cubic;

    public int TextureIndex(int color) => (color switch
    {
        0 => Red, 1 => Green, 2 => Blue, 3 => Black,
        _ => throw new ArgumentOutOfRangeException(nameof(color)),
    }) - 1;
}
