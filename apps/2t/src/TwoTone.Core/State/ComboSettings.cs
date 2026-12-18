using System.Text.Json.Serialization;

namespace TwoTone.Core.State;

/// <summary>
/// The cross-buff rules the decision depends on.
/// </summary>
public sealed record ComboSettings
{
    /// <summary>
    /// How long Clear Law / Noble Path last: 5 s at Sacred Sunderpoint Tier 1–3, 8 s from Tier 4.
    /// </summary>
    public double BuffWindowSeconds { get; init; } = 8;

    /// <summary>
    /// The buff is spent as the combo starts, so this only has to cover input and capture timing.
    /// </summary>
    public double SafetyMarginSeconds { get; init; } = 0.2;

    /// <summary>
    /// The combo that starts a new chain when no buff is waiting. The first combo of a chain never gets the bonus,
    /// so it should be the weaker one (cyan by the owner's testing) to let the bonus land on the stronger one.
    /// </summary>
    public Combo ChainStarter { get; init; } = Combo.Cyan;

    [JsonIgnore]
    public TimeSpan BuffWindow => TimeSpan.FromSeconds(BuffWindowSeconds);

    [JsonIgnore]
    public TimeSpan SafetyMargin => TimeSpan.FromSeconds(SafetyMarginSeconds);
}
