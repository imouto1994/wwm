using System.Diagnostics;
using ScreenCapture.NET;
using TwoTone.App.Game;
using TwoTone.Core;
using TwoTone.Core.Detection;
using TwoTone.Core.Settings;

namespace TwoTone.App.Capture;

/// <summary>
/// Captures the two slot boxes with ScreenCapture.NET (Windows Graphics Capture) and measures them on the capture thread.
/// </summary>
/// <remarks>
/// Only two small zones are copied from the GPU per frame. <see cref="WGCCaptureOptions.CaptureHdr"/> maps HDR frames back to
/// normal colors, so the color thresholds also hold with Windows HDR on.
/// <para>
/// Threading: <see cref="Start"/>, <see cref="Stop"/> and <see cref="UpdateGeometry"/> run on the UI thread. The capture thread
/// raises the events and must never wait for the UI thread, because <see cref="Stop"/> waits for the capture thread to finish.
/// </para>
/// </remarks>
internal sealed class SlotCapture : IDisposable
{
    private readonly WGCScreenCaptureService _service = new(new WGCCaptureOptions { CaptureHdr = true });
    private volatile Session? _session;
    private volatile DetectionThresholds _thresholds = new();
    private string? _lastStatus = string.Empty;

    /// <summary>
    /// Both slots were measured. Raised on the capture thread with the <see cref="Stopwatch"/> timestamp of the frame.
    /// </summary>
    public event Action<SlotSample, SlotSample, long>? Sampled;

    /// <summary>
    /// Raised on the capture thread for each new frame while <see cref="RecordCrops"/> is on, with copies of the two crops.
    /// </summary>
    public event Action<SlotCrop, SlotCrop, long>? CropsCaptured;

    /// <summary>The capture failed (a message) or works again (null). Raised on the capture thread, only on changes.</summary>
    public event Action<string?>? StatusChanged;

    public bool IsRunning => _session is not null;

    public bool RecordCrops { get; set; }

    public DetectionThresholds Thresholds
    {
        set => _thresholds = value;
    }

    /// <param name="maxFps">Frames per second to capture at most, or 0 to read every frame as it arrives.</param>
    public void Start(nint window, CaptureMethod method, SlotLayout layout, GameGeometry geometry, int maxFps)
    {
        Stop();

        // Used through the interface: its zone methods take ICaptureZone, while the class's own overloads want CaptureZone<ColorBGRA>.
        IScreenCapture? capture = null;
        try
        {
            capture = method == CaptureMethod.Window ? _service.GetWindowCapture(window) : _service.GetScreenCapture(FindDisplay(geometry));
            var session = new Session(capture, window, method, layout, geometry, maxFps);
            (CaptureRegion light, CaptureRegion heavy) = Regions(session);
            session.LightZone = capture.RegisterCaptureZone(light);
            session.HeavyZone = capture.RegisterCaptureZone(heavy);

            capture.Updated += (_, e) => OnUpdated(session, e);
            capture.DisplayChanged += (_, _) => OnDisplayChanged(session);

            // Without a target rate the loop waits for each new frame and wakes as soon as it arrives.
            session.Loop = new ScreenCaptureLoop(capture, maxFps > 0 ? (double)maxFps : null);
            _session = session;
            session.Loop.Start();
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or PlatformNotSupportedException)
        {
            capture?.Dispose();
            _session = null;
            ReportStatus($"Can't capture the game: {ex.Message}");
        }
    }

    /// <summary>
    /// Moves the zones after the game window moved or changed size.
    /// </summary>
    public void UpdateGeometry(GameGeometry geometry)
    {
        Session? session = _session;
        if (session is null || session.Geometry == geometry) return;

        // A monitor capture belongs to one display; a game moved to another monitor needs a new capture.
        if (session.Method == CaptureMethod.Monitor && !Contains(session.Capture.Display, geometry))
        {
            Start(session.Window, session.Method, session.Layout, geometry, session.MaxFps);
            return;
        }

        session.Geometry = geometry;
        FitZones(session);
    }

    public void Stop()
    {
        Session? session = _session;
        _session = null;
        if (session is null) return;

        session.Loop?.Stop();
        session.Loop?.Dispose();
        session.Capture.Dispose();
    }

    public void Dispose()
    {
        Stop();
        _service.Dispose();
    }

    // Slot boxes are measured in the client area; the captured frame starts at the window frame (window capture) or the monitor's corner.
    private static (CaptureRegion Light, CaptureRegion Heavy) Regions(Session session)
    {
        GameGeometry g = session.Geometry;
        (int originX, int originY) = session.Method == CaptureMethod.Window
            ? (g.OffsetInFrameX, g.OffsetInFrameY)
            : (g.ClientX - session.Capture.Display.X, g.ClientY - session.Capture.Display.Y);

        PixelRect light = session.Layout.LightBox(g.ClientWidth, g.ClientHeight).Offset(originX, originY);
        PixelRect heavy = session.Layout.HeavyBox(g.ClientWidth, g.ClientHeight).Offset(originX, originY);
        return (ToRegion(light), ToRegion(heavy));
    }

