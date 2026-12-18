namespace TwoTone.Core.Detection;

/// <summary>
/// Where the two attack slots sit on the HUD, as a share of the game's client area.
/// </summary>
/// <remarks>
/// Measured on the 2560×1440 reference screenshots in <c>apps/2t</c> (slot centers at (2003, 1235) and (2090, 1235), 40 px boxes).
/// The HUD scales with resolution, so the same shares work at 1080p, 1440p and 4K as long as the client area is 16:9.
/// The boxes cover the middle of each slot diamond, which in the screenshots is 67–80% prompt color when lit and 74–84% grey when unlit.
/// </remarks>
public sealed record SlotLayout
{
    private const double ReferenceWidth = 2560;
    private const double ReferenceHeight = 1440;

    public double LightCenterX { get; init; } = 2003 / ReferenceWidth;

    public double LightCenterY { get; init; } = 1235 / ReferenceHeight;

    public double HeavyCenterX { get; init; } = 2090 / ReferenceWidth;

    public double HeavyCenterY { get; init; } = 1235 / ReferenceHeight;

    /// <summary>Side of each square box, as a share of the client height.</summary>
    public double BoxSize { get; init; } = 40 / ReferenceHeight;

    /// <summary>Half the diagonal of a slot diamond, as a share of the client height. Sizes the ring the overlay draws around a slot.</summary>
    public double SlotRadius { get; init; } = 38 / ReferenceHeight;

    public PixelRect LightBox(int clientWidth, int clientHeight) => Box(LightCenterX, LightCenterY, clientWidth, clientHeight);

    public PixelRect HeavyBox(int clientWidth, int clientHeight) => Box(HeavyCenterX, HeavyCenterY, clientWidth, clientHeight);

    public PixelRect BoxFor(Combo combo, int clientWidth, int clientHeight) =>
        combo == Combo.Red ? LightBox(clientWidth, clientHeight) : HeavyBox(clientWidth, clientHeight);

    /// <summary>
    /// Only 16:9 is supported for now: other aspect ratios move the HUD in ways these shares don't describe.
    /// </summary>
    public static bool IsSupportedAspect(int width, int height) =>
        width > 0 && height > 0 && Math.Abs(width / (double)height / (16.0 / 9.0) - 1) <= 0.01;

    private PixelRect Box(double centerX, double centerY, int clientWidth, int clientHeight)
    {
        int size = Math.Max(4, (int)Math.Round(BoxSize * clientHeight));
        int x = (int)Math.Round(centerX * clientWidth - size / 2.0);
        int y = (int)Math.Round(centerY * clientHeight - size / 2.0);
        return new PixelRect(x, y, size, size);
    }
}
