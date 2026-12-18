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

    // The game drops presses made during the trigger skill's animation, so Instant presses again while the same prompt stays
    // lit. That can't turn into plain attacks: while a slot is lit, its button casts the Varied Combo.
    private static readonly TimeSpan InstantRetryInterval = TimeSpan.FromMilliseconds(300);
    private const int InstantMaxPresses = 4;

    // While a prompt fades in or out, one slot can cross the threshold a frame or two before the other, so for a moment a
    // normal prompt looks like Lethal's single lit slot. A lone lit slot waits, at most this long, while the other slot
    // is still mid-fade; in Lethal the other slot is plainly unlit, so there is no wait.
    private static readonly TimeSpan SingleLitSettle = TimeSpan.FromMilliseconds(250);

    // Players press the Varied key during the trigger skill, before the prompt lights, just as the game buffers the real
    // combo. Such a press waits this long for a prompt.
    private static readonly TimeSpan VariedKeyBuffer = TimeSpan.FromSeconds(1);

    private const string NoPromptLit = "no Varied Combo prompt is lit";

    private static readonly TimeSpan NoteLifetime = TimeSpan.FromSeconds(10);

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
    private TimeSpan _litSlotsSince;
    private bool _settling;
    private TimeSpan? _variedKeyPressedAt;
    private int _promptId;
    private int _promptFrames;
    private int _autoPressedPromptId = -1;
    private int _instantPresses;
    private TimeSpan _instantLastPressAt;
    private bool _instantGaveUp;

    // Shown under the mode indicator, so a Mode 2 that "does nothing" says why.
    private string? _autoNote;
    private TimeSpan _autoNoteAt;
    private string? _lastInput;
    private TimeSpan _lastInputAt;
    private string? _notice;
    private TimeSpan _noticeUntil;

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
        // A hidden window that receives Raw Input (which also drives the hotkeys) even while the game has focus.
        var parameters = new HwndSourceParameters("TwoTone input") { WindowStyle = WS_POPUP, ExtendedWindowStyle = WS_EX_TOOLWINDOW, Width = 0, Height = 0 };
        _messageWindow = new HwndSource(parameters);
        _messageWindow.AddHook(WndProc);
        _input.Register(_messageWindow.Handle);
        _input.Pressed += OnPressed;
        _hotkeys = new HotkeyManager(_input);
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

        _overlay.SetHiddenFromCapture(_settings.CaptureMethod == CaptureMethod.Monitor);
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
        _capture.Dispose();
        SetRecorder(false);
        _messageWindow?.Dispose();
        _tray.Dispose();
        _overlay.Close();
    }

    private nint WndProc(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
    {
        // WM_INPUT stays unhandled on purpose: DefWindowProc must still see it.
        if (msg == WM_INPUT) _input.HandleInput(lParam);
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

        _capture.Start(_game, _settings.CaptureMethod, _settings.Layout, geometry, _settings.MaxCaptureFps);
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

        // A new set of lit slots is a new prompt; Instant's presses are counted per prompt.
        if (!frame.AnyUnknown)
        {
            if ((frame.RedLit, frame.CyanLit) != _litSlots)
            {
                _litSlots = (frame.RedLit, frame.CyanLit);
                _litSlotsSince = frame.At;
                _promptId++;
                _promptFrames = 0;
            }

            _promptFrames++;
        }

        Advice decided = DecisionEngine.Decide(frame, _tracker.LastCast, _tracker.LastCastAt, frame.At, _settings.Combo);

        // While a lone lit slot settles, keep the previous pick only if its slot is still lit (e.g. red during a fade-out),
        // otherwise suggest nothing, so the cue and ring don't jump to the slot that happened to cross the threshold first.
        // Mode 2 doesn't press while settling (see AutoPressBlockedBy).
        SlotSample other = frame.RedLit ? _heavySample : _lightSample;
        _settling = !frame.AnyUnknown && frame.SingleLit && other.ColorShare >= _settings.Detection.FadeMinShare &&
            frame.At - _litSlotsSince < SingleLitSettle;
        _advice = !_settling ? decided
            : previousAdvice.Pick is { } kept && frame.IsLit(kept) ? previousAdvice
            : new Advice(null, false, AdviceReason.NoPrompt);

        if (_mode == AppMode.Instant) TryInstantPress();
        else if (_mode == AppMode.OnKey) TryBufferedVariedKey();

        bool changed = previous.Light != frame.Light || previous.Heavy != frame.Heavy || previousAdvice != _advice;
        if (changed || _settings.Overlay.ShowDetectionBoxes) Render();
    }

    private void OnPressed(InputBinding binding)
    {
        _lastInput = InputNames.Of(binding);
        _lastInputAt = Now;

        if (_settingsWindow is { IsCapturingInput: true } settings)
        {
            settings.OnInputCaptured(binding);
            return;
        }

        // While Settings has focus, a hotkey press is meant for its hotkey boxes (rebinding), not the action.
        if (_settingsWindow is not { IsActive: true } && _hotkeys?.Handle(binding) == true) return;

        if (binding == _settings.Inputs.Light) _tracker.OnPress(Combo.Red, Now);
        else if (binding == _settings.Inputs.Heavy) _tracker.OnPress(Combo.Cyan, Now);

        if (_mode == AppMode.OnKey && binding == _settings.Inputs.VariedKey) OnVariedKey();
    }

    private void OnVariedKey()
    {
        string key = InputNames.Of(_settings.Inputs.VariedKey);
        switch (AutoPressBlockedBy())
        {
            case null:
                _variedKeyPressedAt = null;
                Press(_advice.Pick!.Value);
                break;
            case NoPromptLit:
                _variedKeyPressedAt = Now;
                NoteAuto($"{key} pressed, waiting for a Varied Combo prompt");
                break;
            case { } reason:
                NoteAuto($"{key} pressed, but {reason}");
                break;
        }
    }

    // A Varied key press made shortly before the prompt lit (or settled) presses once the prompt is there.
    private void TryBufferedVariedKey()
    {
        if (_variedKeyPressedAt is not { } pressedAt) return;

        if (Now - pressedAt > VariedKeyBuffer)
        {
            _variedKeyPressedAt = null;
            NoteAuto($"{InputNames.Of(_settings.Inputs.VariedKey)} pressed, but no Varied Combo prompt lit within {VariedKeyBuffer.TotalSeconds:0} s");
            return;
        }

        // Like Instant, wait for the prompt's second frame, so a one-frame misread can never press.
        if (_promptFrames < 2 || AutoPressBlockedBy() is not null) return;

        _variedKeyPressedAt = null;
        Press(_advice.Pick!.Value);
    }

    private void TryInstantPress()
    {
        // Checked every frame, so it stays quiet; only an explicit Varied key press reports why nothing happened.
        if (AutoPressBlockedBy() is not null) return;

        Combo pick = _advice.Pick!.Value;

        // Instant waits for the prompt's second frame, so a one-frame misread can never press.
        if (_promptFrames < 2) return;

        if (_autoPressedPromptId != _promptId)
        {
            _autoPressedPromptId = _promptId;
            _instantPresses = 0;
            _instantGaveUp = false;
        }

        if (_instantPresses >= InstantMaxPresses)
        {
            if (!_instantGaveUp && Now - _instantLastPressAt >= InstantRetryInterval)
            {
                _instantGaveUp = true;
                NoteAuto($"No cast after {InstantMaxPresses} presses; is the game ignoring them?");
            }

            return;
        }

        if (_instantPresses > 0 && Now - _instantLastPressAt < InstantRetryInterval) return;

        _instantPresses++;
        _instantLastPressAt = Now;
        Press(pick, _instantPresses);
    }

    // Why Mode 2 can't press right now, or null if it can.
    private string? AutoPressBlockedBy()
    {
        if (!_settings.AcceptedAutoTriggerTerms) return "Mode 2 isn't allowed in Settings";
        if (!_detectionOn) return "detection is off";

        // _gameInFront is refreshed 4 times a second; right after an alt-tab the click would land in another app.
        if (!_gameInFront || !GameWindow.IsForeground(_game)) return "the game isn't in front";
        if (_frame.AnyUnknown) return "the HUD is hidden";
        if (_settling || _advice.Pick is not { } pick || !_frame.IsLit(pick)) return NoPromptLit;

        // Never fight the player: if they are already pressing an attack, let theirs land.
        if (_input.IsHeld(_settings.Inputs.Light) || _input.IsHeld(_settings.Inputs.Heavy)) return "an attack button is held";
        return null;
    }

    /// <param name="attempt">Instant's press number for this prompt; shown so a game that ignores the first press is visible.</param>
    private void Press(Combo pick, int attempt = 1)
    {
        InputBinding binding = pick == Combo.Red ? _settings.Inputs.Light : _settings.Inputs.Heavy;

        // The input goes out before the log write and the overlay update, which would only delay it.
        _ = PressAndReportAsync(binding);
        _tracker.OnPress(pick, Now);

        string button = InputNames.Of(binding);
        string attemptText = attempt > 1 ? $" · try {attempt}" : string.Empty;
        LogFile.Append(AppPaths.InputLog, $"{_mode}: pressed {button} for {pick} ({_advice.Reason}){attemptText}");
        NoteAuto($"Pressed {(pick == Combo.Red ? "Light" : "Heavy")} ({button}){attemptText}");
    }

    private async Task PressAndReportAsync(InputBinding binding)
    {
        string? error = await InputInjector.PressAsync(binding);
        if (error is null) return;

        NoteAuto(error);
        LogFile.Append(AppPaths.AppLog, error);
    }

    private void NoteAuto(string note)
    {
        _autoNote = note;
        _autoNoteAt = Now;
        Render();
    }

    private void ShowNotice(string notice)
    {
        _notice = notice;
        _noticeUntil = Now + TimeSpan.FromSeconds(5);
        Render();
    }

    private void Render()
    {
        if (_geometry is not { } geometry || !_gameInFront)
        {
            _overlay.Clear();
            return;
        }

        TimeSpan now = Now;
        TimeSpan remaining = DecisionEngine.BuffRemaining(_tracker.LastCast, _tracker.LastCastAt, now, _settings.Combo);
        Combo? buffFor = remaining > TimeSpan.Zero ? _tracker.LastCast?.Opposite() : null;

        string? status;
        if (_notice is not null && now < _noticeUntil) status = _notice;
        else if (!SlotLayout.IsSupportedAspect(geometry.ClientWidth, geometry.ClientHeight))
            status = $"Only 16:9 game windows are supported (this one is {geometry.ClientWidth}×{geometry.ClientHeight}).";
        else status = _detectionOn ? _captureStatus : null;

        _overlay.Render(new OverlayModel(
            geometry, _detectionOn, _frame, _advice, buffFor, remaining, _settings.Combo.BuffWindow, _mode, ModeDetail(now), status,
            _lightSample, _heavySample, _settings));
    }

    // The second line of the mode indicator: what Mode 2 last did (or why it didn't), and in the debug view the last button seen.
    private string? ModeDetail(TimeSpan now)
    {
        List<string> lines = [];
        if (_mode != AppMode.Advisory && _autoNote is not null && now - _autoNoteAt < NoteLifetime)
            lines.Add($"{_autoNote} · {(now - _autoNoteAt).TotalSeconds:0} s ago");
        if (_settings.Overlay.ShowDetectionBoxes && _lastInput is not null)
            lines.Add($"Last button seen: {_lastInput} · {(now - _lastInputAt).TotalSeconds:0} s ago");
        return lines.Count == 0 ? null : string.Join('\n', lines);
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
        // No confirmation dialog here: a modal box opened from a hotkey can end up behind the fullscreen game, leaving
        // the mode silently unchanged. Allowing Mode 2 is a checkbox in Settings instead.
        if (mode != AppMode.Advisory && !_settings.AcceptedAutoTriggerTerms)
        {
            const string message = "Mode 2 is off until you tick \"Allow Mode 2\" in Settings (tray icon → Settings).";
            ShowNotice(message);
            _tray.ShowBalloon("TwoTone · Mode 2", message);
            return;
        }

        _mode = mode;
        _autoNote = null;
        _variedKeyPressedAt = null;

        // A prompt that was already lit when Instant was switched on doesn't get pressed.
        _autoPressedPromptId = _promptId;
        _instantPresses = InstantMaxPresses;
        _instantGaveUp = true;
        UpdateTray();
        Render();
    }

    private void StopAll()
    {
        _detectionOn = false;
        _mode = AppMode.Advisory;
        _variedKeyPressedAt = null;
        StopCapture();
        UpdateTray();
        Render();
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
            : $"Not a valid hotkey: {string.Join(", ", failed)}. Pick another in Settings.";
    }

    private void OpenSettings()
    {
        if (_settingsWindow is not null)
        {
            _settingsWindow.Activate();
            return;
        }

        _settingsWindow = new SettingsWindow(_settings);
        _settingsWindow.Saved += ApplySettings;
        _settingsWindow.Closed += (_, _) => _settingsWindow = null;
        _settingsWindow.Show();
        _settingsWindow.Activate();
    }

    private void ApplySettings(AppSettings updated)
    {
        AppSettings previous = _settings;
        SaveSettings(updated);

        if (!updated.AcceptedAutoTriggerTerms && _mode != AppMode.Advisory)
        {
            _mode = AppMode.Advisory;
            UpdateTray();
        }

        _lightFilter.Thresholds = updated.Detection;
        _heavyFilter.Thresholds = updated.Detection;
        _capture.Thresholds = updated.Detection;
        SetRecorder(updated.DebugRecorder);

        RegisterHotkeys();
        if (_hotkeyProblem is not null) _tray.ShowBalloon("TwoTone hotkeys", _hotkeyProblem);

        bool captureChanged = previous.CaptureMethod != updated.CaptureMethod || previous.Layout != updated.Layout ||
            previous.MaxCaptureFps != updated.MaxCaptureFps || previous.ProcessName != updated.ProcessName;
        if (captureChanged)
        {
            StopCapture();
            if (previous.ProcessName != updated.ProcessName) _game = 0;
            _captureRetryAt = TimeSpan.Zero;
        }

        _overlay.SetHiddenFromCapture(updated.CaptureMethod == CaptureMethod.Monitor);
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
