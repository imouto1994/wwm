namespace TwoTone.Core.Detection;

/// <summary>
/// The share of a slot box's pixels that match the slot's prompt color, and the share that match the grey of an unlit slot.
/// </summary>
/// <param name="MeanHue">Hue of the average color of the box's bright pixels. Only shown for tuning (debug view, recorder).</param>
/// <param name="MeanSaturation">Saturation of that average color.</param>
public readonly record struct SlotSample(double ColorShare, double GreyShare, double MeanHue = 0, double MeanSaturation = 0);

public static class SlotSampler
{
    /// <summary>
    /// Measures one slot box. The pixels are BGRA, which is what ScreenCapture.NET delivers.
    /// </summary>
    /// <param name="color">The prompt color of this slot: red for the Light slot, cyan for the Heavy slot.</param>
    public static SlotSample Measure(ReadOnlySpan<byte> bgra, int width, int height, int stride, Combo color, DetectionThresholds thresholds)
    {
        int total = 0;
        int colored = 0;
        int grey = 0;
        int bright = 0;
        long sumR = 0, sumG = 0, sumB = 0;

        for (int y = 0; y < height; y++)
        {
            ReadOnlySpan<byte> row = bgra.Slice(y * stride, width * 4);
            for (int x = 0; x < row.Length; x += 4)
            {
                total++;
                int b = row[x];
                int g = row[x + 1];
                int r = row[x + 2];

                int max = Math.Max(r, Math.Max(g, b));
                if (max / 255.0 <= thresholds.MinBrightness) continue;

                bright++;
                sumR += r;
                sumG += g;
                sumB += b;

                int min = Math.Min(r, Math.Min(g, b));
                double saturation = (max - min) / (double)max;
                if (saturation < thresholds.GreyMaxSaturation) grey++;
                if (MatchesPrompt(color, Hue(r, g, b, max, min), saturation, thresholds)) colored++;
            }
        }

        if (total == 0) return default;

        (double meanHue, double meanSaturation) = bright == 0
            ? (0.0, 0.0)
            : HueAndSaturation((int)(sumR / bright), (int)(sumG / bright), (int)(sumB / bright));
        return new SlotSample(colored / (double)total, grey / (double)total, meanHue, meanSaturation);
    }

    private static (double Hue, double Saturation) HueAndSaturation(int r, int g, int b)
    {
        int max = Math.Max(r, Math.Max(g, b));
        int min = Math.Min(r, Math.Min(g, b));
        return (Hue(r, g, b, max, min), max == 0 ? 0 : (max - min) / (double)max);
    }

    private static bool MatchesPrompt(Combo color, double hue, double saturation, DetectionThresholds t) =>
        color == Combo.Red
            ? saturation > t.RedMinSaturation && (hue < t.RedMaxHueLow || hue > t.RedMinHueHigh)
            : saturation > t.CyanMinSaturation && hue > t.CyanMinHue && hue < t.CyanMaxHue;

    /// <summary>HSV hue in degrees (0–360).</summary>
    private static double Hue(int r, int g, int b, int max, int min)
    {
        int delta = max - min;
        if (delta == 0) return 0;

        double sector;
        if (max == r)
        {
            sector = (g - b) / (double)delta;
            if (sector < 0) sector += 6;
        }
        else if (max == g)
        {
            sector = (b - r) / (double)delta + 2;
        }
        else
        {
            sector = (r - g) / (double)delta + 4;
        }

        return sector * 60;
    }
}
