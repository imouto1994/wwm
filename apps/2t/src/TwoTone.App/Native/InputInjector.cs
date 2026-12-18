using System.Runtime.InteropServices;
using TwoTone.Core.Settings;
using static TwoTone.App.Native.NativeMethods;

namespace TwoTone.App.Native;

/// <summary>
/// Presses a mouse button or key for Mode 2 with plain <c>SendInput</c>. It doesn't try to hide from the anti-cheat in any way.
/// </summary>
internal static class InputInjector
{
    // Games that read button state once per frame miss a click released within the same frame, so hold it for a couple of frames.
    private static readonly TimeSpan HoldTime = TimeSpan.FromMilliseconds(30);

    /// <summary>
    /// Presses and releases the button. Returns null on success, or why Windows refused the input.
    /// </summary>
    public static async Task<string?> PressAsync(InputBinding binding)
    {
        string? error = Send(binding, down: true);
        await Task.Delay(HoldTime);

        // Always release, even if the press failed, so a button can never be left held down.
        return Send(binding, down: false) ?? error;
    }

    private static unsafe string? Send(InputBinding binding, bool down)
    {
        INPUT input = binding.Device == InputDevice.Mouse ? MouseInput(binding.Button, down) : KeyboardInput(binding.VirtualKey, down);

        // 0 means Windows blocked it, e.g. the app isn't elevated while the game is (error 5, access denied).
        return SendInput(1, &input, sizeof(INPUT)) == 1 ? null : $"Windows refused the input (SendInput error {Marshal.GetLastPInvokeError()})";
    }

    private static INPUT MouseInput(MouseButton button, bool down)
    {
        (uint flags, uint data) = button switch
        {
            MouseButton.Left => (down ? MOUSEEVENTF_LEFTDOWN : MOUSEEVENTF_LEFTUP, 0u),
            MouseButton.Right => (down ? MOUSEEVENTF_RIGHTDOWN : MOUSEEVENTF_RIGHTUP, 0u),
            MouseButton.Middle => (down ? MOUSEEVENTF_MIDDLEDOWN : MOUSEEVENTF_MIDDLEUP, 0u),
            MouseButton.X1 => (down ? MOUSEEVENTF_XDOWN : MOUSEEVENTF_XUP, XBUTTON1),
            _ => (down ? MOUSEEVENTF_XDOWN : MOUSEEVENTF_XUP, XBUTTON2),
        };

        return new INPUT
        {
            Type = INPUT_MOUSE,
            Mouse = new MOUSEINPUT { Flags = flags, MouseData = data, ExtraInfo = (nint)RawInputObserver.InjectedMarker },
        };
    }

    private static INPUT KeyboardInput(int virtualKey, bool down) => new()
    {
        Type = INPUT_KEYBOARD,
        Keyboard = new KEYBDINPUT
        {
            // Both the virtual key and the scan code, like AutoHotkey sends, since some games only read one of them.
            Vk = (ushort)virtualKey,
            Scan = (ushort)MapVirtualKey((uint)virtualKey, MAPVK_VK_TO_VSC),
            Flags = down ? 0 : KEYEVENTF_KEYUP,
            ExtraInfo = (nint)RawInputObserver.InjectedMarker,
        },
    };
}
