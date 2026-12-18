namespace TwoTone.Core.Settings;

public enum InputDevice
{
    Mouse,
    Keyboard,
}

public enum MouseButton
{
    Left,
    Right,
    Middle,

    /// <summary>Mouse 4, usually the back side button.</summary>
    X1,

    /// <summary>Mouse 5, usually the front side button.</summary>
    X2,
}

/// <summary>
/// A mouse button or keyboard key, as the game is bound to it.
/// </summary>
public sealed record InputBinding
{
    public InputDevice Device { get; init; }

    public MouseButton Button { get; init; }

    /// <summary>Windows virtual-key code, for keyboard bindings.</summary>
    public int VirtualKey { get; init; }

    public static InputBinding Mouse(MouseButton button) => new() { Device = InputDevice.Mouse, Button = button };

    public static InputBinding Key(int virtualKey) => new() { Device = InputDevice.Keyboard, VirtualKey = virtualKey };

    // Only the field that matters for the device counts, so a hand-edited settings file with a stray value still matches.
    public bool Equals(InputBinding? other) =>
        other is not null && Device == other.Device && (Device == InputDevice.Mouse ? Button == other.Button : VirtualKey == other.VirtualKey);

    public override int GetHashCode() => Device == InputDevice.Mouse ? HashCode.Combine(Device, Button) : HashCode.Combine(Device, VirtualKey);
}
