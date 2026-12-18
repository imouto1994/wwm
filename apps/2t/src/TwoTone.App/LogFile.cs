using System.Globalization;
using System.IO;

namespace TwoTone.App;

/// <summary>
/// Appends timestamped lines to the app's local log files. Logging must never crash the app, so write errors are ignored.
/// </summary>
internal static class LogFile
{
    private static readonly Lock WriteLock = new();

    public static void Append(string path, string message)
    {
        try
        {
            lock (WriteLock)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.AppendAllText(path, $"{DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture)} {message}{Environment.NewLine}");
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }
}
