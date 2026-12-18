# Where Winds Meet — TwoTone (Bellstrike Bolt Varied Combo assistant)

## Product & Technical Specification

---

## 1. Overview

### 1.1 Vision

A small Windows overlay for players of the dual-spear **Bellstrike - Bolt** path. It watches the two attack slots on the game's HUD and shows which Varied Combo to use next, so every combo lands with the cross-buff bonus. Optionally (Mode 2) it presses the suggested attack itself.

This is the fifth app in the `wwm` monorepo and the only one that isn't a website: it is a C# / .NET 10 WPF app, built by GitHub Actions into a single `TwoTone.exe` and published as a GitHub Release.

### 1.2 Goals

| #   | Goal                                                  | Success metric                                                        |
| --- | ----------------------------------------------------- | --------------------------------------------------------------------- |
| 1   | Always suggest the combo that gets the bonus          | The cue matches the rules in §2 on every prompt in a Training Ground session |
| 2   | Never misread a hidden HUD as a real prompt           | No cue and no Mode 2 input while a menu, the map or a cutscene is up  |
| 3   | Work at the common resolutions without setup          | 1080p, 1440p and 4K (16:9) detect correctly with default settings     |
| 4   | Ship without a local build                            | Every merge to `main` that touches `apps/2t` publishes a new exe      |

### 1.3 Target audience

The owner and guild members who play Bellstrike - Bolt with the Sacred Sunderpoint Inner Way.

---

## 2. Rules modeled

