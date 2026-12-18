using System.Windows.Input;
using InputBinding = TwoTone.Core.Settings.InputBinding;
using InputDevice = TwoTone.Core.Settings.InputDevice;

namespace TwoTone.App.Native;

/// <summary>
/// Global hotkeys, matched against the key presses Raw Input reports.
/// </summary>
/// <remarks>
/// <c>RegisterHotKey</c> can't be used: hotkeys registered that way don't fire while Where Winds Meet is in front, because
/// a game can opt out of them (Raw Input's <c>RIDEV_NOHOTKEYS</c>). The trade-off is that the keys also reach the game.
/// </remarks>
internal sealed class HotkeyManager(RawInputObserver input)
{
    // Raw Input reports the generic codes (VK_CONTROL, ...); the left / right codes are there in case a driver sends them.
    private static readonly (ModifierKeys Modifier, int[] VirtualKeys)[] Modifiers =
    [
        (ModifierKeys.Control, new[] { 0x11, 0xA2, 0xA3 }),
        (ModifierKeys.Alt, new[] { 0x12, 0xA4, 0xA5 }),
        (ModifierKeys.Shift, new[] { 0x10, 0xA0, 0xA1 }),
        (ModifierKeys.Windows, new[] { 0x5B, 0x5C }),
    ];

    private readonly List<Hotkey> _hotkeys = [];

    /// <summary>
    /// Adds a hotkey like <c>F7</c> or <c>Ctrl+Shift+F7</c>. Returns false if the text isn't a valid hotkey.
    /// </summary>
    public bool Register(string gesture, Action action)
    {
        if (!TryParse(gesture, out ModifierKeys modifiers, out int virtualKey)) return false;

        _hotkeys.Add(new Hotkey(modifiers, virtualKey, action));
        return true;
    }

    public void UnregisterAll() => _hotkeys.Clear();

    /// <summary>
    /// Runs the hotkey for a key press, if there is one. Returns true if the press was a hotkey.
    /// </summary>
    public bool Handle(InputBinding press)
    {
        if (press.Device != InputDevice.Keyboard) return false;

        ModifierKeys held = ModifierKeys.None;
        foreach ((ModifierKeys modifier, int[] virtualKeys) in Modifiers)
        {
            if (virtualKeys.Any(virtualKey => input.IsHeld(InputBinding.Key(virtualKey)))) held |= modifier;
        }

        foreach (Hotkey hotkey in _hotkeys)
        {
            // Modifiers must match exactly, as with RegisterHotKey: F8 doesn't fire while Ctrl is held.
            if (hotkey.VirtualKey != press.VirtualKey || hotkey.Modifiers != held) continue;

            hotkey.Action();
            return true;
        }

        return false;
    }

    public static bool TryParse(string gesture, out ModifierKeys modifiers, out int virtualKey)
    {
        modifiers = ModifierKeys.None;
        virtualKey = 0;
        string[] parts = gesture.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length == 0) return false;

        foreach (string part in parts[..^1])
        {
            switch (part.ToLowerInvariant())
            {
                case "ctrl" or "control": modifiers |= ModifierKeys.Control; break;
                case "alt": modifiers |= ModifierKeys.Alt; break;
                case "shift": modifiers |= ModifierKeys.Shift; break;
                case "win": modifiers |= ModifierKeys.Windows; break;
                default: return false;
            }
        }

        // Enum.TryParse also accepts plain numbers ("7" would be Key.Pause); only key names are hotkeys.
        if (int.TryParse(parts[^1], out _)) return false;
        if (!Enum.TryParse(parts[^1], ignoreCase: true, out Key key) || key == Key.None) return false;
        virtualKey = KeyInterop.VirtualKeyFromKey(key);
        return virtualKey != 0;
    }

    /// <summary>
    /// Builds the hotkey text for a key press, for the settings window.
    /// </summary>
    public static string Format(ModifierKeys modifiers, Key key)
    {
        List<string> parts = [];
        if (modifiers.HasFlag(ModifierKeys.Control)) parts.Add("Ctrl");
        if (modifiers.HasFlag(ModifierKeys.Alt)) parts.Add("Alt");
        if (modifiers.HasFlag(ModifierKeys.Shift)) parts.Add("Shift");
        if (modifiers.HasFlag(ModifierKeys.Windows)) parts.Add("Win");
        parts.Add(key.ToString());
        return string.Join('+', parts);
    }

    private readonly record struct Hotkey(ModifierKeys Modifiers, int VirtualKey, Action Action);
}
