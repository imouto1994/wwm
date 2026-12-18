using TwoTone.Core.Detection;

namespace TwoTone.Core.State;

public enum AdviceReason
{
    /// <summary>The HUD can't be read (menu, map, cutscene, game in the background).</summary>
    HudHidden,

    /// <summary>No Varied Combo is available.</summary>
    NoPrompt,

    /// <summary>Only one slot is lit (Lethal alternation), so there is nothing to choose.</summary>
    OnlyOption,

    /// <summary>The buff from the last cast is waiting for the opposite color.</summary>
    CrossBuffUp,

    /// <summary>The last cast's buff ran out; a new chain starts.</summary>
    BuffExpired,

    /// <summary>No cast seen yet (e.g. the app started mid-fight); a new chain starts.</summary>
    NoHistory,
}

/// <param name="Pick">The combo to use next, or null when there is none to use.</param>
/// <param name="Boosted">Whether the pick gets the cross-buff bonus. Drives the solid vs hollow cue.</param>
public readonly record struct Advice(Combo? Pick, bool Boosted, AdviceReason Reason);

/// <summary>
/// Picks the next Varied Combo.
/// </summary>
/// <remarks>
/// While the buff is up, use the opposite of the last combo. When no buff is waiting, start a new chain with
/// <see cref="ComboSettings.ChainStarter"/>: the first combo of a chain never gets the bonus, so it should be the weaker one.
/// Inside Lethal the game lights one slot at a time and the app just follows it.
/// </remarks>
public static class DecisionEngine
{
    public static Advice Decide(PromptFrame prompt, Combo? lastCast, TimeSpan lastCastAt, TimeSpan now, ComboSettings settings)
    {
        // A covered HUD must never read as "no prompt" or as a pick.
        if (prompt.AnyUnknown) return new Advice(null, false, AdviceReason.HudHidden);
        if (!prompt.AnyLit) return new Advice(null, false, AdviceReason.NoPrompt);

        Combo? waitingFor = BuffWaitingFor(lastCast, lastCastAt, now, settings);

        if (prompt.SingleLit)
        {
            Combo only = prompt.RedLit ? Combo.Red : Combo.Cyan;
            return new Advice(only, waitingFor == only, AdviceReason.OnlyOption);
        }

        if (waitingFor is { } boosted) return new Advice(boosted, true, AdviceReason.CrossBuffUp);

        return new Advice(settings.ChainStarter, false, lastCast is null ? AdviceReason.NoHistory : AdviceReason.BuffExpired);
    }

    /// <summary>
    /// The combo the next prompt should get, known before any prompt shows: the opposite of the last cast while its buff
    /// is up, otherwise the chain starter. In Lethal the game lights exactly that opposite color, so it matches there too.
    /// </summary>
    public static Combo NextPick(Combo? lastCast, TimeSpan lastCastAt, TimeSpan now, ComboSettings settings) =>
        BuffWaitingFor(lastCast, lastCastAt, now, settings) ?? settings.ChainStarter;

    /// <summary>
    /// The color the last cast's buff boosts, while it still counts (the safety margin is taken off its end).
    /// </summary>
    public static Combo? BuffWaitingFor(Combo? lastCast, TimeSpan lastCastAt, TimeSpan now, ComboSettings settings)
    {
        if (lastCast is not { } last) return null;
        return now - lastCastAt < settings.BuffWindow - settings.SafetyMargin ? last.Opposite() : null;
    }

    /// <summary>
    /// Time left on the last cast's buff, for the timer bar. Zero when there is none.
    /// </summary>
    public static TimeSpan BuffRemaining(Combo? lastCast, TimeSpan lastCastAt, TimeSpan now, ComboSettings settings)
    {
        if (lastCast is null) return TimeSpan.Zero;
        TimeSpan remaining = settings.BuffWindow - (now - lastCastAt);
        return remaining > TimeSpan.Zero ? remaining : TimeSpan.Zero;
    }
}
