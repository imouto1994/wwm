using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using TwoTone.App.Capture;
using TwoTone.App.Game;
using TwoTone.App.Native;
using TwoTone.App.Overlay;
using TwoTone.Core;
using TwoTone.Core.Detection;
using TwoTone.Core.Settings;
using TwoTone.Core.State;
using static TwoTone.App.Native.NativeMethods;

namespace TwoTone.App;

/// <summary>
/// Wires capture, input, the tracker, the decision and the overlay together.
/// </summary>
/// <remarks>
/// All state lives on the UI thread. The capture thread only posts its readings here, and Raw Input and hotkey messages
/// arrive on the UI thread already, so nothing needs a lock.
/// </remarks>
internal sealed class AppController : IDisposable
{
    private static readonly TimeSpan CaptureRetryDelay = TimeSpan.FromSeconds(3);

    private readonly Dispatcher _dispatcher = Dispatcher.CurrentDispatcher;
    private readonly long _startTimestamp = Stopwatch.GetTimestamp();
    private readonly SlotCapture _capture = new();
    private readonly RawInputObserver _input = new();
    private readonly ComboTracker _tracker = new();
    private readonly OverlayWindow _overlay = new();
    private readonly TrayIcon _tray = new();
    private readonly DispatcherTimer _watchTimer;
    private readonly DispatcherTimer _renderTimer;
    private readonly SlotFilter _lightFilter;
    private readonly SlotFilter _heavyFilter;

    private AppSettings _settings;
    private HwndSource? _messageWindow;
    private HotkeyManager? _hotkeys;
    private DebugRecorder? _recorder;
    private SettingsWindow? _settingsWindow;

    private nint _game;
    private GameGeometry? _geometry;
    private bool _gameInFront;
    private bool _detectionOn = true;
    private AppMode _mode = AppMode.Advisory;
    private string? _captureStatus;
    private string? _hotkeyProblem;
    private string? _trayStatus;
    private TimeSpan _captureRetryAt;
    private int _watchTicks;

    private PromptFrame _frame = PromptFrame.Hidden(TimeSpan.Zero);
    private SlotSample _lightSample;
    private SlotSample _heavySample;
    private Advice _advice = new(null, false, AdviceReason.HudHidden);
    private (bool Red, bool Cyan) _litSlots;
    private int _promptId;
    private int _promptFrames;
    private int _autoPressedPromptId = -1;

    public AppController()
    {
        _settings = SettingsStore.Load(AppPaths.Settings);
        _lightFilter = new SlotFilter(_settings.Detection);
        _heavyFilter = new SlotFilter(_settings.Detection);

        _watchTimer = new DispatcherTimer(DispatcherPriority.Normal, _dispatcher) { Interval = TimeSpan.FromMilliseconds(250) };
        _watchTimer.Tick += (_, _) => Watch();

        // Keeps the buff bar moving between frames that change nothing else.
        _renderTimer = new DispatcherTimer(DispatcherPriority.Render, _dispatcher) { Interval = TimeSpan.FromMilliseconds(66) };
        _renderTimer.Tick += (_, _) => Render();
    }

    private TimeSpan Now => Stopwatch.GetElapsedTime(_startTimestamp);

    public void Start()
    {
        // A hidden window that receives Raw Input and hotkey messages even while the game has focus.
        var parameters = new HwndSourceParameters("TwoTone input") { WindowStyle = WS_POPUP, ExtendedWindowStyle = WS_EX_TOOLWINDOW, Width = 0, Height = 0 };
        _messageWindow = new HwndSource(parameters);
        _messageWindow.AddHook(WndProc);
        _input.Register(_messageWindow.Handle);
        _input.Pressed += OnPressed;
        _hotkeys = new HotkeyManager(_messageWindow.Handle);
        RegisterHotkeys();

        _capture.Thresholds = _settings.Detection;
        _capture.Sampled += (light, heavy, timestamp) => _dispatcher.InvokeAsync(() => OnSampled(light, heavy, timestamp));
        _capture.StatusChanged += status => _dispatcher.InvokeAsync(() => OnCaptureStatus(status));
        SetRecorder(_settings.DebugRecorder);

        _tray.ToggleDetectionRequested += ToggleDetection;
        _tray.ModeRequested += SetMode;
        _tray.SettingsRequested += OpenSettings;
        _tray.OpenFolderRequested += OpenDataFolder;
        _tray.QuitRequested += () => Application.Current.Shutdown();

        _overlay.Show();
        _watchTimer.Start();
        _renderTimer.Start();
        Watch();

        if (_hotkeyProblem is not null) _tray.ShowBalloon("TwoTone hotkeys", _hotkeyProblem);
    }

