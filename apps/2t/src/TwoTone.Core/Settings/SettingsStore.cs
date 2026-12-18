using System.Text.Json;
using System.Text.Json.Serialization;
using TwoTone.Core.Detection;
using TwoTone.Core.State;

namespace TwoTone.Core.Settings;

public static class SettingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    /// <summary>
    /// Reads the settings file. Never throws: a missing or broken file gives the defaults, so the app always starts.
    /// </summary>
    public static AppSettings Load(string path)
    {
        try
        {
            if (!File.Exists(path)) return new AppSettings();
            AppSettings? loaded = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(path), JsonOptions);
            return Normalize(loaded ?? new AppSettings());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return new AppSettings();
        }
    }

    public static void Save(string path, AppSettings settings)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);

        // Write to a temp file first so a crash mid-write can't leave a half-written settings file.
        string temp = path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(settings, JsonOptions));
        File.Move(temp, path, overwrite: true);
    }

    // Thresholds that used to be the defaults. Every settings file stores the thresholds, so a file holding one of these
    // was saved, not tuned, and moves to the current defaults; hand-tuned values are kept.
    private static readonly DetectionThresholds[] RetiredDefaultThresholds =
    [
        new() { RedMinSaturation = 0.22, CyanMinSaturation = 0.12, CyanMinHue = 165, CyanMaxHue = 205 },
        new() { CyanMinSaturation = 0.07, CyanMinHue = 165, CyanMaxHue = 205 },
    ];

    // A hand-edited file can set a section to null; fall back to that section's defaults instead of crashing later.
    private static AppSettings Normalize(AppSettings s) => s with
    {
        ProcessName = string.IsNullOrWhiteSpace(s.ProcessName) ? new AppSettings().ProcessName : s.ProcessName,
        MaxCaptureFps = s.MaxCaptureFps <= 0 ? 0 : Math.Clamp(s.MaxCaptureFps, 10, 1000),
        Combo = s.Combo is null
            ? new ComboSettings()
            : s.Combo with
            {
                BuffWindowSeconds = Math.Clamp(s.Combo.BuffWindowSeconds, 1, 30),
                SafetyMarginSeconds = Math.Clamp(s.Combo.SafetyMarginSeconds, 0, 1),
            },
        Detection = s.Detection is null || RetiredDefaultThresholds.Contains(s.Detection) ? new DetectionThresholds() : s.Detection,
        Layout = s.Layout ?? new SlotLayout(),
        Inputs = s.Inputs is null
            ? new InputSettings()
            : s.Inputs with
            {
                Light = s.Inputs.Light ?? new InputSettings().Light,
                Heavy = s.Inputs.Heavy ?? new InputSettings().Heavy,
                VariedKey = s.Inputs.VariedKey ?? new InputSettings().VariedKey,
            },
        Hotkeys = s.Hotkeys ?? new HotkeySettings(),
        Overlay = s.Overlay ?? new OverlaySettings(),
    };
}
