using System.IO;

namespace TwoTone.App;

/// <summary>
/// Where the app keeps its files: <c>%AppData%\TwoTone</c>.
/// </summary>
internal static class AppPaths
{
    public static string Root { get; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "TwoTone");

    public static string Settings { get; } = Path.Combine(Root, "settings.json");

    /// <summary>Every input Mode 2 sent, so the player can see exactly what the app did.</summary>
    public static string InputLog { get; } = Path.Combine(Root, "input-log.txt");

    public static string AppLog { get; } = Path.Combine(Root, "app.log");

    public static string Recordings { get; } = Path.Combine(Root, "recordings");
}
