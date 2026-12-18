using TwoTone.Core.Settings;
using static TwoTone.App.Native.NativeMethods;

namespace TwoTone.App.Native;

/// <summary>
/// Watches mouse buttons and keys system-wide through Raw Input, which is passive: nothing is hooked into the game.
/// </summary>
internal sealed class RawInputObserver
{
    /// <summary>
    /// Written into <c>dwExtraInfo</c> of every input the app sends, so the observer can tell the app's own clicks from the player's.
    /// </summary>
    public const uint InjectedMarker = 0x54574F54; // "TWOT"

    private static readonly (ushort Down, ushort Up, MouseButton Button)[] MouseFlags =
    [
        (RI_MOUSE_LEFT_BUTTON_DOWN, RI_MOUSE_LEFT_BUTTON_UP, MouseButton.Left),
        (RI_MOUSE_RIGHT_BUTTON_DOWN, RI_MOUSE_RIGHT_BUTTON_UP, MouseButton.Right),
        (RI_MOUSE_MIDDLE_BUTTON_DOWN, RI_MOUSE_MIDDLE_BUTTON_UP, MouseButton.Middle),
        (RI_MOUSE_BUTTON_4_DOWN, RI_MOUSE_BUTTON_4_UP, MouseButton.X1),
        (RI_MOUSE_BUTTON_5_DOWN, RI_MOUSE_BUTTON_5_UP, MouseButton.X2),
    ];

    private readonly HashSet<InputBinding> _held = [];

    /// <summary>A button or key the player pressed (never the app's own input). Raised on the UI thread.</summary>
    public event Action<InputBinding>? Pressed;

    public bool IsHeld(InputBinding binding) => _held.Contains(binding);

    public unsafe void Register(nint target)
    {
        RAWINPUTDEVICE* devices = stackalloc RAWINPUTDEVICE[2];
        devices[0] = new RAWINPUTDEVICE { UsagePage = 0x01, Usage = 0x02, Flags = RIDEV_INPUTSINK, Target = target }; // mouse
        devices[1] = new RAWINPUTDEVICE { UsagePage = 0x01, Usage = 0x06, Flags = RIDEV_INPUTSINK, Target = target }; // keyboard
        if (!RegisterRawInputDevices(devices, 2, (uint)sizeof(RAWINPUTDEVICE)))
            throw new InvalidOperationException($"Raw Input registration failed (error {System.Runtime.InteropServices.Marshal.GetLastPInvokeError()}).");
    }

    /// <summary>
    /// Handles a <c>WM_INPUT</c> message. The caller must still pass it on to <c>DefWindowProc</c>.
    /// </summary>
    public unsafe void HandleInput(nint rawInputHandle)
    {
        uint headerSize = (uint)sizeof(RAWINPUTHEADER);
        uint size = 0;
        if (GetRawInputData(rawInputHandle, RID_INPUT, null, &size, headerSize) != 0 || size == 0 || size > 1024) return;

        byte* buffer = stackalloc byte[(int)size];
        if (GetRawInputData(rawInputHandle, RID_INPUT, buffer, &size, headerSize) == uint.MaxValue) return;

        RAWINPUTHEADER* header = (RAWINPUTHEADER*)buffer;
        byte* data = buffer + headerSize;

        if (header->Type == RIM_TYPEMOUSE)
        {
            RAWMOUSE* mouse = (RAWMOUSE*)data;
            if (mouse->ExtraInformation == InjectedMarker || mouse->ButtonFlags == 0) return;

            foreach ((ushort down, ushort up, MouseButton button) in MouseFlags)
            {
                if ((mouse->ButtonFlags & down) != 0) OnDown(InputBinding.Mouse(button));
                if ((mouse->ButtonFlags & up) != 0) _held.Remove(InputBinding.Mouse(button));
            }
        }
        else if (header->Type == RIM_TYPEKEYBOARD)
        {
            RAWKEYBOARD* keyboard = (RAWKEYBOARD*)data;
            if (keyboard->ExtraInformation == InjectedMarker || keyboard->VKey == 0 || keyboard->VKey == 0xFF) return;

            InputBinding key = InputBinding.Key(keyboard->VKey);
            if ((keyboard->Flags & RI_KEY_BREAK) != 0) _held.Remove(key);
            else OnDown(key);
        }
    }

    private void OnDown(InputBinding binding)
    {
        // Held keys auto-repeat; only the first down is a press.
        if (_held.Add(binding)) Pressed?.Invoke(binding);
    }
}
