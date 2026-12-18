using TwoTone.Core.Detection;
using TwoTone.Core.State;

namespace TwoTone.Core.Settings;

public enum CaptureMethod
{
    /// <summary>Capture only the game window (Windows Graphics Capture). Works even while other windows cover it.</summary>
    Window,

    /// <summary>Capture the monitor the game is on. A fallback for setups where window capture comes back black.</summary>
    Monitor,
}

/// <summary>
/// Everything the user can change. Saved as JSON in <c>%AppData%\TwoTone\settings.json</c>; missing fields take these defaults.
/// </summary>
/// <remarks>
/// The mode (advisory or auto-trigger) is deliberately not stored: Mode 2 is off every time the app starts.
/// </remarks>
public sealed record AppSettings
{
    /// <summary>Process name of the game client (<c>wwm.exe</c>).</summary>
    public string ProcessName { get; init; } = "wwm";

    public CaptureMethod CaptureMethod { get; init; } = CaptureMethod.Window;

    /// <summary>
    /// Caps how many frames per second are captured, or 0 for every frame the game shows. A cap sleeps on the coarse
    /// Windows timer, which adds 15–30 ms before a new prompt is seen; without one, each frame is read as it arrives.
    /// </summary>
    public int MaxCaptureFps { get; init; }

    public ComboSettings Combo { get; init; } = new();

    public DetectionThresholds Detection { get; init; } = new();

    public SlotLayout Layout { get; init; } = new();

    public InputSettings Inputs { get; init; } = new();

    public HotkeySettings Hotkeys { get; init; } = new();

    public OverlaySettings Overlay { get; init; } = new();

    /// <summary>
    /// "Allow Mode 2" in Settings, next to the Terms of Use warning. Mode 2 can't be switched on without it.
    /// </summary>
    public bool AcceptedAutoTriggerTerms { get; init; }

    /// <summary>Saves the slot crops and per-frame readings, for tuning and bug reports.</summary>
    public bool DebugRecorder { get; init; }
}

public sealed record InputSettings
{
    /// <summary>Light Attack, which casts the red Varied Combo.</summary>
    public InputBinding Light { get; init; } = InputBinding.Mouse(MouseButton.Left);

    /// <summary>Heavy Attack, which casts the cyan Varied Combo. The owner binds it to the front side button.</summary>
    public InputBinding Heavy { get; init; } = InputBinding.Mouse(MouseButton.X2);

    /// <summary>The key that asks Mode 2 ("On my key") to cast the suggested combo.</summary>
    public InputBinding VariedKey { get; init; } = InputBinding.Mouse(MouseButton.X1);
}

/// <summary>
/// Global hotkeys, written like <c>F7</c> or <c>Ctrl+Shift+F7</c>.
/// </summary>
public sealed record HotkeySettings
{
    public string ToggleDetection { get; init; } = "F7";

    public string CycleMode { get; init; } = "F8";

    public string StopAll { get; init; } = "F9";
}

public sealed record OverlaySettings
{
    /// <summary>Left edge of the cue, as a share of the game area's width.</summary>
    public double CueX { get; init; } = 0.56;

    /// <summary>Top edge of the cue, as a share of the game area's height.</summary>
    public double CueY { get; init; } = 0.56;

    /// <summary>Size of the cue relative to its default size at any resolution.</summary>
    public double CueScale { get; init; } = 1.0;

    /// <summary>Draw a ring around the HUD slot of the suggested combo.</summary>
    public bool ShowRing { get; init; } = true;

    /// <summary>Show which mode is active in the top-right corner. Mode 2 always shows it, whatever this says.</summary>
    public bool ShowModeIndicator { get; init; } = true;

    /// <summary>Debug view: draw the two detection boxes and their live readings.</summary>
    public bool ShowDetectionBoxes { get; init; }
}
