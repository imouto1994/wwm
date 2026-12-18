using System.Windows.Input;
using static TwoTone.App.Native.NativeMethods;

namespace TwoTone.App.Native;

/// <summary>
/// Global hotkeys through <c>RegisterHotKey</c>. Registered keys are taken from the game while the app runs, so they can be rebound.
/// </summary>
internal sealed class HotkeyManager(nint window)
{
    private readonly Dictionary<int, Action> _actions = new();
    private int _nextId = 1;

    /// <summary>
    /// Registers a hotkey like <c>F7</c> or <c>Ctrl+Shift+F7</c>. Returns false if the text isn't a valid hotkey or another app owns it.
    /// </summary>
    public bool Register(string gesture, Action action)
    {
        if (!TryParse(gesture, out uint modifiers, out uint virtualKey)) return false;

        int id = _nextId++;
        if (!RegisterHotKey(window, id, modifiers | MOD_NOREPEAT, virtualKey)) return false;

        _actions[id] = action;
        return true;
    }

    public void UnregisterAll()
    {
        foreach (int id in _actions.Keys) UnregisterHotKey(window, id);
        _actions.Clear();
    }

    public void Handle(int id)
    {
        if (_actions.TryGetValue(id, out Action? action)) action();
    }

    public static bool TryParse(string gesture, out uint modifiers, out uint virtualKey)
    {
        modifiers = 0;
        virtualKey = 0;
        string[] parts = gesture.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length == 0) return false;

        foreach (string part in parts[..^1])
        {
            switch (part.ToLowerInvariant())
            {
                case "ctrl" or "control": modifiers |= MOD_CONTROL; break;
                case "alt": modifiers |= MOD_ALT; break;
                case "shift": modifiers |= MOD_SHIFT; break;
                case "win": modifiers |= MOD_WIN; break;
                default: return false;
            }
        }

        // Enum.TryParse also accepts plain numbers ("7" would be Key.Pause); only key names are hotkeys.
        if (int.TryParse(parts[^1], out _)) return false;
        if (!Enum.TryParse(parts[^1], ignoreCase: true, out Key key) || key == Key.None) return false;
        virtualKey = (uint)KeyInterop.VirtualKeyFromKey(key);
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
}
