using TwoTone.Core.Settings;

namespace TwoTone.App;

internal static class InputNames
{
    public static string Of(InputBinding binding) => binding.Device == InputDevice.Mouse
        ? binding.Button switch
        {
            MouseButton.Left => "Left click",
            MouseButton.Right => "Right click",
            MouseButton.Middle => "Middle click",
            MouseButton.X1 => "Mouse 4",
            _ => "Mouse 5",
        }
        : System.Windows.Input.KeyInterop.KeyFromVirtualKey(binding.VirtualKey).ToString();
}
