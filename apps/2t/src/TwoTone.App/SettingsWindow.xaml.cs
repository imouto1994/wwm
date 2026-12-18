using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using TwoTone.App.Native;
using TwoTone.Core;
using TwoTone.Core.Settings;
using InputBinding = TwoTone.Core.Settings.InputBinding;
using InputDevice = TwoTone.Core.Settings.InputDevice;

namespace TwoTone.App;

/// <summary>
/// Edits a copy of the settings and hands the result to <see cref="Saved"/>, staying open after a save. Thresholds and
/// slot coordinates are only in the JSON file, since they shouldn't need changing unless a game patch moves the HUD.
/// </summary>
internal partial class SettingsWindow : Window
{
    private const int EscapeKey = 0x1B;

    private AppSettings _original;
    private InputBinding _light;
    private InputBinding _heavy;
    private InputBinding _varied;
    private string? _capturing;

    public SettingsWindow(AppSettings settings)
    {
        InitializeComponent();
        _original = settings;
        _light = settings.Inputs.Light;
        _heavy = settings.Inputs.Heavy;
        _varied = settings.Inputs.VariedKey;
        Load(settings);
    }

    public event Action<AppSettings>? Saved;

    /// <summary>True while a "Change" button waits for the next press.</summary>
    public bool IsCapturingInput => _capturing is not null;

    /// <summary>
    /// The next press seen by Raw Input while capturing, so mouse side buttons can be bound too.
    /// </summary>
    public void OnInputCaptured(InputBinding binding)
    {
        string? target = _capturing;
        _capturing = null;
        SetCaptureUi(false);

        bool cancelled = binding.Device == InputDevice.Keyboard && binding.VirtualKey == EscapeKey;
        if (!cancelled)
        {
            switch (target)
            {
                case "Light": _light = binding; break;
                case "Heavy": _heavy = binding; break;
                case "Varied": _varied = binding; break;
            }
        }

        RefreshInputs();
    }

    private void Load(AppSettings settings)
    {
        Buff8.IsChecked = settings.Combo.BuffWindowSeconds >= 6.5;
        Buff5.IsChecked = settings.Combo.BuffWindowSeconds < 6.5;
        StarterCyan.IsChecked = settings.Combo.ChainStarter == Combo.Cyan;
        StarterRed.IsChecked = settings.Combo.ChainStarter == Combo.Red;

        ToggleHotkey.Text = settings.Hotkeys.ToggleDetection;
        ModeHotkey.Text = settings.Hotkeys.CycleMode;
        StopHotkey.Text = settings.Hotkeys.StopAll;

        AllowAuto.IsChecked = settings.AcceptedAutoTriggerTerms;
        ShowModeIndicator.IsChecked = settings.Overlay.ShowModeIndicator;
        ShowRing.IsChecked = settings.Overlay.ShowRing;
        CueX.Value = settings.Overlay.CueX;
        CueY.Value = settings.Overlay.CueY;
        CueScale.Value = settings.Overlay.CueScale;
        ShowBoxes.IsChecked = settings.Overlay.ShowDetectionBoxes;

        CaptureWindow.IsChecked = settings.CaptureMethod == CaptureMethod.Window;
        CaptureMonitor.IsChecked = settings.CaptureMethod == CaptureMethod.Monitor;
        Recorder.IsChecked = settings.DebugRecorder;

        RefreshInputs();
    }

    private void RefreshInputs()
    {
        LightText.Text = InputNames.Of(_light);
        HeavyText.Text = InputNames.Of(_heavy);
        VariedText.Text = InputNames.Of(_varied);
    }

    private void OnChangeInput(object sender, RoutedEventArgs e)
    {
        _capturing = (string)((Button)sender).Tag;
        SetCaptureUi(true);
    }

    // Disabling the buttons also takes focus off them, so the key being bound can't click one again.
    private void SetCaptureUi(bool capturing)
    {
        ChangeLight.IsEnabled = !capturing;
        ChangeHeavy.IsEnabled = !capturing;
        ChangeVaried.IsEnabled = !capturing;
        CaptureHint.Visibility = capturing ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnHotkeyKeyDown(object sender, KeyEventArgs e)
    {
        Key key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key == Key.Tab) return;

        e.Handled = true;
        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin) return;
        if (key == Key.Escape) return;

        ((TextBox)sender).Text = HotkeyManager.Format(Keyboard.Modifiers, key);
    }

    private void OnSave(object sender, RoutedEventArgs e)
    {
        string? error = Validate();
        if (error is not null)
        {
            ErrorText.Text = error;
            ErrorText.Visibility = Visibility.Visible;
            SavedText.Visibility = Visibility.Collapsed;
            return;
        }

        AppSettings updated = _original with
        {
            Combo = _original.Combo with
            {
                BuffWindowSeconds = Buff5.IsChecked == true ? 5 : 8,
                ChainStarter = StarterRed.IsChecked == true ? Combo.Red : Combo.Cyan,
            },
            Inputs = new InputSettings { Light = _light, Heavy = _heavy, VariedKey = _varied },
            Hotkeys = new HotkeySettings
            {
                ToggleDetection = ToggleHotkey.Text.Trim(),
                CycleMode = ModeHotkey.Text.Trim(),
                StopAll = StopHotkey.Text.Trim(),
            },
            AcceptedAutoTriggerTerms = AllowAuto.IsChecked == true,
            Overlay = _original.Overlay with
            {
                ShowModeIndicator = ShowModeIndicator.IsChecked == true,
                ShowRing = ShowRing.IsChecked == true,
                CueX = CueX.Value,
                CueY = CueY.Value,
                CueScale = CueScale.Value,
                ShowDetectionBoxes = ShowBoxes.IsChecked == true,
            },
            CaptureMethod = CaptureMonitor.IsChecked == true ? CaptureMethod.Monitor : CaptureMethod.Window,
            DebugRecorder = Recorder.IsChecked == true,
        };

        Saved?.Invoke(updated);

        // The window stays open, so the next save must build on this one (fields with no control are carried over).
        _original = updated;
        ErrorText.Visibility = Visibility.Collapsed;
        SavedText.Text = $"Saved at {DateTime.Now:HH:mm:ss}";
        SavedText.Visibility = Visibility.Visible;
    }

    private string? Validate()
    {
        if (_light == _heavy) return "Light Attack and Heavy Attack need different buttons.";
        if (_varied == _light || _varied == _heavy) return "The Varied key must differ from Light Attack and Heavy Attack, or Mode 2 would press on every attack.";

        string[] hotkeys = [ToggleHotkey.Text.Trim(), ModeHotkey.Text.Trim(), StopHotkey.Text.Trim()];
        foreach (string hotkey in hotkeys)
        {
            if (!HotkeyManager.TryParse(hotkey, out _, out _)) return $"\"{hotkey}\" isn't a hotkey. Click the box and press the keys.";
        }

        if (hotkeys.Distinct(StringComparer.OrdinalIgnoreCase).Count() != hotkeys.Length) return "Each hotkey needs its own key.";
        return null;
    }

    private void OnClose(object sender, RoutedEventArgs e) => Close();

    private void OnOpenFolder(object sender, RoutedEventArgs e)
    {
        Directory.CreateDirectory(AppPaths.Root);
        Process.Start(new ProcessStartInfo("explorer.exe", $"\"{AppPaths.Root}\"") { UseShellExecute = true });
    }
}
