namespace TwoTone.Core.Detection;

/// <summary>
/// Color rules for reading a slot, tuned on the reference screenshots.
/// </summary>
/// <remarks>
/// Lit slots score about 80% red or 75–79% cyan; unlit slots score 0% of either.
/// The lit cyan glow pulses and is much paler live than in the reference screenshots: a live screenshot measured hue
/// 165–180° (median 172°) and saturation 0.06–0.17 (median 0.125), so the cyan rule is wide and its saturation floor low.
/// Unlit grey stays at or under 0.04 saturation for 90% of its pixels and is never cyan-hued, so unlit slots still score 0%.
/// Both lit slots still read lit with their saturation halved.
/// </remarks>
public sealed record DetectionThresholds
{
    /// <summary>Pixels at or below this brightness (HSV value, 0–1) are ignored: the black glyph inside each slot.</summary>
    public double MinBrightness { get; init; } = 0.45;

    /// <summary>Red hue wraps around 0°: a pixel is red below this hue...</summary>
    public double RedMaxHueLow { get; init; } = 20;

    /// <summary>...or above this one.</summary>
    public double RedMinHueHigh { get; init; } = 330;

    public double RedMinSaturation { get; init; } = 0.15;

    public double CyanMinHue { get; init; } = 150;

    public double CyanMaxHue { get; init; } = 210;

    public double CyanMinSaturation { get; init; } = 0.04;

    /// <summary>Bright pixels below this saturation count as the grey of an unlit slot.</summary>
    public double GreyMaxSaturation { get; init; } = 0.15;

    /// <summary>A slot turns lit at this share of prompt-colored pixels...</summary>
    public double LitOn { get; init; } = 0.30;

    /// <summary>...and stays lit until the share drops below this one, so a flickering edge can't toggle it.</summary>
    public double LitOff { get; init; } = 0.15;

    /// <summary>
    /// A slot that isn't lit but shows at least this share of prompt color is fading in or out (a cross-fade measured
    /// 10–23% before turning lit); a plainly unlit slot shows 0%.
    /// </summary>
    public double FadeMinShare { get; init; } = 0.05;

    /// <summary>Share of grey pixels needed to call a slot unlit. Anything that is neither lit nor this grey is unknown.</summary>
    public double UnlitMinGrey { get; init; } = 0.50;

    /// <summary>Frames in a row an unlit or unknown reading must hold before it is accepted. Lit is accepted at once.</summary>
    public int StableFrames { get; init; } = 2;
}
