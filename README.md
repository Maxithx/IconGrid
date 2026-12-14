# IconGrid

IconGrid is a Windows launcher, hardware control center, and desktop overlay built with WPF and MVVM. It combines shortcut organization, layout presets, live system telemetry, GPU tuning (undervolt and safe overclock) and power-saving tools, hotspot monitoring, and a dedicated gaming overlay with real-time FPS — all in a launcher that can collapse into a 10px auto-hiding peek strip.

## Download and unsigned beta

Get the latest beta from [GitHub Releases](https://github.com/Maxithx/IconGrid/releases). The installer is **self-contained** and includes the .NET 10 Desktop runtime, so no separate .NET installation is required.

> **Unsigned beta / SmartScreen**  
> Beta builds are not code-signed yet. When downloading `setup.exe` from a browser, Windows SmartScreen may show **"Windows protected your PC"**. If you trust the source, choose **More info → Run anyway**. Each release includes SHA256 hashes so you can verify the download. Code signing is planned for a later release.

---

## Main Launcher

![IconGrid main launcher](Assets/git-img/IconGrid.png)

- `Views/Launcher/MainWindow.xaml` is the main launcher shell containing the logo area, live monitor strip (CPU / GPU / ping / network), tab bar, shortcut grid, idle hide button, and settings entry point.
- Shortcut icons are fully drag-and-drop manageable with right-click context menus (rename, change icon, run as admin, copy path, remove).
- Closing the launcher follows the same rule as the in-app close button: it exits the app completely, which also stops the elevated hardware agent and the native FPS worker. A second launch never spawns a duplicate instance — it brings the running one to the front and exits, so a stale FPS target can never be inherited from a previous session (single-instance guard).

### Categories (tabs)

Shortcuts are organized into category tabs at the top of the launcher (Games, Apps, Video, etc.). Each tab is shown as a clickable pill-shaped button:

- **Add tab** — click the `+` button next to the tabs to create a new category.
- **Rename / Remove tab** — right-click any tab for rename and remove options.
- **Reorder tabs** — drag any tab horizontally and drop it before or after another to change the order. The selected tab stays selected.
- **Move shortcut to another tab** — drag any shortcut icon from the grid and drop it onto a different category tab. The shortcut moves to that category and appears at the end of its list. Drop on the same tab does nothing (no duplicates).
- Tab order and category assignments are persisted across restarts.

### Launcher hide modes

Configured on the Startside settings page:

| Mode | Behavior |
|---|---|
| **Always visible** | Launcher stays open — never hides itself. |
| **Manual hide** | Click the mini-button in the icon area to toggle between visible and a 10px peek strip at the screen edge. Click the peek strip to show it again. |
| **Auto-hide** | After 1–10 seconds of mouse inactivity (configurable delay), the launcher slides up (top half of screen) or down (bottom half) to a 10px peek strip. Hover over the peek strip to reveal the launcher, or click it. The launcher re-hides automatically when the mouse leaves. |

- **Peek activation** — choose "Hover" (proximity detection — move mouse near the 10px strip) or "Click only".
- **Settings-open suppression** — auto-hide is automatically paused while the Settings window is open so you can configure without interruption.
- **Drag clamping** — after dragging the launcher, it snaps back into the work area so it can't be pulled entirely off-screen. Multi-monitor drag can be enabled via a toggle setting.

<!-- TODO: Screenshot — Launcher in auto-hide peek mode (10px strip visible at screen edge) -->
<!-- Replace: Assets/git-img/IconGrid-peek.png -->

### Collapsed tab view

IconGrid features a clean toggle between full and collapsed views. Clicking an active category tab hides the icon area, collapsing the UI to only show the top bar and system monitors. Clicking the tab again smoothly slides the icon area back into view.

![IconGrid collapsed state Screenshot](Assets/git-img/IconGrid-collapsed.png)

### Carousel & Grid view modes

Shortcut icons can be shown in two view modes, controlled by a toggle on the GenvejsIkoner (shortcut icons) settings page. The settings page is split into dedicated sections so it is always clear which options apply to which view:

1. **Grid view** — icons laid out in multiple vertical rows, scrolled with a thin vertical scrollbar. Grid-only settings: **icons per row**, **icon row spacing**, and **bottom padding (last row)**.
2. **Carousel view** — a single horizontal row, scrolled with the mouse wheel or a thin horizontal scrollbar. Carousel-only setting: **visible icons** (1–12, default 4) — controls how many icons are visible at once; fewer icons = more space between them. The horizontal spacing in carousel mode is independent of the grid's row settings.

A single shared **icon size** slider (82%–150%) applies to both views. The 82% floor guarantees carousel icons never clip, since the viewport height is derived from the scale.

![Shortcut icons settings](Assets/git-img/Shortcut-icons.png)

### Layout presets

![IconGrid Layout settings](Assets/git-img/Layout-settings.png)

IconGrid can arrange open windows into a saved layout and run it directly from the Layout page. Choose a default layout, run it now, save the current arrangement, skip minimized windows, limit the arrangement to the active screen, or reserve a fixed slot for the launcher.

### Settings window

![IconGrid Settings Screenshot](Assets/git-img/Settings.png)

- `Views/Settings/SettingsWindow.xaml` is the dedicated settings shell with sidebar navigation and modular pages.
- `Views/Settings/SettingsWindowCoordinator.cs` handles opening, reuse, placement, and shutdown.
- The **Resources** page (`Views/Settings/Pages/ResourceMonitorPage.xaml`) is a read-only, live monitor modelled on the Windows Resource Monitor: per-process disk read/write throughput and per-volume queue/throughput (WMI performance classes), plus active TCP connections with their owning process (IP Helper). A third Disk pane keeps a rolled-up **"writes the most over time"** ranking per program (total, this session and a peak-rate column) taken directly from Windows' per-process I/O counter (`GetProcessIoCounters`, the number Task Manager shows as "I/O writes"). Nothing is stored on disk for that view — IconGrid keeps the session baseline in memory only. The counter covers all process I/O (files, pipes and network), so it is a ranking, not exact SSD wear. Data comes from language-independent WMI / IP Helper calls and needs no elevation.

### Live telemetry

- Live CPU, GPU, ping, and network telemetry in the launcher top bar powered by `LibreHardwareMonitorLib` and the elevated hardware agent.
- Detailed GPU telemetry includes hotspot, core and memory clock, VRAM usage, power draw, fan speed, and voltage.
- On a hybrid machine (integrated APU plus discrete card) the Hardware page lists every graphics device, while the monitor row and the gaming overlay report the primary (discrete) card — the one that actually renders frames.
- FPS capture uses a passive ETW-based pipeline with a separate native FPS worker — no injection, no DLL detours, and no graphics API hooking.
- Detailed sensor and diagnostic data lives on the **Hardware** page; see [Hardware tools](#hardware-tools).

---

## Gaming Overlay

![IconGrid Gaming Overlay](Assets/git-img/Gaming-overlay.png)

- `Views/Launcher/GamingOverlayWindow.xaml` is a compact always-on-top monitor designed for in-game use.
- The overlay shows live FPS, CPU, GPU, ping, and network stats in a single-row shell with subtle dividers for readability.
- `Download` / `Upload` bandwidth stats are intentionally removed from the overlay and remain only on the main launcher monitor row.

![Gaming Overlay settings page](Assets/git-img/Gaming-overlay-main.png)

### Default position

Like classic overlay tools, the gaming overlay snaps to a user-chosen standard placement. Pick one on the Gaming Overlay settings page — **Top/Bottom × Left/Center/Right**, or **Custom**:

- **TopLeft / TopCenter / TopRight** — flush against the screen edge (no margin)
- **BottomLeft / BottomCenter / BottomRight** — flush against the bottom edge
- **Custom** — keep your drag position, never repositioned

When the overlay opens or the display resolution changes (game start/exit), it snaps to the chosen placement. Overlay is never locked — you can always drag it elsewhere, and the position is saved.

### Overlay scale

Slider ranges **100% to 150%** — the same percentage produces the same on-screen size regardless of resolution:

| Screen resolution | Slider 100% | Slider 150% |
|---|---|---|
| 3840×2160 (4K) | 100% | 150% |
| 2560×1440 (1440p) | 100% | 150% |
| 1920×1080 (1080p) | 100% | 150% |

IconGrid can remember a different default scale **per resolution**. When a game changes the display resolution, the overlay automatically adopts that resolution's saved scale, and scales back when the game exits.

### Transparent background

Two independent transparency modes:

- **Always transparent** — overlay background is always transparent. Text color is customizable (white, black, yellow, blue, green, pink, cyan, or a custom Windows color).
- **Auto transparent (while in game)** — overlay automatically becomes transparent only when a game is running. On the Windows desktop it keeps its normal opaque background — best of both worlds.

When either mode is active, overlay text switches to your chosen custom color for legibility against the transparent background. A color picker with 7 preset swatches (highlighted with accent-colored ring) and a "Custom color..." Windows dialog is available on the Gaming Overlay settings page.

### Game behavior (auto-hide + auto-show)

When a game is launched (from IconGrid or detected externally via the FPS pipeline):

- **Auto-hide** — the launcher hides or minimizes depending on the configured `GameLauncherAutoBehavior` (Do nothing / Auto-hide / Minimize to taskbar).
- **Auto-show overlay** — the gaming overlay opens automatically at its configured position and scale. **On by default** (can be turned off on the Gaming Overlay settings page).
- **Auto-scale** — the overlay adopts the per-resolution scale for the resolution the game switches to.
- **Auto-close** — when the game exits, the overlay closes and the launcher is restored.

This applies to games launched both **from IconGrid** and **externally** (Steam, Uplay, EAC, etc.) — the elevated FPS agent detects the tracked process.

### Minimising the launcher (tray icon)

The launcher is a floating bar with no taskbar button, so the minimise button sends it to the **notification area** instead of the taskbar:

- A tray icon appears next to the clock (on Windows 11 it starts in the hidden-icons flyout — drag it out to pin it).
- **Left click** the tray icon to bring the launcher back.
- **Right click** for **Open IconGrid**, **Settings** and **Exit IconGrid**.
- The icon disappears as soon as the launcher is visible again, and it is cleaned up on exit.

Games that use the *Minimize to taskbar* launcher behavior still minimise to the taskbar (that setting is respected); the tray icon is the path for the launcher's own minimise button and for any other minimise of the floating bar.

### Recommended game display mode

- Use **Fullscreen Windowed** (borderless) for the best overlay experience.
- **Exclusive fullscreen** can hide or mis-scale the overlay. The overlay does appear, but clicking it alt-tabs you out of the game — making it impractical. Switch to Fullscreen Windowed.

### Skin Studio

`Views/Settings/Pages/SkinStudioPage.xaml` is a dedicated skin editor for the gaming overlay.

![Skin Studio](Assets/git-img/Skin-studio.png)

- Start from a preset or customize colours, fonts, divider style, and corner radius with a live preview.
- Import a screenshot or game key art to extract a starting palette locally — images are never uploaded.
- Use the module builder and blueprint JSON to add, remove, reorder, and configure overlay modules and layers.
- Changes apply to the overlay immediately and are saved automatically.
- Skin Studio only changes presentation and module composition; game detection, FPS capture, and telemetry remain unchanged.

---

## Hardware tools

### NVIDIA GeForce GTX/RTX only

> **GPU tuning and GPU power saving are NVIDIA-only and target GeForce GTX/RTX cards.**<br>
> AMD and Intel GPUs are not supported for these features.<br>
> GPU tuning additionally requires MSI Afterburner installed (start it once so it creates its profile file). IconGrid creates and saves the tuning profiles itself.

The **Hardware** page combines system diagnostics with GPU control. Sensor data comes from the elevated hardware-monitor agent (`LibreHardwareMonitorLib`, NVIDIA NVML, and PawnIO where supported).

![IconGrid Hardware page](Assets/git-img/Hardware.png)

### System diagnostics

- **CPU:** model, cores/threads, live temperature, usage, clock, boost clock, and voltage.
- **GPU:** model, vendor, **architecture/generation** (for example **Turing · RTX 20 series**), reference base/boost clock and TDP where the model is in the curated catalog, live edge temperature, hotspot, core clock, memory clock, VRAM usage, power, fan speed, and voltage.
- **Motherboard:** model and BIOS information.
- **Memory:** layout, type, speed, timings, module count, and voltage.
- **Disks:** model, health, size, temperature, power state, activity, read/write rates, and SMART details where the drive supports it.

### GPU tuning (undervolt and safe overclock)

> **Supports only NVIDIA GeForce GTX/RTX.**<br>
> AMD and Intel GPUs are not supported for tuning.<br>
> MSI Afterburner must be installed and started once; IconGrid creates and saves the tuning profiles.

The GPU tuning card drives **MSI Afterburner profiles** instead of writing to the GPU directly — Afterburner owns the signed driver path for the voltage/frequency curve.

- **Live GPU status:** core clock, memory clock, voltage, and temperature in a dedicated card.
- Inspect the stock V/F curve and the selected profile's curve in the built-in chart.
- Generate an undervolt curve at a target clock and voltage, with a configurable power limit.
- **Safe clock offsets:** core `−150…+150 MHz` and memory `−500…+500 MHz` on known desktop cards. Negative values underclock/undervolt; positive values overclock.
- **Effective max clock** shows the selected curve target plus the core offset before applying.
- **Apply tuning** writes the curve, power limit, and offsets to the selected profile and applies it through MSI Afterburner.
- Save the curve to a profile slot; occupied slots require confirmation before overwrite. Mark profiles as **Active** or **Inactive**, and delete profiles after confirmation.
- A backup of the Afterburner profile file is written before IconGrid changes it.
- While a game has focus, IconGrid can also apply a clock ceiling so the card cannot boost above the selected tuning target.

#### Supported GPUs

IconGrid ships a curated catalog of common **desktop** GTX/RTX models. The catalog is used to show architecture/generation and reference specs, and to choose a conservative clock-offset envelope. It is not a guarantee that every individual card can reach a given clock.

| Architecture | Generation | Curated models |
|---|---|---|
| **Blackwell** | RTX 50 | RTX 5090, 5080, 5070 Ti, 5070, 5060 Ti, 5060 |
| **Ada Lovelace** | RTX 40 | RTX 4090, 4080 SUPER, 4080, 4070 Ti SUPER, 4070 Ti, 4070 SUPER, 4070, 4060 Ti, 4060 |
| **Ampere** | RTX 30 | RTX 3090 Ti, 3090, 3080 Ti, 3080, 3070 Ti, 3070, 3060 Ti, 3060, 3050 |
| **Turing** | RTX 20 | RTX 2080 Ti, 2080 SUPER, 2080, 2070 SUPER, 2070, 2060 SUPER, 2060 |
| **Turing** | GTX 16 | GTX 1660 Ti, 1660 SUPER, 1660, 1650 SUPER, 1650 |
| **Pascal** | GTX 10 | GTX 1080 Ti, 1080, 1070 Ti, 1070, 1060, 1050 Ti, 1050 |

- Known desktop models get the full safe offset envelope: **±150 MHz core / ±500 MHz memory**.
- Unknown NVIDIA models still get architecture detection where possible, but use a stricter **±100 MHz core / ±300 MHz memory** envelope.
- Laptop GPUs use architecture detection only. Their VRAM, TDP, and safe limits can differ significantly from the desktop card with the same name.
- The catalog lives in `Helpers/Hardware/NvidiaGpuCatalog.cs` and contains reference VRAM type, bus width, base/boost clock, and TDP for each model.

### GPU power saving

Power saving lowers heat and noise while a game is running in the background.

- Enable **Reduce GPU power when the game is not focused** on the **Gaming Overlay** settings page.
- Configure the background **power limit** (50–100 %), **clock cap** (30–100 %), and optional **temperature limit** (60–85 °C).
- The low-power profile is active only while a confirmed game session is running and the game window does not have focus.
- Original limits and clocks are restored when the game regains focus, exits, or IconGrid shuts down.
- The card shows a live measured status: temperature, clock, ceiling, power, fan, and power-limit range.
- Requires an NVIDIA GPU and the hardware monitor agent (NVML). It is independent of whether the gaming overlay is open.

### Hotspot monitoring

Hotspot is the hottest point on the GPU die — usually 10–20 °C above the edge temperature shown in the overlay, and the temperature the card actually throttles on.

![IconGrid hotspot monitoring](Assets/git-img/Hot-spot-monitoring.png)

- Optional alarm with a configurable threshold from **90–105 °C**.
- A second warning triggers when hotspot sits more than **15 °C** above the GPU edge temperature, which usually points to cooler contact rather than a software setting.
- The saved **top hotspot** record survives restarts and is checked against the alarm threshold.
- A rolling **20-minute graph** plots hotspot and GPU temperature.
- The **hotspot readings** table shows the latest five measurements with time, hotspot, GPU, GPU MHz, memory MHz, VRAM, power, and the running game.
- **Clear readings** removes both the history and the rolling graph after confirmation.
- Available only on GPUs that expose a hotspot sensor; sensor support varies by model and driver.

### Cleanup

The **Cleanup** page finds allowlisted cache and maintenance files without deleting anything automatically.

![IconGrid Cleanup page](Assets/git-img/Cleanup.png)

- Scans NVIDIA DXCache/GLCache, DirectX shader cache, IconGrid trace/error logs, Afterburner backups and IconGrid config backups.
- Shows every found file in a selectable grid with type, size, modified time and full path.
- Nothing is deleted until you select files and confirm the deletion dialog.
- Locked or in-use files are reported instead of forcing deletion.
- Never touches configuration, shortcuts, layouts, game saves or personal files.
- Close games and capture tools before cleaning GPU shader caches; shader caches rebuild on the next game launch.

---

## Settings pages

| Page | Description |
|---|---|
| **Startside** | Startup mode, topmost behavior, UI scale, **hide mode** (Always visible / Manual / Auto), **auto-hide delay** (1–10 sec), **peek activation** (Hover / Click), language (Dansk / English) |
| **GenvejsIkoner** | Shortcut icon settings split by view: **Grid view** (icons per row, row spacing, bottom padding), **Carousel view** (visible icons 1–12), shared **icon size** (82–150%), scrollbar on/off |
| **Layout** | Layout presets, saved layouts, icon grid slot reservation, window arrangement |
| **Gaming Overlay** | Overlay **scale** (100–150%), **per-resolution defaults**, **position presets**, **transparent background** + auto-transparent while in game, **text color picker**, **game auto-behavior** (auto-show, restore launcher, auto-close on game end, launcher behavior), **GPU power saving** while the game is in the background, **FPS/ETW setup status**, **Game Resolution** (per-game display resolution switching) |
| **Hardware** | CPU, GPU, RAM, motherboard, and disk diagnostics with live sensor data; GPU architecture/catalog info, undervolt and safe-overclock profiles, and hotspot monitoring |
| **Cleanup** | Scans allowlisted GPU shader caches and IconGrid maintenance files; shows every found file, lets you select and confirm deletion, and reports freed space |
| **Monitor row layout (Home)** | Element gaps/dividers/bar gaps for the live monitor strip, gaming overlay background height, and the **ping target** for the "Net" value (Auto → Cloudflare/Google/router, router only, fixed provider, or custom host) |
| **Skin Studio** | Overlay skin editor: presets, colours, fonts, corner radius, image palette import, live preview, and module/blueprint editing |
| **Hjælp** | Help and troubleshooting content |
| **About** | Version info, app description, credits, and the **Debug / Test** diagnostics section (FPS/ETW setup status, trace-log size + **Clean trace log**) |

<!-- TODO: Screenshot — Startside settings page showing hide mode dropdown + peek toggle -->
<!-- Replace: Assets/git-img/Settings-Startside.png -->

<!-- TODO: Screenshot — Gaming Overlay settings page showing scale slider + position preset dropdown + transparency toggles -->
<!-- Replace: Assets/git-img/Settings-GamingOverlay.png -->

---

## Game Resolution — per-game display resolution switching

> Configured from the **Gaming Overlay** settings page.

IconGrid can automatically switch your monitor to a lower resolution before launching a game, and restore the original resolution when the game exits.

**Why this exists:** When you run Windows at 4K, your GPU may struggle in games. Switching the game to Fullscreen Windowed at 1440p lets the overlay work correctly, and letting IconGrid change the monitor resolution at launch gives you smooth performance without compromising desktop sharpness.

**How it works:**
- Each shortcut can have a **Game Resolution** (3840×2160, 2560×1440, 1920×1080, etc.) configured on the Gaming Overlay settings page.
- IconGrid changes the primary monitor resolution before launch.
- The resolution is **sticky** — it only reverts when the game process actually exits (not when you alt-tab away).
- The overlay's scale and position automatically follow the new resolution.
- When the game exits, the original resolution is restored along with any desktop window layout.

---

## Architecture

> Full folder/file reference: [`PROJECT_STRUCTURE.md`](PROJECT_STRUCTURE.md).

### Models

- `Models/` contains shared data contracts and enums: `ConfigModel`, `LauncherItem`, `LauncherHideMode`, `GamingOverlayPositionPreset`, layout data, startup mode definitions, and GPU tuning/power-saving/hotspot settings.

### ViewModels

- `ViewModels/MainViewModel.cs` — root launcher view model (partial class).
- `ViewModels/MainViewModel.*.cs` — modular partials: `.Settings`, `.Items`, `.Layout`, `.Localization`, `.Overlay`.
- `ViewModels/Launcher/` — launcher-specific state and managers.
- `ViewModels/Settings/` — config state and persistence (small state objects that keep `MainViewModel` from growing into a feature dump).

### Views

- `Views/Launcher/` — main launcher shell and gaming overlay window.
- `Views/Settings/` — settings shell, pages, and coordination helpers.
- `Views/Settings/Pages/` — Startside, GenvejsIkoner, Layout, Hardware, Gaming Overlay, Game Resolution, Skin Studio, Help, and About.
- `Views/StartsideStyles.xaml`, `Views/TemplateGuidelines.xaml` — shared view resources.

### Controls

- `Controls/Launcher/` — `LauncherTopBar`, `LauncherTabsBar`, `LauncherGrid`
- `Controls/Common/` — shared controls (`LauncherLogo`, `SliderRow`)

### Helpers

- `Helpers/Launcher/` — `LauncherWindowModeController`, `SingleInstanceGuard`, `SystemMonitor`, `DynamicIconHelper`, `WindowLayoutEngine`, `LauncherWindowInterop`, `DevOverlayController`, `LauncherDragDropHelper`, `LauncherShortcutActions`, `LayoutMenuController`, `PawnIoWarningController`, `MonitorPollingController`
- `Helpers/Settings/` — config, localization, startup, theme helpers
- `Helpers/Hardware/` — hardware monitor agent, ETW/FPS pipeline, native FPS agent runner, FPS smoothing, `GameProcessClassifier` (the single "is this a game?" policy), `GpuProcessMemory` (per-process dedicated VRAM), `NvmlGpuLimitController` (power/clock limits), `AfterburnerProfileController` (tuning profiles), `NvidiaGpuCatalog` (curated GTX/RTX architecture and reference specs), `GpuPowerSavingState`, and `HotspotHistoryStore`
- `Helpers/Maintenance/` — `CleanupService` (allowlisted cache scan and explicit deletion)
- `Helpers/Skin/` — overlay skin rendering, palette extraction, blueprint defaults, and module templates
- `Helpers/Logging/` — `AppTrace`, the size-capped shared trace writer
- `Helpers/Converters/` — shared WPF value converters
- `Helpers/Common/` — `RelayCommand`, `DevInspector`

---

## Security & Privilege Separation

IconGrid uses a multi-process architecture:

1. **Elevated Worker (Admin):** interfaces with `LibreHardwareMonitorLib`, NVIDIA NVML, PawnIO, and MSI Afterburner for low-level telemetry and GPU control (temperatures, clocks, power limits, hotspot, undervolt/overclock profiles).
2. **Standard Non-Elevated UI:** the main launcher and shortcut management run as a standard user.

**Benefits:**
- Drag-and-drop from Windows Explorer works without UIPI blocking.
- Any game, browser, or application launched inherits standard user privileges — prevents untrusted applications from gaining elevated access.

---

## FPS capture and ETW access

- IconGrid captures FPS through a passive ETW-based pipeline — no injection, no DLL detours, no graphics API hooking.
- A separate native FPS worker (`Native/FpsAgent/src/main.cpp`) is launched via `Helpers/Hardware/NativeFpsAgentRunner.cs`.
- ETW providers: `Microsoft-Windows-DxgKrnl`, `Microsoft-Windows-DXGI`, `Microsoft-Windows-D3D9`.

### Current FPS pipeline

1. Game renders frames
2. Native FPS worker captures present events through ETW
3. Native FPS worker publishes live FPS via shared memory (hottest path) + `native-fps-state.json` (fallback/diagnostics)
4. The worker publishes a target PID **only once that target is confirmed by evidence** — until then it publishes `targetPid = 0`, so "in game" can never be claimed by a process that is not actually rendering
5. Elevated hardware agent reads native FPS state and owns target selection and retargeting
6. `FpsMeter` maintains direct `live` FPS + smoothed `trend` FPS for fallback
7. Launcher / gaming overlay prefers shared-memory live FPS path, overlay shows a single live FPS number

### Game detection policy — evidence, not a blocklist

IconGrid deliberately does **not** decide "is this a game?" from a list of program names. A name list always goes stale: a new shell element, utility or overlay appears that nobody added, and it then gets detected as a game. That is exactly how `TextInputHost`, `PowerToys.Peek.UI`, the Windows Command Palette (`Microsoft.CmdPal.UI`) and `explorer.exe` were each mis-detected in turn — and a mis-detected process becomes a *sticky* target that then blocks the real game from ever being picked up.

Instead, a process counts as a game only when there is real evidence:

| Signal | Weight | Notes |
|---|---|---|
| **DXGI / D3D9 present events** | Strong | Application-level presents. A game always emits these. |
| **Dedicated VRAM ≥ 300 MB** | Strong | Read per process from the Windows `GPU Process Memory` → `Dedicated Usage` counter. A shell/desktop process holds only a few tens of MB; a real game holds hundreds of MB to several GB. Independent of the ETW providers. |
| **DxgKrnl kernel presents** | **Never classifies** | The coarse kernel fallback may only supply an FPS *number* for an already-confirmed target. DWM-composited shell apps emit stray kernel presents while producing zero application presents — which is what created the false positives. |
| **`--trusted-launch`** | Trusted | Set only when IconGrid itself started the game. Such a session is trusted by identity, which keeps emulators and older titles working when they only expose the kernel path. |

Structural rules — deliberately *not* name lists, so they cannot go stale:

- **Windows system directories** (`SystemApps`, `system32`, `SysWOW64`) are never a game. No real game ships from inside them.
- **Windows shell window classes** (`Progman`, `WorkerW`, `Shell_TrayWnd`, `Shell_SecondaryTrayWnd`, `MultitaskingViewFrame`, `TaskListThumbnailWnd`, `XamlExplorerHostIslandWindow`) are never a game window — regardless of which process owns them. This is what keeps the desktop, taskbar and task view out.
- **Store / MSIX packages** (`Program Files\WindowsApps`) must show application-level presents to be trusted, because that folder also hosts shell companions.

Two supporting behaviours keep a wrong target from ever sticking:

- **Challenger override** — a confirmed target is normally held while it is alive (so alt-tabbing does not retarget), but if a *different* valid foreground game candidate stays stable for 20 seconds, the old target is released and the real game is acquired.
- **Orphan safety** — the elevated agent verifies its launcher's PID *and* start time, and exits when they are gone, so a leftover agent with a stale target cannot survive into the next session.

The result: `IsInGame` — and with it overlay transparency and overlay auto-show — follows only a confirmed game, and a stale or non-game target can no longer make the overlay appear at startup.

### Per-process VRAM readout

Because dedicated VRAM is both an evidence signal and a useful diagnostic, every `Snapshot:` line in `trace.log` reports it for the current target:

```
Snapshot: FPS=118 GPU=97,0% Source=PrimaryApi Vram=1842MB
```

A game shows hundreds of MB to several GB while it is focused, and collapses to a small figure (for example `Vram=73MB`) the moment it loses focus — because most games stop rendering when they are not in the foreground. That is expected behaviour, not a dropped target: the overlay intentionally holds the last known FPS instead of blanking.

### Important Windows requirement

FPS capture uses ETW, which Windows only allows for an elevated process or a member of `Performance Log Users` (Danish: `Brugere af ydelseslog`).

The installer runs the whole setup automatically and verifies it:

- It adds the installing Windows user to `Performance Log Users` (by SID `S-1-5-32-559`, so localized group names do not matter) as a fallback for non-elevated runs.
- It immediately runs an elevated ETW probe and reports the result in the setup wizard. IconGrid starts its FPS agent with administrator rights, so when the probe succeeds **FPS works right away — no sign-out or reboot is required**.
- Only if that probe fails does the wizard tell you to sign out/in once (a Windows group change reaches the user token only at sign-in).
- Uninstalling removes the user from `Performance Log Users` again, so a later install starts from a clean state. Uninstall from **Settings → Apps** as usual: the uninstaller is built with the same admin manifest as the installer, so Windows shows the normal UAC prompt, which is what allows the cleanup. If it is declined, the uninstall still completes and the next install re-configures the group.

Portable-ZIP users get the same treatment automatically: IconGrid runs a one-time FPS setup check and, if access is missing, launches the elevated fix itself (once). The result is always visible on **Settings → Gaming overlay → FPS setup status**, which shows a real ETW probe rather than a guess. The **Run FPS setup fix (Admin)** button remains available for manual repair.

### Currently tested games (2026-11-25)

| Game | FPS source | Status | Notes |
|------|-----------|--------|-------|
| **Path of Exile 1** | PrimaryApi (DXGI) | ✅ Perfect | Gold standard — holds target stably across all window switches. Overlay appears almost instantly. Retested 2026-11-25 |
| **Path of Exile 2** | PrimaryApi (DXGI) | ✅ Perfect | Real FPS fluctuates when unfocused — ETW shows correct render rate. Retested 2026-11-25 |
| **Call of Duty (cod22-cod.exe)** | PrimaryApi (DXGI) | ✅ Perfect | Intro >200 FPS, menu ~100 FPS. Dedicated VRAM rises to ~5.4 GB while playing and drops to ~70 MB when unfocused. Retested 2026-11-25 |
| **Tom Clancy's The Division 2** | PrimaryApi (DXGI) | ✅ Perfect | Render stops completely at de-focus (Nvidia confirms 0 FPS). Last known FPS shown via sticky-hold. Retested 2026-11-25 |
| **Stumble Guys** | PrimaryApi (DXGI) | ✅ Perfect | Retested 2026-11-25 |
| **RHYTHM SPROUT Demo** | PrimaryApi (DXGI) | ✅ Perfect | Retested 2026-11-25 |
| **Yuzu (emulator)** | DxgKrnlFallback | ⚠️ Overcount | Emulator normalization clamped to ~60 FPS. Works via `--trusted-launch` when started from IconGrid |
| **Fireworks Mania** | PrimaryApi (DXGI) | ✅ Perfect | Direct .exe launch, fast lock. Retested 2026-11-25 |

**Verified false positives eliminated (2026-09-13):** `explorer.exe` (desktop/taskbar), Windows Command Palette (`Microsoft.CmdPal.UI`), PowerToys `Peek.UI`, `TextInputHost`, Task Manager, and browsers/editors all stay out of detection without being named in any list. `trace.log` shows the structural rejection instead, for example:

```
Rejecting foreground PID because the window is a Windows shell window. Name=explorer Class=Progman
Skipping foreground PID 18284 (brave) — module scan confirmed no graphics API DLLs.
```

A note on FPS drops: when a game loses foreground focus — opening the Start menu, another window, or the overlay — its FPS legitimately drops, because most games throttle or pause rendering when unfocused. With **Fullscreen Windowed** the game is always DWM-composited, so there is no display-mode transition involved; the drop is the game's own background behaviour plus the extra compositor work. The pipeline holds the last known FPS rather than blanking, and does not retarget.

---

## Hardware monitor startup

- Windows startup launches the launcher UI silently through Task Scheduler (`--startup-launch` at logon).
- Hardware monitor runs as a separate elevated scheduled task `IconGrid Monitor` with `--monitor-agent`.
- FPS worker is separate from the desktop-facing UI, launched through the monitor-side flow.
- The launcher always opens directly in its full UI on Windows sign-in.

---

## Local data folder

IconGrid stores user data in `%APPDATA%\IconGrid`:

| File | Content |
|------|---------|
| `config.json` | All settings: launcher config, window positions, layout data, language, theme, hide modes, gaming overlay settings, GPU tuning/power-saving settings, and hotspot alarm settings |
| `items.json` | Launcher shortcuts grouped by category/tab (machine-specific) |
| `monitor-state.json` | Slow fallback/heartbeat copy of the live hardware monitor state (CPU/GPU readings, hotspot history, rolling hotspot trend). The live values are published through the `Local\IconGrid.MonitorState.Live` shared-memory buffer and this file is rewritten only every ~10 s |
| `hotspot-history.json` | Persistent top-five hotspot readings used by the Hardware page |
| `fps-state.json` | Compatibility/fallback FPS state |
| `native-fps-state.json` | Raw native FPS worker state (diagnostics, incl. `gameConfirmed` / `trustedLaunch`) |
| `external-games.json` | Games detected as started outside IconGrid (auto-registered so they can get their own resolution) |
| `gpu-undervolt-request.json` | Internal one-shot request from the UI to the elevated hardware agent when applying a generated curve |
| `afterburner-profile-backup-*.cfg` | Automatic backups of the MSI Afterburner profile file before IconGrid modifies it |
| `trace.log` | App trace output (startup + runtime diagnostics). **Off by default** — written only while `trace-logging.enabled` exists (the switch on the About page). Size-capped at 10 MB — the oldest half is trimmed automatically, and it can be cleared from the **Debug / Test** section on the **About** settings page |
| `error.log` | Fatal error log |
| `IconPack\` | Optional cached icon pack assets |

---

## Developer notes

- Targets Windows, organized around small WPF shells + modular controls/state helpers.
- `ARCHITECTURE_RULES.md` defines file size and method count guardrails to keep `MainWindow` and `MainViewModel` from growing into feature dumps.
- All code comments and commit messages should be in English (see `ARCHITECTURE_RULES.md` "Code Comments Language").
- Local workflow/planning notes are kept in `.local-state/` (gitignored) — not part of the GitHub-facing docs.

### MCP notes server

- The `icongrid-notes` MCP server lives in `tools/mcp-notes-server/` — versioned with git, single source of truth.
- Fresh-clone setup: `cd Tools/mcp-notes-server/ && npm install`, then register in Cline's MCP config.
- See `AGENT.md` ("Session memory") for full details.

---

## Versioning

IconGrid uses Semantic Versioning with beta builds during active refactor and feature work. See `VERSIONING.md` for the release flow.

Current version: `0.7.0-beta.7`

Latest beta: [v0.7.0-beta.7](https://github.com/Maxithx/IconGrid/releases/tag/v0.7.0-beta.7)

---

## License

Copyright (c) 2026 Maxithx. All rights reserved.

Required Notice: Copyright (c) 2026 Maxithx (https://github.com/Maxithx/IconGrid)

IconGrid is **source-available, not open source**. It is licensed under the
[PolyForm Noncommercial License 1.0.0](LICENSE): you may **use, modify and share** it freely
for any **noncommercial** purpose — personal use, hobby projects, study, charitable and
educational use, public research, or government institutions — as long as you pass on the
license terms and the Required Notice line above. **Selling it, or any commercial use, is
not permitted** — that requires a separate license from the author.

Third-party components bundled with or referenced by IconGrid (including
LibreHardwareMonitorLib, HidSharp, Newtonsoft.Json, and Intel PresentMon) remain under
their own licenses — see [`THIRD-PARTY-NOTICES.md`](THIRD-PARTY-NOTICES.md) for the full list.