namespace TwoTone.Core.Detection;

/// <summary>
/// Color rules for reading a slot, tuned on the reference screenshots.
/// </summary>
/// <remarks>
/// Lit slots scored 81–82% red or 75–78% cyan at 1080p, 1440p and 4K; unlit slots scored 0% of either.
/// The saturation floors sit well below the lit colors (cyan is pale: half its pixels are under 0.19) because the live
/// capture can come out paler than a screenshot; both slots still read lit with their saturation halved. Unlit grey is
/// almost all under 0.08 and has the wrong hue, so unlit slots still score 0% prompt color.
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

    public double CyanMinHue { get; init; } = 165;

    public double CyanMaxHue { get; init; } = 205;

    public double CyanMinSaturation { get; init; } = 0.07;

    /// <summary>Bright pixels below this saturation count as the grey of an unlit slot.</summary>
    public double GreyMaxSaturation { get; init; } = 0.15;

    /// <summary>A slot turns lit at this share of prompt-colored pixels...</summary>
    public double LitOn { get; init; } = 0.30;

    /// <summary>...and stays lit until the share drops below this one, so a flickering edge can't toggle it.</summary>
    public double LitOff { get; init; } = 0.15;

    /// <summary>Share of grey pixels needed to call a slot unlit. Anything that is neither lit nor this grey is unknown.</summary>
    public double UnlitMinGrey { get; init; } = 0.50;

    /// <summary>Frames in a row an unlit or unknown reading must hold before it is accepted. Lit is accepted at once.</summary>
    public int StableFrames { get; init; } = 2;
}
