namespace TwoTone.Core.Detection;

/// <summary>
/// The stable state of both attack slots at one moment.
/// </summary>
/// <param name="Light">The Light Attack slot, which lights red for Rainhush Verdict.</param>
/// <param name="Heavy">The Heavy Attack slot, which lights cyan for Windcalm Plunder.</param>
/// <param name="At">When the frame was captured, on the app's clock.</param>
public readonly record struct PromptFrame(SlotState Light, SlotState Heavy, TimeSpan At)
{
    public bool AnyUnknown => Light == SlotState.Unknown || Heavy == SlotState.Unknown;

    public bool RedLit => Light == SlotState.Lit;

    public bool CyanLit => Heavy == SlotState.Lit;

    public bool AnyLit => RedLit || CyanLit;

    /// <summary>With Sacred Sunderpoint both slots light together outside Lethal, so a single lit slot means Lethal.</summary>
    public bool SingleLit => RedLit != CyanLit;

    public bool IsLit(Combo combo) => combo == Combo.Red ? RedLit : CyanLit;

    /// <summary>A frame for when the HUD can't be read at all (game in the background, detection paused).</summary>
    public static PromptFrame Hidden(TimeSpan at) => new(SlotState.Unknown, SlotState.Unknown, at);
}
