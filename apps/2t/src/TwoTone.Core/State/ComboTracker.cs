using TwoTone.Core.Detection;

namespace TwoTone.Core.State;

/// <summary>
/// Works out which Varied Combo was cast last, and when, from slot frames and attack presses.
/// </summary>
/// <remarks>
/// Both slots go dark on any cast, so the slots alone can't say which combo was used. When a lit slot goes dark while the
/// HUD is readable (and it isn't a momentary misread, see <see cref="IsMisread"/>), the tracker counts the latest Light or
/// Heavy press as the cast, if that color was lit during the prompt and the press is recent. The cast time is the frame where the slot went dark: that is when the combo started, which is
/// when the game spends and grants the cross-buff.
/// </remarks>
public sealed class ComboTracker
{
    // A covered HUD (menu, map, cutscene) lasting longer than this ends the open prompt, so a click made in a menu can
    // never be counted. Shorter stretches are the prompt's own fade animation and keep the prompt open.
    private static readonly TimeSpan UnknownGrace = TimeSpan.FromMilliseconds(500);

    // Players often press the Varied Combo during the trigger skill's animation, before the prompt even shows, and the
    // game buffers it. A press this recent still counts; an older one belongs to an earlier plain attack, e.g. before a
    // prompt that later timed out.
    private static readonly TimeSpan PressLifetime = TimeSpan.FromSeconds(2);

    // When Lethal moves to the other color, the new slot can light a few frames before the old one reads dark (lit is
    // accepted at once, unlit only after a stable stretch). A slot that lit up this recently is taking over, not a misread.
    private static readonly TimeSpan HandOverWindow = TimeSpan.FromMilliseconds(500);

    private PromptFrame _last = PromptFrame.Hidden(TimeSpan.Zero);
    private bool _redWasLit;
    private bool _cyanWasLit;
    private TimeSpan _redLitSince;
    private TimeSpan _cyanLitSince;
    private bool _redLitInPrompt;
    private bool _cyanLitInPrompt;
    private (Combo Combo, TimeSpan At)? _lastPress;
    private TimeSpan? _unknownSince;

    public Combo? LastCast { get; private set; }

    public TimeSpan LastCastAt { get; private set; }

    /// <summary>
    /// Records a Light (red) or Heavy (cyan) press, from the player or from Mode 2.
    /// </summary>
    public void OnPress(Combo combo, TimeSpan at)
    {
        // Presses made while the HUD is hidden are menu clicks, never casts.
        if (!_last.AnyUnknown) _lastPress = (combo, at);
    }

    /// <summary>
    /// Feeds the next frame. Returns the combo that was just cast, if this frame shows one.
    /// </summary>
    public Combo? OnFrame(PromptFrame frame)
    {
        _last = frame;

        if (frame.AnyUnknown)
        {
            _unknownSince ??= frame.At;
            if (frame.At - _unknownSince.Value > UnknownGrace) ClearPrompt();
            return null;
        }

        _unknownSince = null;

        bool redWentDark = _redWasLit && !frame.RedLit;
        bool cyanWentDark = _cyanWasLit && !frame.CyanLit;
        if (frame.RedLit && !_redWasLit) _redLitSince = frame.At;
        if (frame.CyanLit && !_cyanWasLit) _cyanLitSince = frame.At;
        Combo? cast = null;

        if ((redWentDark || cyanWentDark) && !IsMisread(redWentDark, cyanWentDark, frame))
        {
            // If no press qualifies (e.g. the combo was cast with a key the settings don't know), Lethal still tells:
            // it lights only the color opposite to the one just cast.
            cast = RecentPress(frame.At) ?? InferFromLethal(redWentDark, cyanWentDark, frame);
            _lastPress = null;
            _redLitInPrompt = false;
            _cyanLitInPrompt = false;
        }

        _redWasLit = frame.RedLit;
        _cyanWasLit = frame.CyanLit;
        _redLitInPrompt |= frame.RedLit;
        _cyanLitInPrompt |= frame.CyanLit;

        if (cast is { } combo)
        {
            LastCast = combo;
            LastCastAt = frame.At;
        }

        return cast;
    }

    // A cast darkens both slots (outside Lethal) or hands Lethal over to the other slot, which then has only just lit up.
    // One slot going dark while the other has been lit all along is the pale cyan misread for a moment; counting it would
    // record a cast that never happened and keep suggesting the opposite color for a whole buff window.
    private bool IsMisread(bool redWentDark, bool cyanWentDark, PromptFrame frame)
    {
        if (redWentDark && frame.CyanLit) return !TookOver(_cyanLitSince, _redLitSince, frame.At);
        if (cyanWentDark && frame.RedLit) return !TookOver(_redLitSince, _cyanLitSince, frame.At);
        return false;
    }

    private static bool TookOver(TimeSpan stillLitSince, TimeSpan wentDarkLitSince, TimeSpan now) =>
        stillLitSince > wentDarkLitSince && now - stillLitSince <= HandOverWindow;

    // Only a press of a color the prompt offered can have cast that Varied Combo; any other press is a plain attack.
    private Combo? RecentPress(TimeSpan now)
    {
        if (_lastPress is not { } press || now - press.At > PressLifetime) return null;
        bool offered = press.Combo == Combo.Red ? _redLitInPrompt : _cyanLitInPrompt;
        return offered ? press.Combo : null;
    }

    private static Combo? InferFromLethal(bool redWentDark, bool cyanWentDark, PromptFrame frame)
    {
        if (redWentDark && frame.CyanLit && !frame.RedLit) return Combo.Red;
        if (cyanWentDark && frame.RedLit && !frame.CyanLit) return Combo.Cyan;
        return null;
    }

    private void ClearPrompt()
    {
        _redWasLit = false;
        _cyanWasLit = false;
        _redLitInPrompt = false;
        _cyanLitInPrompt = false;
        _lastPress = null;
    }
}
