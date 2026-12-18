using System.Diagnostics;
using static TwoTone.App.Native.NativeMethods;

namespace TwoTone.App.Game;

/// <summary>
/// Where the game's client area is, in physical pixels.
/// </summary>
/// <param name="FrameX">Left of the window as Windows Graphics Capture captures it (title bar and borders included, shadow excluded).</param>
/// <param name="FrameY">Top of that frame.</param>
public readonly record struct GameGeometry(int ClientX, int ClientY, int ClientWidth, int ClientHeight, int FrameX, int FrameY)
{
    /// <summary>Where the client area starts inside a captured window frame: (2, 45) in windowed mode in the reference screenshots, (0, 0) in Fullscreen.</summary>
    public int OffsetInFrameX => ClientX - FrameX;

    public int OffsetInFrameY => ClientY - FrameY;
}

/// <summary>
/// Finds the game window and reads its geometry.
/// </summary>
internal static class GameWindow
{
    public static nint Find(string processName)
    {
        Process[] processes = Process.GetProcessesByName(processName);
        try
        {
            return processes.Select(p => p.MainWindowHandle).FirstOrDefault(h => h != 0);
        }
        finally
        {
            foreach (Process process in processes) process.Dispose();
        }
    }

    public static bool IsAlive(nint window) => window != 0 && IsWindow(window);

    public static bool IsForeground(nint window) => window != 0 && GetForegroundWindow() == window;

    public static bool IsMinimized(nint window) => IsIconic(window);

    public static unsafe GameGeometry? ReadGeometry(nint window)
    {
        if (!GetClientRect(window, out RECT client) || client.Right <= 0 || client.Bottom <= 0) return null;

        POINT origin = default;
        if (!ClientToScreen(window, ref origin)) return null;

        // The same bounds ScreenCapture.NET sizes window frames by.
        RECT frame;
        if (DwmGetWindowAttribute(window, DWMWA_EXTENDED_FRAME_BOUNDS, &frame, sizeof(RECT)) < 0) frame = new RECT { Left = origin.X, Top = origin.Y };

        return new GameGeometry(origin.X, origin.Y, client.Right, client.Bottom, frame.Left, frame.Top);
    }
}