    private static CaptureRegion ToRegion(PixelRect rect) => new(rect.X, rect.Y, rect.Width, rect.Height);

    private static void FitZones(Session session)
    {
        if (session.LightZone is null || session.HeavyZone is null) return;

        (CaptureRegion light, CaptureRegion heavy) = Regions(session);
        try
        {
            session.Capture.UpdateCaptureZone(session.LightZone, light);
            session.Capture.UpdateCaptureZone(session.HeavyZone, heavy);
        }
        catch (Exception ex) when (ex is ArgumentOutOfRangeException or ObjectDisposedException)
        {
            // Mid-resize the zones may not fit yet, or the capture is being stopped; the next geometry update fits them again.
        }
    }

    // Raised on the capture thread before it writes the zones, e.g. after the window was resized.
    private static void OnDisplayChanged(Session session)
    {
        if (GameWindow.ReadGeometry(session.Window) is { } geometry) session.Geometry = geometry;
        FitZones(session);
    }

    private void OnUpdated(Session session, ScreenCaptureUpdatedEventArgs e)
    {
        if (e.Result is CaptureResult.Unavailable or CaptureResult.Failed)
        {
            ReportStatus($"Can't capture the game: {session.Capture.LastError?.Message ?? e.Result.ToString()}");
            return;
        }

        if (e.Result != CaptureResult.NewFrame) return;

        ICaptureZone? lightZone = session.LightZone;
        ICaptureZone? heavyZone = session.HeavyZone;
        if (lightZone is null || heavyZone is null || !lightZone.IsValid || !heavyZone.IsValid) return;

        long timestamp = Stopwatch.GetTimestamp();
        DetectionThresholds thresholds = _thresholds;
        bool record = RecordCrops;

        SlotSample light;
        SlotSample heavy;
        SlotCrop? lightCrop = null;
        SlotCrop? heavyCrop = null;

        using (CaptureFrame frame = lightZone.AcquireFrame())
        {
            light = SlotSampler.Measure(frame.RawBuffer, frame.Width, frame.Height, frame.Stride, Combo.Red, thresholds);
            if (record) lightCrop = SlotCrop.Copy(frame.RawBuffer, frame.Width, frame.Height, frame.Stride);
        }

        using (CaptureFrame frame = heavyZone.AcquireFrame())
        {
            heavy = SlotSampler.Measure(frame.RawBuffer, frame.Width, frame.Height, frame.Stride, Combo.Cyan, thresholds);
            if (record) heavyCrop = SlotCrop.Copy(frame.RawBuffer, frame.Width, frame.Height, frame.Stride);
        }

        ReportStatus(null);
        Sampled?.Invoke(light, heavy, timestamp);
        if (lightCrop is not null && heavyCrop is not null) CropsCaptured?.Invoke(lightCrop, heavyCrop, timestamp);
    }

    private void ReportStatus(string? status)
    {
        if (status == _lastStatus) return;
        _lastStatus = status;
        StatusChanged?.Invoke(status);
    }

    private Display FindDisplay(GameGeometry geometry)
    {
        foreach (Display display in _service.GetGraphicsCards().SelectMany(_service.GetDisplays))
        {
            if (Contains(display, geometry)) return display;
        }

        throw new InvalidOperationException("The game isn't on a monitor Windows Graphics Capture can see.");
    }

    private static bool Contains(Display display, GameGeometry geometry)
    {
        int centerX = geometry.ClientX + geometry.ClientWidth / 2;
        int centerY = geometry.ClientY + geometry.ClientHeight / 2;
        return centerX >= display.X && centerX < display.X + display.Width && centerY >= display.Y && centerY < display.Y + display.Height;
    }

    private sealed class Session(IScreenCapture capture, nint window, CaptureMethod method, SlotLayout layout, GameGeometry geometry, int maxFps)
    {
        // Written by the UI thread and the capture thread; a lock keeps the six fields of the struct from tearing.
        private readonly Lock _geometryLock = new();
        private GameGeometry _geometry = geometry;

        public IScreenCapture Capture { get; } = capture;

        public nint Window { get; } = window;

        public CaptureMethod Method { get; } = method;

        public SlotLayout Layout { get; } = layout;

        public int MaxFps { get; } = maxFps;

        public ICaptureZone? LightZone { get; set; }

        public ICaptureZone? HeavyZone { get; set; }

        public ScreenCaptureLoop? Loop { get; set; }

        public GameGeometry Geometry
        {
            get
            {
                lock (_geometryLock) return _geometry;
            }
            set
            {
                lock (_geometryLock) _geometry = value;
            }
        }
    }
}

/// <summary>
/// A copy of one slot box's BGRA pixels, kept after the capture frame is released.
/// </summary>
internal sealed record SlotCrop(byte[] Pixels, int Width, int Height, int Stride)
{
    public static SlotCrop Copy(ReadOnlySpan<byte> pixels, int width, int height, int stride) => new(pixels.ToArray(), width, height, stride);
}
