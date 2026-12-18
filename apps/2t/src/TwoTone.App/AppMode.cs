namespace TwoTone.App;

/// <summary>
/// What the app does with its pick. Never saved: the app always starts in <see cref="Advisory"/>.
/// </summary>
internal enum AppMode
{
    /// <summary>Mode 1: show the cue only.</summary>
    Advisory,

    /// <summary>Mode 2: when the player presses the Varied key, press the suggested attack for them.</summary>
    OnKey,

    /// <summary>Mode 2: press the suggested attack as soon as a prompt is stable.</summary>
    Instant,
}
