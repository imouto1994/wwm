using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using TwoTone.App.Game;
using TwoTone.Core;
using TwoTone.Core.Detection;
using TwoTone.Core.State;
using static TwoTone.App.Native.NativeMethods;

namespace TwoTone.App.Overlay;

/// <summary>
/// A transparent, click-through, always-on-top window over the game's client area. It never takes focus.
/// </summary>
/// <remarks>
/// Sizes are designed for a 1440 px tall game and scale with the client height, like the game's HUD does.
/// </remarks>
internal partial class OverlayWindow : Window
{
    private const double ReferenceHeight = 1440;

    private static readonly Brush RedBrush = Frozen(Color.FromRgb(0xE2, 0x5A, 0x55));
    private static readonly Brush CyanBrush = Frozen(Color.FromRgb(0x6F, 0xD3, 0xDF));
    private static readonly Brush UnlitBrush = Frozen(Colors.White);
    private static readonly Brush UnknownBrush = Frozen(Color.FromRgb(0xFF, 0xD5, 0x4A));
    private static readonly Brush WaitingBrush = Frozen(Color.FromArgb(0x99, 0xFF, 0xFF, 0xFF));
    private static readonly Brush AdvisoryPillBrush = Frozen(Color.FromArgb(0xB3, 0x10, 0x14, 0x18));
    private static readonly Brush AutoPillBrush = Frozen(Color.FromArgb(0xE6, 0xC2, 0x68, 0x1D));
    private static readonly Brush OffPillBrush = Frozen(Color.FromArgb(0xB3, 0x50, 0x50, 0x50));

    private nint _handle;
    private GameGeometry? _placedOver;
    private bool _hiddenFromCapture;

    public OverlayWindow()
    {
        InitializeComponent();
    }

    /// <summary>
    /// Keeps the overlay out of screen captures. Only the monitor capture method needs it, since it would otherwise see the
    /// boxes and the ring drawn over the slots. Window capture only sees the game, so there the overlay stays visible to
    /// screenshots (Win+Shift+S), which bug reports rely on.
    /// </summary>
    public void SetHiddenFromCapture(bool hidden)
    {
        _hiddenFromCapture = hidden;
        if (_handle != 0) SetWindowDisplayAffinity(_handle, hidden ? WDA_EXCLUDEFROMCAPTURE : WDA_NONE);
    }

    public void PlaceOver(GameGeometry geometry)
    {
        _placedOver = geometry;
        if (_handle == 0) return;
        Root.Width = geometry.ClientWidth;
        Root.Height = geometry.ClientHeight;
        SetWindowPos(_handle, HWND_TOPMOST, geometry.ClientX, geometry.ClientY, geometry.ClientWidth, geometry.ClientHeight, SWP_NOACTIVATE);
    }

    /// <summary>Re-asserts the topmost position, in case another topmost window was raised above the overlay.</summary>
    public void KeepOnTop()
    {
        if (_handle != 0) SetWindowPos(_handle, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
    }

    public void Clear() => Root.Visibility = Visibility.Hidden;

    public void Render(OverlayModel model)
    {
        Root.Visibility = Visibility.Visible;

        int width = model.Geometry.ClientWidth;
        int height = model.Geometry.ClientHeight;
        double scale = height / ReferenceHeight;

        RenderCue(model, width, height, scale);
        RenderRing(model, width, height, scale);
        RenderDetectionBoxes(model, width, height, scale);
        RenderModeIndicator(model, height, scale);
        RenderStatus(model, height, scale);
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);

        _handle = new WindowInteropHelper(this).Handle;
        nint style = GetWindowLongPtr(_handle, GWL_EXSTYLE);
        SetWindowLongPtr(_handle, GWL_EXSTYLE, style | WS_EX_TRANSPARENT | WS_EX_LAYERED | WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW);

        SetHiddenFromCapture(_hiddenFromCapture);

        ApplyDpi(VisualTreeHelper.GetDpi(this));
    }

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        ApplyDpi(newDpi);

