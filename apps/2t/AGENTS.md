# TwoTone (Bellstrike Bolt assistant) - Agent Guide

Guidelines for working on **TwoTone** (`apps/2t`), one of five apps in this monorepo (the others are `apps/boss-guide`, `apps/reforge`, `apps/speedrun` and `apps/pvp`). Read this before changing anything here. The full spec is [docs/2t-app.md](../../docs/2t-app.md).

## What this app is (and is not)

- A Windows overlay for the dual-spear **Bellstrike - Bolt** path in Where Winds Meet. It reads the two HUD attack slots, works out which Varied Combo gets the cross-buff bonus, and shows it. Mode 2 can press the attack for the player.
- C# / .NET 10, WPF (WinForms only for the tray icon), [ScreenCapture.NET.WGC](https://www.nuget.org/packages/ScreenCapture.NET.WGC/) for capture. **Not** part of the pnpm workspace: no `package.json`, no Node.
- It does **not** read game memory, inject code, use a driver, or try to hide from the anti-cheat. It only reads screen pixels and, in Mode 2, sends plain `SendInput`. Keep it that way.
- It does **not** detect Arena or PvP, read the momentum gauge, count Lethal combos, or offer a calibration screen. All were dropped on purpose (see the spec's "Out of scope").

## The one mental model that matters

Two pure pieces in `TwoTone.Core` hold all the game logic; everything in `TwoTone.App` is a thin Windows layer around them.

```
slot pixels --SlotSampler--> shares --SlotFilter--> PromptFrame (Light, Heavy: Lit / Unlit / Unknown)
player presses + Mode 2 presses ----------------------------> ComboTracker --> LastCast, LastCastAt
PromptFrame + LastCast + now --DecisionEngine.Decide()--> Advice (Pick, Boosted, Reason) --> overlay / InputInjector
```

The decision: while the buff is up, the opposite of the last cast; when no buff is waiting, `ChainStarter` (cyan); one lit slot means Lethal and the app follows it.

## Architecture

- `src/TwoTone.Core/Detection/` - `SlotLayout` (slot centers and box size as shares of the client area, measured on the reference screenshots), `DetectionThresholds` (color rules), `SlotSampler` (BGRA pixels → prompt-color and grey shares), `SlotFilter` (hysteresis + 2-frame debounce → `SlotState`), `PromptFrame`.
- `src/TwoTone.Core/State/` - `ComboTracker` (which combo was cast and when), `DecisionEngine` (the pick and the buff timer), `ComboSettings`.
- `src/TwoTone.Core/Settings/` - `AppSettings` and friends, `SettingsStore` (JSON load/save that never throws on load).
- `src/TwoTone.App/AppController.cs` - wires capture, Raw Input, hotkeys, tracker, decision, overlay and tray. **All state lives on the UI thread.**
- `src/TwoTone.App/Capture/SlotCapture.cs` - ScreenCapture.NET window (or monitor) capture with two zones, measured on the capture thread and posted to the UI thread. `DebugRecorder` writes readings and BMP crops.
- `src/TwoTone.App/Native/` - `NativeMethods` (hand-written `LibraryImport`, 64-bit layouts), `RawInputObserver`, `InputInjector`, `HotkeyManager`.
- `src/TwoTone.App/Overlay/` - `OverlayWindow` (transparent, click-through, topmost; excluded from capture only with the monitor capture method, so screenshots show it otherwise) and `OverlayModel`.
- `src/TwoTone.App/SettingsWindow.xaml`, `TrayIcon.cs`, `App.xaml` - the rest of the UI. There is no main window.

## Invariants that are easy to get wrong

- **Unknown is never "dark".** A slot that is neither lit nor the grey unlit diamond is `Unknown` (menu, map, cutscene, death screen). It must pause tracking, hide the cue and block Mode 2. Never let it count as a slot going dark, or a click in a menu becomes a cast.
- **A cast is attributed on the dark frame, not the press.** The cast is the latest Light/Heavy press from the last 2 s whose color the prompt offered, including a press made before the prompt showed (players buffer the combo during the trigger skill). Its time is the frame where a lit slot went dark (when the combo started and the buff was granted). Don't require the press to happen while the slot reads lit, and don't use a fixed window after the press: buffered presses land on both sides.
- **The expected pick comes first** (`DecisionEngine.NextPick`: opposite of the last cast while its buff is up, else the chain starter; Lethal lights that same color). A lone lit slot that matches it is used at once; one that doesn't waits up to `SingleLitSettle` (250 ms) for the other slot, because red crosses the threshold several frames before cyan when a prompt fades in. Don't go back to judging fades by the other slot's color share: cyan starts its fade too late for that.
- **The Varied key never waits for detection.** With a prompt up it follows the prompt; otherwise it presses `NextPick` right away and the game buffers it like a player's early press.
- **Instant counts presses per prompt use**, reset by a seen cast or every slot going dark, not per set of lit slots, so a late-lighting or late-fading slot gets no second press.
- **Latency matters.** Capture is uncapped (`MaxCaptureFps` 0) because a cap sleeps on the coarse Windows timer; `Press` sends the input before logging or rendering. Don't add work in front of `PressAndReportAsync`.
- **One slot going dark while the other stays lit is a misread** (`ComboTracker.IsMisread`), unless the lit one only just lit up (Lethal handing over). Counting a pale-cyan flicker as a cast made the app suggest red over and over.
- **Lit is accepted on the first frame**, unlit and unknown after `StableFrames`. A buffered combo can light its slot for a frame or two; don't debounce lit.
- **Both slots go dark on any cast** (the owner checked), which is why presses, not slots, say which combo was cast.
- **The buff timer is the only reset.** No special case when Lethal ends: the owner confirmed the buff carries over. A repeated color restarts the timer for the other color.
- **Chain starter, not "free pick".** With no buff waiting, suggest `ChainStarter` (cyan) even if the last cast was cyan: the first combo of a chain never gets the bonus, so it should be the weaker one.
- **Coordinates are client-area pixels.** Window capture frames include the title bar and borders; zones are offset by `GameGeometry.OffsetInFrame*`. Monitor capture offsets by the client's screen position minus the display's. Only 16:9 is supported.
- **The capture thread never waits for the UI thread.** `SlotCapture.Stop` waits for the capture thread, so capture-thread code only posts with `InvokeAsync` and never takes a lock the UI thread holds while stopping.
- **Mode 2 guards stay.** Off at every start (the mode is never saved), allowed only via the "Allow Mode 2" checkbox in Settings (never a modal dialog over the game), game in front (re-checked with `GameWindow.IsForeground` right before each press), detection on, both slots readable, not while the player holds Light or Heavy, every press logged, mode indicator on screen while Mode 2 is on (the setting can't hide it then). Its own input is tagged with `RawInputObserver.InjectedMarker` so the observer skips it.
- **A press on a lit slot is the presumed cast** (`Presume`): every slot lit at that moment is used up until it goes dark, and the presumed cast counts as the last cast until the tracker confirms one. Decisions, Mode 2 and the ring use `_offered` (the frame minus used slots), never the raw frame; the debug boxes show the raw frame. Without this, a spammed Varied key pressed the just-cast color again (a plain attack) while its slot faded.
- **Instant retries only if the presumed cast runs out** (slot still lit 1 s after the press), at most 3 presses of the same pick.
- **Mode 2 explains itself.** Every press or refusal sets the note under the mode indicator (`NoteAuto`); keep that when changing the press path, it's how a "Mode 2 does nothing" report gets diagnosed.
- **Hotkeys come from Raw Input, not `RegisterHotKey`.** `RegisterHotKey` hotkeys don't fire while the game is in front (games can opt out with `RIDEV_NOHOTKEYS`), so `HotkeyManager` matches `RawInputObserver` presses with exact modifiers. Don't switch back.
- **No anti-detection.** No driver input, no memory reads, no injection, no randomized timing to look human. If the game stops accepting `SendInput`, Mode 2 stops working; don't work around it.
- **Elevation is required.** `app.manifest` asks for administrator rights because the game runs elevated; without it Windows blocks Mode 2's input to the game.
- **x64 only.** The P/Invoke structs (`RAWINPUTHEADER`, `INPUT`) use 64-bit layouts and the project publishes `win-x64`.

## Adding or changing behavior

1. Put game rules in `TwoTone.Core` as plain code with no Windows APIs, and wire them up in `AppController`.
2. **No automated tests in this app, by the owner's choice.** Don't add test projects. Check changes with the exe on Windows in the Training Ground (the "show detection boxes" toggle and the debug recorder help).
3. Comments explain the *why* (a repo-wide rule).
4. **Update [docs/2t-app.md](../../docs/2t-app.md)** whenever rules, detection, settings, the UI or the release flow change.
5. If you add a setting, give it a default in the record so older `settings.json` files keep loading, and handle a null section in `SettingsStore.Normalize`.

## Commands

The app only runs on Windows; it builds anywhere with the .NET 10 SDK (`EnableWindowsTargeting`).

- Build: `dotnet build apps/2t/TwoTone.slnx`
- Run (Windows, as administrator): `apps/2t/src/TwoTone.App/bin/Debug/net10.0-windows/win-x64/TwoTone.exe`
- Publish the exe like CI: `dotnet publish apps/2t/src/TwoTone.App -c Release -o apps/2t/publish`
- `pnpm lint` (Biome) ignores this app's C# and XAML.

## Conventions

- Nullable and implicit usings are on (`Directory.Build.props`). The App project removes WinForms' implicit `System.Drawing` and `System.Windows.Forms` usings because they clash with WPF types; refer to WinForms types through the `Forms` alias in `TrayIcon.cs`.
- WPF projects get **no implicit `System.IO`** (it would clash with `System.Windows.Shapes.Path`). App files that use `File`, `Directory`, `Path` or `IOException` need an explicit `using System.IO;` (Core has it implicitly).
- WPF's `System.Windows.Input` also defines `InputBinding`, `InputDevice` and `MouseButton`; alias the Core types where both namespaces are imported (see `SettingsWindow.xaml.cs`).
- Overlay sizes are designed for a 1440 px tall game and scaled by `clientHeight / 1440`.
- User-facing text is plain English; name things the way the game does (Rainhush Verdict, Windcalm Plunder, Clear Law, Noble Path, Lethal).

## Deployment

`.github/workflows/2t.yml` builds `TwoTone.exe` on `windows-latest` for pull requests and pushes to `main` that touch `apps/2t/**`. Pushes to `main` also create a public GitHub Release tagged `2t-v1.0.<run number>`, by the owner's choice. The version (`-p:Version`) shows in the exe's properties and the tray menu.
