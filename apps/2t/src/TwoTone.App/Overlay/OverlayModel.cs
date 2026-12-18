using TwoTone.App.Game;
using TwoTone.Core;
using TwoTone.Core.Detection;
using TwoTone.Core.Settings;
using TwoTone.Core.State;

namespace TwoTone.App.Overlay;

/// <summary>
/// Everything the overlay draws for one refresh.
/// </summary>
/// <param name="BuffFor">The color the waiting cross-buff boosts, or null when no buff is waiting.</param>
/// <param name="Status">A problem to show (unsupported aspect ratio, capture failure), or null.</param>
internal sealed record OverlayModel(
    GameGeometry Geometry,
    PromptFrame Frame,
    Advice Advice,
    Combo? BuffFor,
    TimeSpan BuffRemaining,
    TimeSpan BuffWindow,
    AppMode Mode,
    string? Status,
    SlotSample LightSample,
    SlotSample HeavySample,
    AppSettings Settings);
