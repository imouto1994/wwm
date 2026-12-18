using TwoTone.App.Game;
using TwoTone.Core;
using TwoTone.Core.Detection;
using TwoTone.Core.Settings;
using TwoTone.Core.State;

namespace TwoTone.App.Overlay;

/// <summary>
/// Everything the overlay draws for one refresh.
/// </summary>
/// <param name="DetectionOn">When off, only the mode indicator and the status line are drawn.</param>
/// <param name="Frame">The slots as detected, for the debug boxes.</param>
/// <param name="Offered">The slots still on offer: a slot just pressed reads lit for a moment but is used up.</param>
/// <param name="BuffFor">The color the waiting cross-buff boosts, or null when no buff is waiting.</param>
/// <param name="ModeDetail">Second line of the mode indicator (Mode 2's last action, the last button seen), or null.</param>
/// <param name="Status">A message to show (unsupported aspect ratio, capture failure, a short notice), or null.</param>
internal sealed record OverlayModel(
    GameGeometry Geometry,
    bool DetectionOn,
    PromptFrame Frame,
    PromptFrame Offered,
    Advice Advice,
    Combo? BuffFor,
    TimeSpan BuffRemaining,
    TimeSpan BuffWindow,
    AppMode Mode,
    string? ModeDetail,
    string? Status,
    SlotSample LightSample,
    SlotSample HeavySample,
    AppSettings Settings);
