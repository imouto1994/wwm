namespace TwoTone.Core;

/// <summary>
/// The two Bellstrike Bolt Varied Combos. Red is Rainhush Verdict on the Light Attack slot;
/// Cyan is Windcalm Plunder on the Heavy Attack slot.
/// </summary>
public enum Combo
{
    Red,
    Cyan,
}

public static class ComboExtensions
{
    public static Combo Opposite(this Combo combo) => combo == Combo.Red ? Combo.Cyan : Combo.Red;
}