        // WPF moves the window to the rectangle Windows suggests for the new DPI; put it back over the game afterwards.
        Dispatcher.InvokeAsync(() =>
        {
            if (_placedOver is { } geometry) PlaceOver(geometry);
        });
    }

    // Lets every child use the physical pixels the game and the capture use. A layout (not render) transform, so the
    // canvas, sized in physical pixels, still fits the window's smaller size in DIPs and isn't clipped at high DPI.
    private void ApplyDpi(DpiScale dpi) => Root.LayoutTransform = new ScaleTransform(1 / dpi.DpiScaleX, 1 / dpi.DpiScaleY);

    private void RenderCue(OverlayModel model, int width, int height, double scale)
    {
        bool waiting = model.Advice.Pick is null;
        if (!model.DetectionOn || model.Advice.Reason == AdviceReason.HudHidden || (waiting && model.BuffFor is null))
        {
            CuePlate.Visibility = Visibility.Collapsed;
            return;
        }

        var overlay = model.Settings.Overlay;
        CuePlate.Visibility = Visibility.Visible;
        CuePlate.RenderTransform = new ScaleTransform(scale * overlay.CueScale, scale * overlay.CueScale);
        Canvas.SetLeft(CuePlate, overlay.CueX * width);
        Canvas.SetTop(CuePlate, overlay.CueY * height);

        if (model.Advice.Pick is { } pick)
        {
            Brush color = ColorOf(pick);
            string button = InputNames.Of(pick == Combo.Red ? model.Settings.Inputs.Light : model.Settings.Inputs.Heavy);

            // Solid when the pick gets the cross-buff bonus, hollow when it starts a new chain.
            CueDiamond.Stroke = color;
            CueDiamond.Fill = model.Advice.Boosted ? color : Brushes.Transparent;
            CueTitle.Text = pick == Combo.Red ? "LIGHT" : "HEAVY";
            CueButton.Text = button;
            CueSubtitle.Text = (pick == Combo.Red ? "Rainhush Verdict" : "Windcalm Plunder") + (model.Advice.Boosted ? " · bonus" : " · new chain");
            CueAction.Text = ActionText(model, button);
        }
        else
        {
            CueDiamond.Stroke = WaitingBrush;
            CueDiamond.Fill = Brushes.Transparent;
            CueTitle.Text = "WAITING";
            CueButton.Text = string.Empty;
            CueSubtitle.Text = "No Varied Combo ready";
            CueAction.Text = string.Empty;
        }

        LethalChip.Visibility = model.Offered.SingleLit ? Visibility.Visible : Visibility.Collapsed;

        if (model.BuffFor is { } buffFor && model.BuffRemaining > TimeSpan.Zero)
        {
            BuffFill.Fill = ColorOf(buffFor);
            BuffScale.ScaleX = Math.Clamp(model.BuffRemaining / model.BuffWindow, 0, 1);

            // Red grants Clear Law (boosts the next cyan); cyan grants Noble Path (boosts the next red).
            string buffName = buffFor == Combo.Cyan ? "Clear Law" : "Noble Path";
            BuffText.Text = $"{buffName} {model.BuffRemaining.TotalSeconds:0.0} s";
        }
        else
        {
            BuffScale.ScaleX = 0;
            BuffText.Text = "No buff waiting";
        }
    }

    private static string ActionText(OverlayModel model, string button) => model.Mode switch
    {
        AppMode.OnKey => $"{InputNames.Of(model.Settings.Inputs.VariedKey)} → {button}",
        AppMode.Instant => $"Auto: {button}",
        _ => model.Advice.Boosted ? $"Press {button}" : $"Start chain: {button}",
    };

    private void RenderRing(OverlayModel model, int width, int height, double scale)
    {
        if (!model.DetectionOn || !model.Settings.Overlay.ShowRing || model.Advice.Pick is not { } pick || !model.Offered.IsLit(pick))
        {
            SlotRing.Visibility = Visibility.Collapsed;
            return;
        }

        // Drawn just outside the slot diamond, so it never covers the pixels the detector reads.
        PixelRect box = model.Settings.Layout.BoxFor(pick, width, height);
        double radius = model.Settings.Layout.SlotRadius * height + 10 * scale;
        SlotRing.Points = new PointCollection
        {
            new Point(box.CenterX, box.CenterY - radius),
            new Point(box.CenterX + radius, box.CenterY),
            new Point(box.CenterX, box.CenterY + radius),
            new Point(box.CenterX - radius, box.CenterY),
        };
        SlotRing.StrokeThickness = Math.Max(2, 4 * scale);
        SlotRing.Visibility = Visibility.Visible;
    }

    private void RenderDetectionBoxes(OverlayModel model, int width, int height, double scale)
    {
        bool show = model.DetectionOn && model.Settings.Overlay.ShowDetectionBoxes;
        var layout = model.Settings.Layout;
        PlaceBox(LightBox, LightBoxLabel, show, layout.LightBox(width, height), model.Frame.Light, model.LightSample, "Light (red)", RedBrush, scale, line: 2);
        PlaceBox(HeavyBox, HeavyBoxLabel, show, layout.HeavyBox(width, height), model.Frame.Heavy, model.HeavySample, "Heavy (cyan)", CyanBrush, scale, line: 1);
    }

    private static void PlaceBox(
        Rectangle rect, TextBlock label, bool show, PixelRect box, SlotState state, SlotSample sample, string name, Brush litBrush, double scale, int line)
    {
        Visibility visibility = show ? Visibility.Visible : Visibility.Collapsed;
        rect.Visibility = visibility;
        label.Visibility = visibility;
        if (!show) return;

        rect.Width = box.Width;
        rect.Height = box.Height;
        rect.Stroke = state switch
        {
            SlotState.Lit => litBrush,
            SlotState.Unlit => UnlitBrush,
            _ => UnknownBrush,
        };
        Canvas.SetLeft(rect, box.X);
        Canvas.SetTop(rect, box.Y);

        // The two slots are close together, so their labels stack above them on separate lines.
        label.FontSize = Math.Max(11, 13 * scale);
        label.Text = $"{name}: {state} · color {sample.ColorShare:P0} · grey {sample.GreyShare:P0} · avg hue {sample.MeanHue:0}° sat {sample.MeanSaturation:0.00}";
        Canvas.SetLeft(label, box.X);
        Canvas.SetTop(label, box.Y - line * label.FontSize * 1.7);
    }

    private void RenderModeIndicator(OverlayModel model, int height, double scale)
    {
        // Mode 2 always shows it: it's the reminder that the app may press buttons. The setting only hides it otherwise.
        bool autoActive = model.DetectionOn && model.Mode != AppMode.Advisory;
        if (!autoActive && !model.Settings.Overlay.ShowModeIndicator)
        {
            ModePill.Visibility = Visibility.Collapsed;
            return;
        }

        (string text, Brush background) = (model.DetectionOn, model.Mode) switch
        {
            (false, _) => ("TwoTone · detection off", OffPillBrush),
            (true, AppMode.OnKey) => ($"TwoTone · Mode 2: on {InputNames.Of(model.Settings.Inputs.VariedKey)}", AutoPillBrush),
            (true, AppMode.Instant) => ("TwoTone · Mode 2: instant", AutoPillBrush),
            _ => ("TwoTone · Mode 1: advisory", AdvisoryPillBrush),
        };

        ModePill.Background = background;
        ModeText.Text = text;
        ModeDetailText.Text = model.ModeDetail ?? string.Empty;
        ModeDetailText.Visibility = model.ModeDetail is null ? Visibility.Collapsed : Visibility.Visible;

        // Below the game's own top-right icons.
        ModePill.RenderTransform = new ScaleTransform(scale, scale);
        ModePill.Visibility = Visibility.Visible;
        Canvas.SetRight(ModePill, 24 * scale);
        Canvas.SetTop(ModePill, 0.10 * height);
    }

    private void RenderStatus(OverlayModel model, int height, double scale)
    {
        if (model.Status is null)
        {
            StatusPlate.Visibility = Visibility.Collapsed;
            return;
        }

        StatusText.Text = $"TwoTone · {model.Status}";
        StatusPlate.RenderTransform = new ScaleTransform(scale, scale);
        StatusPlate.Visibility = Visibility.Visible;
        Canvas.SetLeft(StatusPlate, 24 * scale);
        Canvas.SetTop(StatusPlate, 0.14 * height);
    }

    private static Brush ColorOf(Combo combo) => combo == Combo.Red ? RedBrush : CyanBrush;

    private static Brush Frozen(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }
}
