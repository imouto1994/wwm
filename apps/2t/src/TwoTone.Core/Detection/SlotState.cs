namespace TwoTone.Core.Detection;

/// <summary>
/// What one HUD attack slot shows.
/// </summary>
public enum SlotState
{
    /// <summary>
    /// Neither lit nor the grey unlit diamond: the HUD is hidden or covered (menu, map, cutscene, death screen).
    /// Never treat this as "dark", or a click in a menu could count as a cast.
    /// </summary>
    Unknown,

    /// <summary>The grey diamond of an idle slot.</summary>
    Unlit,

    /// <summary>The slot glows in its prompt color (red for Light, cyan for Heavy).</summary>
    Lit,
}
