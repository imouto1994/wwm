using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using TwoTone.Core.Detection;

namespace TwoTone.App.Capture;

/// <summary>
/// Saves what the detector sees, for tuning thresholds and for bug reports: every reading to a CSV file, and the two slot
/// crops as BMP files four times a second. Files go to <c>%AppData%\TwoTone\recordings\&lt;start time&gt;</c>.
/// </summary>
/// <remarks>
/// Called on the capture thread. BMP needs no encoder, so nothing here touches WPF off the UI thread.
/// </remarks>
internal sealed class DebugRecorder : IDisposable
{
    private static readonly long CropInterval = Stopwatch.Frequency / 4;

    private readonly Lock _lock = new();
    private readonly string _folder;
    private StreamWriter? _readings;
    private long _lastCropAt;

    public DebugRecorder(string recordingsFolder)
    {
        _folder = Path.Combine(recordingsFolder, DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture));
        Directory.CreateDirectory(Path.Combine(_folder, "crops"));
        _readings = new StreamWriter(Path.Combine(_folder, "readings.csv"), append: false, Encoding.UTF8);
        _readings.WriteLine("ms,light_red_share,light_grey_share,light_hue,light_sat,heavy_cyan_share,heavy_grey_share,heavy_hue,heavy_sat");
    }

    public string Folder => _folder;

    public void WriteReading(SlotSample light, SlotSample heavy, long timestamp)
    {
        lock (_lock)
        {
            _readings?.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"{Milliseconds(timestamp)},{Columns(light)},{Columns(heavy)}"));
        }
    }

    public void WriteCrops(SlotCrop light, SlotCrop heavy, long timestamp)
    {
        lock (_lock)
        {
            if (_readings is null || timestamp - _lastCropAt < CropInterval) return;
            _lastCropAt = timestamp;

            long ms = Milliseconds(timestamp);
            WriteBmp(Path.Combine(_folder, "crops", $"{ms}-light.bmp"), light);
            WriteBmp(Path.Combine(_folder, "crops", $"{ms}-heavy.bmp"), heavy);
        }
    }

    public void Dispose()
    {
        lock (_lock)
        {
            _readings?.Dispose();
            _readings = null;
        }
    }

    private static long Milliseconds(long timestamp) => timestamp * 1000 / Stopwatch.Frequency;

    private static string Columns(SlotSample s) =>
        string.Create(CultureInfo.InvariantCulture, $"{s.ColorShare:F3},{s.GreyShare:F3},{s.MeanHue:F0},{s.MeanSaturation:F3}");

    // 32-bit top-down BMP (negative height), which stores BGRA rows exactly as captured.
    private static void WriteBmp(string path, SlotCrop crop)
    {
        int rowBytes = crop.Width * 4;
        int imageSize = rowBytes * crop.Height;

        using var stream = new FileStream(path, FileMode.Create, FileAccess.Write);
        using var writer = new BinaryWriter(stream);
        writer.Write((byte)'B');
        writer.Write((byte)'M');
        writer.Write(54 + imageSize); // file size
        writer.Write(0); // reserved
        writer.Write(54); // pixel data offset
        writer.Write(40); // BITMAPINFOHEADER size
        writer.Write(crop.Width);
        writer.Write(-crop.Height);
        writer.Write((short)1); // planes
        writer.Write((short)32); // bits per pixel
        writer.Write(0); // BI_RGB
        writer.Write(imageSize);
        writer.Write(2835); // 72 DPI
        writer.Write(2835);
        writer.Write(0); // palette colors
        writer.Write(0); // important colors

        for (int y = 0; y < crop.Height; y++) writer.Write(crop.Pixels, y * crop.Stride, rowBytes);
    }
}