    public void Dispose()
    {
        _watchTimer.Stop();
        _renderTimer.Stop();
        _hotkeys?.UnregisterAll();
        _capture.Dispose();
        SetRecorder(false);
        _messageWindow?.Dispose();
        _tray.Dispose();
        _overlay.Close();
    }

    private nint WndProc(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
    {
        // WM_INPUT stays unhandled on purpose: DefWindowProc must still see it.
        if (msg == WM_INPUT)
        {
            _input.HandleInput(lParam);
        }
        else if (msg == WM_HOTKEY)
        {
            _hotkeys?.Handle((int)wParam);
            handled = true;
        }

        return 0;
    }

    // Runs 4 times a second: follows the game window and starts or stops the capture.
    private void Watch()
    {
        if (!GameWindow.IsAlive(_game))
        {
            // The window closed or was recreated: drop the capture still bound to the old one.
            if (_game != 0) LoseGame();

            // Listing processes is the expensive part, so look for the game every 2 s rather than on every tick.
            if (_watchTicks++ % 8 != 0) return;

            _game = GameWindow.Find(_settings.ProcessName);
            if (_game == 0)
            {
                UpdateTray();
                return;
            }
        }

        GameGeometry? geometry = GameWindow.ReadGeometry(_game);
        bool inFront = GameWindow.IsForeground(_game) && !GameWindow.IsMinimized(_game);
        if (inFront != _gameInFront)
        {
            _gameInFront = inFront;
            if (!inFront) HideHud();
        }

        bool supported = geometry is { } g && SlotLayout.IsSupportedAspect(g.ClientWidth, g.ClientHeight);
        if (_detectionOn && supported && geometry is { } capturable)
        {
            if (!_capture.IsRunning) StartCapture(capturable);
            else if (geometry != _geometry) _capture.UpdateGeometry(capturable);
        }
        else
        {
            StopCapture();
        }

        if (geometry != _geometry)
        {
            _geometry = geometry;
            if (geometry is { } placed) _overlay.PlaceOver(placed);
        }
        else if (++_watchTicks % 8 == 0)
        {
            _overlay.KeepOnTop();
        }

        UpdateTray();
        Render();
    }

    private void LoseGame()
    {
        _game = 0;
        _geometry = null;
        _gameInFront = false;
        StopCapture();
        HideHud();
        _overlay.Clear();
        UpdateTray();
    }

    private void StartCapture(GameGeometry geometry)
    {
        // A failing capture (e.g. a window Windows refuses) retries every few seconds instead of four times a second.
        if (Now < _captureRetryAt) return;

        _capture.Start(_game, _settings.CaptureMethod, _settings.Layout, geometry, _settings.CaptureFps);
        if (!_capture.IsRunning) _captureRetryAt = Now + CaptureRetryDelay;
    }

    private void StopCapture()
    {
        if (!_capture.IsRunning) return;
        _capture.Stop();
        HideHud();
    }

    // The last readings are stale once the game is in the background or capture stops: start again from "unknown".
    private void HideHud()
    {
        _lightFilter.Reset();
        _heavyFilter.Reset();
        ApplyFrame(PromptFrame.Hidden(Now));
    }

    private void OnCaptureStatus(string? status)
    {
        _captureStatus = status;
        if (status is not null) LogFile.Append(AppPaths.AppLog, status);
        Render();
    }

    private void OnSampled(SlotSample light, SlotSample heavy, long timestamp)
    {
        // A reading can still arrive just after the capture was stopped.
        if (!_capture.IsRunning) return;

        _lightSample = light;
        _heavySample = heavy;
        TimeSpan at = Stopwatch.GetElapsedTime(_startTimestamp, timestamp);
        PromptFrame frame = _detectionOn && _gameInFront
            ? new PromptFrame(_lightFilter.Update(light), _heavyFilter.Update(heavy), at)
            : PromptFrame.Hidden(at);
        ApplyFrame(frame);
    }

    private void ApplyFrame(PromptFrame frame)
    {
        PromptFrame previous = _frame;
        Advice previousAdvice = _advice;
        _frame = frame;

        _tracker.OnFrame(frame);

        // A new set of lit slots is a new prompt; Instant presses at most once per prompt.
        if (!frame.AnyUnknown)
        {
            if ((frame.RedLit, frame.CyanLit) != _litSlots)
            {
                _litSlots = (frame.RedLit, frame.CyanLit);
                _promptId++;
                _promptFrames = 0;
            }

            _promptFrames++;
        }

        _advice = DecisionEngine.Decide(frame, _tracker.LastCast, _tracker.LastCastAt, frame.At, _settings.Combo);
        if (_mode == AppMode.Instant) TryAutoPress(fromVariedKey: false);

        bool changed = previous.Light != frame.Light || previous.Heavy != frame.Heavy || previousAdvice != _advice;
        if (changed || _settings.Overlay.ShowDetectionBoxes) Render();
    }

    private void OnPressed(InputBinding binding)
    {
        if (_settingsWindow is { IsCapturingInput: true } settings)
        {
            settings.OnInputCaptured(binding);
            return;
        }

        if (binding == _settings.Inputs.Light) _tracker.OnPress(Combo.Red, Now);
        else if (binding == _settings.Inputs.Heavy) _tracker.OnPress(Combo.Cyan, Now);

        if (_mode == AppMode.OnKey && binding == _settings.Inputs.VariedKey) TryAutoPress(fromVariedKey: true);
    }

    private void TryAutoPress(bool fromVariedKey)
    {
        if (_mode == AppMode.Advisory || !_detectionOn || !_gameInFront || !_settings.AcceptedAutoTriggerTerms) return;
        if (_frame.AnyUnknown || _advice.Pick is not { } pick || !_frame.IsLit(pick)) return;

        // Never fight the player: if they are already pressing an attack, let theirs land.
        if (_input.IsHeld(_settings.Inputs.Light) || _input.IsHeld(_settings.Inputs.Heavy)) return;

        // Instant presses once per lit prompt, so a dropped press can't turn into a stream of plain attacks, and only
        // from the prompt's second frame, so a one-frame misread can never press. "On my key" presses once per Varied
        // key press instead.
        if (!fromVariedKey && (_autoPressedPromptId == _promptId || _promptFrames < 2)) return;

        // _gameInFront is refreshed 4 times a second; right after an alt-tab the click would land in another app.
        if (!GameWindow.IsForeground(_game)) return;

        _autoPressedPromptId = _promptId;
        InputBinding binding = pick == Combo.Red ? _settings.Inputs.Light : _settings.Inputs.Heavy;
        _tracker.OnPress(pick, Now);
        LogFile.Append(AppPaths.InputLog, $"{_mode}: pressed {InputNames.Of(binding)} for {pick} ({_advice.Reason})");
        _ = InputInjector.PressAsync(binding);
    }

    private void Render()
    {
        if (_geometry is not { } geometry || !_detectionOn || !_gameInFront)
        {
            _overlay.Clear();
            return;
        }

        TimeSpan now = Now;
        TimeSpan remaining = DecisionEngine.BuffRemaining(_tracker.LastCast, _tracker.LastCastAt, now, _settings.Combo);
        Combo? buffFor = remaining > TimeSpan.Zero ? _tracker.LastCast?.Opposite() : null;

        string? status = SlotLayout.IsSupportedAspect(geometry.ClientWidth, geometry.ClientHeight)
            ? _captureStatus
            : $"Only 16:9 game windows are supported (this one is {geometry.ClientWidth}×{geometry.ClientHeight}).";

        _overlay.Render(new OverlayModel(
            geometry, _frame, _advice, buffFor, remaining, _settings.Combo.BuffWindow, _mode, status, _lightSample, _heavySample, _settings));
    }

    private void ToggleDetection()
    {
        _detectionOn = !_detectionOn;
        if (!_detectionOn) StopCapture();
        Watch();
    }

    private void CycleMode() => SetMode(_mode switch
    {
        AppMode.Advisory => AppMode.OnKey,
        AppMode.OnKey => AppMode.Instant,
        _ => AppMode.Advisory,
    });

    private void SetMode(AppMode mode)
    {
        if (mode != AppMode.Advisory && !_settings.AcceptedAutoTriggerTerms && !ConfirmAutoTriggerTerms()) return;

        _mode = mode;

        // A prompt that was already lit when Instant was switched on doesn't get pressed.
        _autoPressedPromptId = _promptId;
        UpdateTray();
        Render();
    }

    private void StopAll()
    {
        _detectionOn = false;
        _mode = AppMode.Advisory;
        StopCapture();
        UpdateTray();
        Render();
    }

    private bool ConfirmAutoTriggerTerms()
    {
        const string message =
            "Mode 2 presses attack buttons for you.\n\n" +
            "Where Winds Meet's Terms of Use (section 4.5a) ban automation software that simulates player input, " +
            "and accounts have been banned for macro tools. Use it at your own risk, and turn it off before Arena.\n\n" +
            "Turn Mode 2 on?";

        MessageBoxResult result = MessageBox.Show(
            message, "TwoTone · Mode 2", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No, MessageBoxOptions.DefaultDesktopOnly);
        if (result != MessageBoxResult.Yes) return false;

        SaveSettings(_settings with { AcceptedAutoTriggerTerms = true });
        return true;
    }

    private void RegisterHotkeys()
    {
        if (_hotkeys is null) return;
        _hotkeys.UnregisterAll();

        List<string> failed = [];
        if (!_hotkeys.Register(_settings.Hotkeys.ToggleDetection, ToggleDetection)) failed.Add(_settings.Hotkeys.ToggleDetection);
        if (!_hotkeys.Register(_settings.Hotkeys.CycleMode, CycleMode)) failed.Add(_settings.Hotkeys.CycleMode);
        if (!_hotkeys.Register(_settings.Hotkeys.StopAll, StopAll)) failed.Add(_settings.Hotkeys.StopAll);

        _hotkeyProblem = failed.Count == 0
            ? null
            : $"Couldn't register {string.Join(", ", failed)}. Another app may be using them; pick others in Settings.";
    }

    private void OpenSettings()
    {
        if (_settingsWindow is not null)
        {
            _settingsWindow.Activate();
            return;
        }

        // Released while the window is open, so the hotkey boxes can receive the current keys.
        _hotkeys?.UnregisterAll();

        _settingsWindow = new SettingsWindow(_settings);
        _settingsWindow.Saved += ApplySettings;
        _settingsWindow.Closed += (_, _) =>
        {
            _settingsWindow = null;
            RegisterHotkeys();
            if (_hotkeyProblem is not null) _tray.ShowBalloon("TwoTone hotkeys", _hotkeyProblem);
        };
        _settingsWindow.Show();
        _settingsWindow.Activate();
    }

    private void ApplySettings(AppSettings updated)
    {
        AppSettings previous = _settings;

        // The settings window edits a copy taken when it opened; the Mode 2 confirmation may have been given since.
        updated = updated with { AcceptedAutoTriggerTerms = updated.AcceptedAutoTriggerTerms || previous.AcceptedAutoTriggerTerms };
        SaveSettings(updated);

        _lightFilter.Thresholds = updated.Detection;
        _heavyFilter.Thresholds = updated.Detection;
        _capture.Thresholds = updated.Detection;
        SetRecorder(updated.DebugRecorder);

        bool captureChanged = previous.CaptureMethod != updated.CaptureMethod || previous.Layout != updated.Layout ||
            previous.CaptureFps != updated.CaptureFps || previous.ProcessName != updated.ProcessName;
        if (captureChanged)
        {
            StopCapture();
            if (previous.ProcessName != updated.ProcessName) _game = 0;
            _captureRetryAt = TimeSpan.Zero;
        }

        Watch();
    }

    private void SaveSettings(AppSettings settings)
    {
        _settings = settings;
        try
        {
            SettingsStore.Save(AppPaths.Settings, settings);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            LogFile.Append(AppPaths.AppLog, $"Couldn't save settings: {ex.Message}");
        }
    }

    private void SetRecorder(bool on)
    {
        if (on == _recorder is not null) return;

        if (on)
        {
            try
            {
                _recorder = new DebugRecorder(AppPaths.Recordings);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                LogFile.Append(AppPaths.AppLog, $"Couldn't start the debug recorder: {ex.Message}");
                return;
            }

            _capture.Sampled += _recorder.WriteReading;
            _capture.CropsCaptured += _recorder.WriteCrops;
            _capture.RecordCrops = true;
        }
        else if (_recorder is not null)
        {
            _capture.RecordCrops = false;
            _capture.Sampled -= _recorder.WriteReading;
            _capture.CropsCaptured -= _recorder.WriteCrops;
            _recorder.Dispose();
            _recorder = null;
        }
    }

    private void UpdateTray()
    {
        string game = _game == 0 ? "Game not running" : _geometry is { } g ? $"Game at {g.ClientWidth}×{g.ClientHeight}" : "Game found";
        string mode = _mode switch
        {
            AppMode.OnKey => "Mode 2: on my key",
            AppMode.Instant => "Mode 2: instant",
            _ => "Mode 1: advisory",
        };
        string status = $"Detection {(_detectionOn ? "on" : "off")} · {mode}\n{game}";
        if (status == _trayStatus) return;

        _trayStatus = status;
        _tray.Update(_detectionOn, _mode, status);
    }

    private static void OpenDataFolder()
    {
        Directory.CreateDirectory(AppPaths.Root);
        Process.Start(new ProcessStartInfo("explorer.exe", $"\"{AppPaths.Root}\"") { UseShellExecute = true });
    }
}