Sources: in-game tooltips via [Where Guilds Meet](https://www.whereguildsmeet.org/resources/inner-ways/sacred-sunderpoint) and [Game8](https://game8.co/games/Where-Winds-Meet/archives/640515), plus the owner's in-game checks (marked ✓).

- **Two Varied Combos.** Red is Rainhush Verdict on the Light Attack slot; cyan is Windcalm Plunder on the Heavy Attack slot. With Sacred Sunderpoint, any trigger skill lights both slots and the player picks one.
- **Cross-buff.** Casting red grants Clear Law (the next cyan deals +20% to bosses); casting cyan grants Noble Path (the next red, same bonus). In Lethal at Sacred Sunderpoint Tier 3+ the bonus is +30%.
- **Buff window.** 5 s at Sacred Sunderpoint Tier 1–3, **8 s from Tier 4** (the owner runs Tier 6).
- ✓ The buff is used **as the combo starts**.
- ✓ Repeating a color gets no bonus; the buff keeps waiting for the other color, **with its timer restarted** by the repeat.
- ✓ **Both slots go dark** when either combo is cast.
- ✓ The buff from the last Lethal combo **still counts after Lethal ends** (within the window).
- **Lethal.** At 6 Spear Momentum the next Varied Combo starts Lethal; inside it the game lights only one slot at a time, alternating colors.
- ✓ **Red hits harder** than cyan (the owner's call), so a new chain should start with cyan.
- A prompt stays lit for 5 s after its trigger skill.

### 2.1 The decision

| Slots lit           | What the app knows               | Suggests                         |
| ------------------- | -------------------------------- | -------------------------------- |
| Either unknown      | —                                | Nothing (HUD hidden)             |
| Neither             | —                                | Nothing                          |
| One                 | —                                | That one (Lethal alternation)    |
| Both                | Last cast red, buff up           | Cyan (solid cue)                 |
| Both                | Last cast cyan, buff up          | Red (solid cue)                  |
| Both                | Buff expired, or nothing seen    | Cyan, the chain starter (hollow cue) |

"Buff up" means less than *window − safety margin* (8 − 0.2 = 7.8 s by default) since the last cast started. The chain starter is a setting (cyan by default): the first combo of a chain never gets the bonus, so it should be the weaker one.

---

## 3. How it works

```
ScreenCapture.NET (window capture, 2 zones, every frame) --SlotSampler--> color/grey shares --SlotFilter--> slot states
                                                                                                │
Raw Input (Light / Heavy / Varied key presses) ───────────────────────────────────> ComboTracker (last cast + when)
                                                                                                │
                                                                              DecisionEngine ──> overlay cue
                                                                                                └> InputInjector (Mode 2 only)
```

### 3.1 Detection

- Two square boxes sit on the **HUD attack slots** above Q and R, not on the big prompts next to the character (those move with the camera).
- Positions and sizes are shares of the client area, measured on the 2560×1440 reference screenshots in `apps/2t/*.png` (centers (2003, 1235) and (2090, 1235), 40 px boxes). The HUD scales with resolution, so the same shares work at 1080p and 4K; only 16:9 is supported, and other aspect ratios pause detection with a message.
- Each frame, `SlotSampler` counts the pixels matching the slot's prompt color and the pixels matching the grey of an unlit slot:

  | Rule  | Hue                    | Saturation | Brightness |
  | ----- | ---------------------- | ---------- | ---------- |
  | Red   | below 20° or above 330° | over 0.15  | over 0.45  |
  | Cyan  | 150°–210°              | over 0.04  | over 0.45  |
  | Grey  | any                    | under 0.15 | over 0.45  |

  The lit cyan glow pulses and is much paler live than in the reference screenshots: a live screenshot (`apps/2t/debug.png`) measured hue 165–180° (median 172°) and saturation 0.06–0.17 (median 0.125), against about 185° and 0.19–0.25 in the references. Unlit grey stays at or under 0.04 saturation for 90% of its pixels and is never cyan-hued. With these rules lit slots score about 75–80% (live cyan 75%, and still 65% with its saturation halved), unlit slots 0% prompt color and 74–84% grey. A settings file holding earlier default thresholds moves to the current defaults on load; hand-tuned thresholds are kept.
- `SlotFilter` turns shares into a state: **lit** at ≥ 30% prompt color (staying lit down to 15%), **unlit** at ≥ 50% grey, otherwise **unknown**. Lit is accepted on the first frame, because a buffered Varied Combo can light its slot for only a frame or two; unlit and unknown must hold for 2 frames.
- **Unknown never counts as dark.** It is what a menu, the map, a cutscene or the death screen look like. It pauses tracking, hides the cue and blocks Mode 2.
- Windowed mode: Windows Graphics Capture frames include the title bar and borders, so the boxes are offset by where the client area sits in the frame (`DWMWA_EXTENDED_FRAME_BOUNDS` vs `ClientToScreen`; (2, 45) px in the reference screenshots, (0, 0) in Fullscreen).
- HDR: captured with `CaptureHdr`, which maps HDR frames back to normal colors.

### 3.2 Tracking the last cast (`ComboTracker`)

- When a lit slot goes dark (and the HUD is readable), the cast is the **latest Light or Heavy press from the last 2 s, if the prompt offered that color**. That includes a press made during the trigger skill's animation, before the prompt even showed, which the game buffers. An older press belongs to an earlier plain attack.
- Presses made while the HUD is hidden are ignored.
- The cast time is the frame where the slot went dark, which is when the combo started.
- No press: the prompt expired or was interrupted, unless Lethal shows it (only the opposite color lit up), in which case the opposite of the lit color was cast.
- **One slot going dark while the other has been lit all along is a misread, not a cast**: a real cast darkens both slots, or hands Lethal over to the other slot, which then lit up less than 0.5 s ago. The pale cyan is the slot that gets misread; counting its flicker as a cast (often credited to the Heavy press that triggered the prompt) would make the app suggest red for a whole buff window.
- An unknown stretch longer than 0.5 s ends the open prompt, so clicks made in a menu never count.
- History is just the last cast and its time; the buff timer alone decides when it stops counting.

### 3.3 Modes

| Mode                      | What it does                                                                 |
| ------------------------- | ---------------------------------------------------------------------------- |
| Mode 1: advisory (default) | Shows the cue only                                                           |
| Mode 2: on my key         | When the player presses the Varied key (Mouse 4 by default), presses at once, never waiting for detection: with a prompt up it presses the suggested attack; before the prompt shows (players press during the trigger skill) it presses the expected pick, which the game buffers like the player's own early press |
| Mode 2: instant           | Presses the suggested attack once a prompt has shown for 2 frames; again only if the slot is still lit 1 s later (the game ignored the press), up to 3 presses |

Mode 2 guards: off every time the app starts; can only be switched on after ticking **Allow Mode 2** in Settings, next to the Terms of Use warning (§9) (no confirmation dialog: a modal box opened from a hotkey can hide behind the fullscreen game); only while the game is in front (checked again right before each press, so an alt-tab can't redirect it), detection is on and both slots read normally; skipped while the player holds Light or Heavy; Instant starts from a prompt's second frame so a one-frame misread can't press, and its retries only happen while the slot still reads lit, where the button casts the Varied Combo rather than a plain attack; every press is logged to `input-log.txt`; the mode indicator stays on screen. It uses plain `SendInput` and never tries to hide from the anti-cheat. The owner turns Mode 2 off before Arena; the app has no Arena detection, by the owner's choice.

Why Instant retries: the game drops presses made during the trigger skill's animation, and the prompt usually lights before that animation ends. A single press would often be lost.

**The expected pick is known before the prompt.** It is the opposite of the last cast while its buff is up, otherwise the chain starter (`DecisionEngine.NextPick`). In Lethal the game lights exactly that opposite color, so it matches there too.

**A lone lit slot that isn't the expected pick waits up to 250 ms.** While a prompt fades in, red usually crosses the threshold several frames before the pale cyan, so a normal prompt briefly looks like Lethal's single lit slot. A lone slot that is the expected pick is used at once (normally every Lethal prompt). One that isn't waits up to 250 ms for the other slot: if it lights, it was a normal prompt; if not, it's Lethal's forced color (e.g. the first Lethal prompt after the buff ran out). While waiting, the app keeps the previous pick if its slot is still lit, otherwise suggests nothing, and Instant doesn't press.

**Instant presses once per prompt use.** Its press count resets only when a cast is seen or every slot goes dark, so a slot that lights or fades a few frames after the other doesn't get a second press.

**Latency.** The capture reads every frame as Windows Graphics Capture delivers it (`MaxCaptureFps` 0); a frame-rate cap would sleep on the coarse Windows timer and see a new prompt 15–30 ms later. Both slots cross the lit threshold about 30% into the prompt's fade-in. Instant then needs the prompt's second frame, and a press is sent before anything is logged or drawn. What's left is the game's own animation: if it ignores the press, Instant presses again 1 s later, and the mode indicator shows "try 2".

**A press on a lit slot is taken as the cast right away** (the presumed cast). The slot keeps reading lit for a moment while its combo starts, and the slots only confirm the cast when they go dark; until then a spammed Varied key would press the same color again, which is just a plain attack (in Lethal: a Light Attack before the Blue Varied Attack). So Mode 2's presses and the player's own Light/Heavy presses on a lit slot mark every slot lit at that moment as used (both in a normal prompt, the one slot in Lethal). Used slots don't count as offered until they go dark, the presumed cast counts as the last cast (so the expected pick flips at once), and the Varied key moves on to the next color, which the game buffers. An early Varied key press counts the same way when its slot then lights alone (Lethal); if the other slot lights within 250 ms it was a normal prompt fading in, and the slots decide again. If a used slot is still lit 1 s after the press, the game ignored it and the slot is offered again.

---

## 4. UI

- **Overlay** over the game's client area: transparent, click-through, topmost, never focused. It shows up in screenshots (Win+Shift+S) except with the "whole monitor" capture method, where it is excluded from capture so the app's own capture doesn't see the boxes and ring drawn over the slots. Sizes scale with the client height (designed at 1440 px).
  - The **cue** (top-left corner at 56% / 56% of the game area by default): a diamond in the pick's color, solid when the pick gets the bonus and hollow when it starts a new chain; LIGHT or HEAVY with the bound button; the combo name; a LETHAL chip when only one slot is lit; a bar and countdown for the waiting buff; and what to press in the current mode. With no prompt but a buff waiting, it shows WAITING with the timer.
  - A gold **ring** around the HUD slot of the pick (when that slot is lit).
  - The **mode indicator** (top right): "Mode 1: advisory", "Mode 2: on Mouse 4" or "Mode 2: instant" (amber), or "detection off". Its second line shows what Mode 2 last did or why it didn't press (e.g. "Mouse 4 pressed, but no Varied Combo prompt is lit", "Windows refused the input (SendInput error 5)"), and in the debug view the last button Raw Input saw. "Show the mode indicator" in Settings hides it, except while Mode 2 is on.
  - A short **notice** on the status line, e.g. when Mode 2 is requested before it's allowed.
  - A **status line** (top left) for problems: unsupported aspect ratio, capture failure.
  - Debug: the two **detection boxes** with their state, shares, and the hue and saturation of each box's average bright color (also in the recorder's `readings.csv`), for tuning thresholds from a screenshot.
- **Tray icon**: status tooltip, detection toggle, mode switch, settings, data folder, quit.
- **Settings window** (stays open after Save, which applies the changes at once): buff window (5 / 8 s), chain starter, Light / Heavy / Varied key bindings (captured by pressing them, mouse side buttons included), hotkeys, Allow Mode 2 (with the Terms of Use warning), mode indicator, cue position and size, ring, detection boxes, capture method, debug recorder. Thresholds and slot coordinates are only in the JSON file.

### 4.1 Hotkeys (rebindable)

| Key | Action                                             |
| --- | -------------------------------------------------- |
| F7  | Detection on/off                                   |
| F8  | Cycle Mode 1 → Mode 2: on my key → Mode 2: instant |
| F9  | Stop everything (detection off, Mode 1)            |

Hotkeys are matched against Raw Input key presses, not registered with `RegisterHotKey`: those don't fire while the game is in front, because a game can opt out of them (`RIDEV_NOHOTKEYS`). The keys still reach the game, so pick ones it doesn't use. Hotkeys are ignored while the Settings window has focus, so their boxes can rebind them; a save applies new hotkeys right away.

---

## 5. Data and files

Everything lives in `%AppData%\TwoTone`:

| File                | Contents                                                                 |
| ------------------- | ------------------------------------------------------------------------ |
| `settings.json`     | `AppSettings` (missing fields take defaults; a broken file gives defaults) |
| `input-log.txt`     | Every input Mode 2 sent                                                  |
| `app.log`           | Capture problems and unexpected errors                                   |
| `recordings/<time>/` | Debug recorder: `readings.csv` (every frame's shares) and BMP slot crops, 4 per second |

The mode is never saved: the app always starts in Mode 1.

---

## 6. Technical architecture

### 6.1 Stack

- C# 14 / .NET 10, WPF for the overlay and settings, WinForms only for the tray icon.
- [ScreenCapture.NET.WGC](https://www.nuget.org/packages/ScreenCapture.NET.WGC/) 4.0 for window capture with GPU-side capture zones (and monitor capture as the fallback method).
- A small hand-written `NativeMethods` (`LibraryImport`) for Raw Input, `SendInput` and window geometry. Struct layouts are 64-bit; the app ships for win-x64 only.
- Runs as administrator (`app.manifest`), because the game does and Windows blocks input from lower-privilege apps; per-monitor DPI v2 so every coordinate is in physical pixels.

### 6.2 Structure

```
apps/2t/
├── TwoTone.slnx, global.json, Directory.Build.props
├── Normal.png, Varied1.png, Varied 2.png, Varied 3.png   reference screenshots (2560×1440 client)
└── src/
    ├── TwoTone.Core/            net10.0, no Windows APIs
    │   ├── Combo.cs
    │   ├── Detection/           SlotLayout, DetectionThresholds, SlotSampler, SlotFilter, PromptFrame, SlotState, PixelRect
    │   ├── State/               ComboTracker, DecisionEngine, ComboSettings
    │   └── Settings/            AppSettings, InputBinding, SettingsStore
    └── TwoTone.App/             net10.0-windows, WPF
        ├── App.xaml(.cs)        single instance, startup checks
        ├── AppController.cs     wires everything; all state on the UI thread
        ├── Capture/             SlotCapture (ScreenCapture.NET), DebugRecorder
        ├── Game/                GameWindow (find wwm.exe, geometry)
        ├── Native/              NativeMethods, RawInputObserver, InputInjector, HotkeyManager
        ├── Overlay/             OverlayWindow, OverlayModel
        ├── SettingsWindow.xaml(.cs), TrayIcon.cs, InputNames.cs, AppPaths.cs, LogFile.cs, AppMode.cs
        └── app.manifest
```

### 6.3 Threading

The capture loop (`ScreenCaptureLoop`) measures both zones on its own thread and posts the shares to the UI thread with `Dispatcher.InvokeAsync`. Raw Input (which also drives the hotkeys) arrives on the UI thread through a hidden window. Everything else runs on the UI thread, so there are no locks in the logic. The capture thread must never wait for the UI thread, because stopping the capture waits for the capture thread.

---

## 7. Build and release

- `.github/workflows/2t.yml` runs on pull requests and pushes to `main` that touch `apps/2t/**` (or by hand). Changes to only Markdown files or the reference screenshots don't trigger it.
- It publishes `TwoTone.exe` (self-contained, single file, win-x64) on `windows-latest`. Pull requests keep it as a workflow artifact; `main` also creates a GitHub Release tagged `2t-v1.0.<run number>`.
- The repo is public, so releases are public downloads, by the owner's choice.
- The exe is unsigned: Windows SmartScreen warns on first launch ("More info", then "Run anyway"), and it asks for administrator rights on every start.

---

## 8. Out of scope

- Arena (or any PvP) detection: the owner switches Mode 2 off himself.
- Momentum gauge reading and a Lethal combo counter: the pick never depends on them.
- A calibration screen: the HUD position is fixed per resolution; the detection-box debug view and the JSON file cover a patch that moves it.
- Ultrawide and other non-16:9 aspect ratios.
- Automated tests, by the owner's choice.

---

## 9. Legal

Unofficial fan project, not affiliated with Everstone Studios or NetEase. Section 4.5(a) of the game's [Terms of Use](https://www.wherewindsmeetgame.com/termsofuse.html) bans automation software that simulates player input; Mode 2 does exactly that and is used at the player's own risk. Mode 1 only reads pixels from the screen.
