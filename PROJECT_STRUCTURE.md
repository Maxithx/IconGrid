# IconGrid — Project Structure

Complete folder/file reference for the repository. Verified against the actual working tree
(`E:\IconGrid-GitHub`) on **2026-09-15**. Build output (`bin/`, `obj/`) and ignored local folders
are intentionally left out — see [Ignored / local-only paths](#ignored--local-only-paths).

> Related docs: `README.md` (feature overview), `ARCHITECTURE_RULES.md` (where new code belongs),
> `AGENT.md` (agent workflow), `CHAT_STATE.md` (session memory), `VERSIONING.md` (release flow).

## Legend

| Marker | Meaning |
|---|---|
| `# …` | Short description of the file/folder |
| `gitignored` | Exists on disk but is not tracked by git (see `.gitignore`) |
| `generated` | Produced by build/publish — never edit by hand |

---

## Repository root

```
E:\IconGrid-GitHub\
├── .clinerules                        # Agent runtime rules (shell + WPF/MVVM guardrails)
├── .editorconfig                      # Editor/formatting conventions
├── .gitattributes                     # Line-ending normalization
├── .gitignore                         # Ignore rules (build output, secrets, local state)
├── .vscode\
│   └── tasks.json                     # VS Code build/deploy tasks (launch/settings.json gitignored)
├── .local-state\                      # Local agent notes + technical references  (gitignored)
├── .dotnet\                           # Local .NET toolchain state (sentinel files are tracked in git)
├── .nuget\                            # NuGet cache                                              (gitignored)
│
├── AGENT.md                           # Entry point for any agent working in the repo
├── ARCHITECTURE_RULES.md              # Modularity guardrails, refactor workflow, security checklist
├── CHAT_STATE.md                      # Tracked short-term memory (current state + next steps)
├── PROJECT_STRUCTURE.md               # This file
├── README.md                          # Feature documentation and user-facing overview
├── TODO.md                            # Open work items
├── VERSIONING.md                      # Semantic versioning / release flow
│
├── App.xaml, App.xaml.cs              # Application entry, startup branching, single-instance guard
├── app.manifest                       # Windows manifest (DPI awareness PerMonitorV2, elevation info)
├── AssemblyInfo.cs                    # Assembly metadata — canonical SemVer lives here
├── IconGrid.csproj, IconGrid.sln      # WPF app project (net10.0-windows10.0.22621.0) + solution
├── IconGrid.msix                      # Packaged MSIX artifact (repo root copy)
├── IconGrid-workspace.code-workspace  # VS Code multi-root workspace file
├── nuget.config                       # NuGet source configuration
├── deploy-test.cmd                    # Deploy build output to C:\icongrid and start it
├── check.cmd                          # Project checks (wrapper for tools\mcp-notes-server\src\cli.mjs)
├── generated-icon.png                 # Icon source asset used for generated shortcuts
└── kommandoer.txt                     # Local command scratchpad                          (gitignored)
```

**NuGet packages** (`IconGrid.csproj`): `LibreHardwareMonitorLib`, `Newtonsoft.Json`,
`System.Management`, `System.ServiceProcess.ServiceController`.

**Content copied to the output/publish folder** (`IconGrid.csproj`): `Assets\WindowsShortcuts\**`,
selected `figma-icons\*.png`, and the native FPS worker
`Native\FpsAgent\bin\$(Configuration)\IconGridFpsAgent.exe`
(→ `Tools\FpsAgent\IconGridFpsAgent.exe`).

**Embedded WPF resources** (`IconGrid.csproj`, compiled into `IconGrid.dll`): `Assets\dlb-icon.ico`
and `Assets\Hw-logo\**`. The vendor logos must not be copied next to the EXE; they are read via
`pack://application` and preloaded by `HardwareVendorLogoCache`.

---

## Source folders at a glance

```
├── Assets\            # Icons, logos and bundled shortcuts (copied to output)
├── certificate\       # Signing certificates                                        (gitignored)
├── Controls\          # Reusable WPF user controls (launcher + shared)
├── figma-icons\       # Design-exported PNG/Figma icon sources
├── Helpers\           # Services, agents, converters, logging (no UI)
├── IconGrid.Package\  # MSIX packaging project (wapproj, manifest, images, AppPackages)
├── Models\            # Data contracts, config model, enums
├── Native\            # C++ ETW/FPS worker (FpsAgent)
├── publish\           # dotnet publish / MSIX output                                (gitignored)
├── tools\             # Standalone helper projects (MCP notes server)
├── ViewModels\        # MVVM view models and state objects
├── Views\             # WPF windows, settings shell and settings pages
└── _backups\          # Manual backups                                              (gitignored)
```

---

## Assets\

```
Assets\
├── dlb-icon.ico                                  # Application icon (also <ApplicationIcon> + <Resource>)
├── git-img\                                      # Screenshots embedded in README.md
│   ├── IconGrid-collapsed.png, IconGrid.png, Settings.png
├── Hw-logo\                                      # Hardware vendor logos (embedded WPF resources in IconGrid.dll)
│   ├── AMDlogo-darktheme.png, AMDlogo-lighttheme.png
│   ├── Asuslogo-dark-theme.png, Asuslogo-light-theme.png
│   ├── Intel-logo.png, Nvidia-GTX-logo.png, Nvidia-RTX-logo.png
├── LinuxShortcuts\                               # Bundled Linux shortcut (.lnk)
└── WindowsShortcuts\                             # Bundled Windows shortcuts shipped with the app (.lnk)
```
`WindowsShortcuts\` is copied to the output/publish directory. `Hw-logo\` is embedded as WPF
resources in `IconGrid.dll` and is therefore not deployed as loose files.

## Controls\

```
Controls\
├── Common\        # Shared, feature-agnostic UI
│   ├── LauncherLogo.xaml (.cs)        # App logo/wordmark block
│   └── SliderRow.xaml (.cs)           # Label + slider + value row used by settings pages
├── Launcher\      # Launcher shell composition controls
    ├── LauncherGrid.xaml (.cs)         # Shortcut grid/carousel host (drag & drop)
    ├── LauncherLogoArea.xaml (.cs)     # Logo area + collapsed/peek affordances
    ├── LauncherMonitorRow.xaml (.cs)   # Live telemetry strip (ping/net/download/upload/CPU/GPU)
    ├── LauncherTabsBar.xaml (.cs)      # Category pills (+ add/rename/remove/reorder)
    ├── LauncherTopBar.xaml (.cs)       # Title bar, settings entry, window-button host
    └── LauncherWindowButtons.xaml (.cs)# Minimize/maximize/close buttons
```

## Helpers\ (no UI — services, agents, converters)

```
Helpers\
├── Common\
│   ├── AppVersion.cs                 # Version helpers (reads AssemblyInfo)
│   ├── DevInspector.cs               # Attached property feeding the dev overlay metadata
│   ├── RelayCommand.cs               # ICommand implementation used across view models
│   └── UpdateVisitor.cs              # Visual-tree visitor helper
├── Converters\                       # WPF IValueConverter implementations (one type per file)
│   ├── BooleanToAngleConverter.cs        InverseBoolConverter.cs
│   ├── BoolToBrushConverter.cs           InverseBoolToVisibilityConverter.cs
│   ├── BoolToVisibilityConverter.cs      LayoutSlotLabelConverter.cs
│   ├── DiskHealthToBrushConverter.cs     DiskStateLocalizationConverter.cs
│   ├── DoubleToLeftMarginConverter.cs    LayoutSlotMatchConverter.cs
│   ├── PercentToHeightConverter.cs       PingSeverityToBrushConverter.cs
│   ├── ScrollButtonsVisibilityConverter.cs  SelectedTabMatchConverter.cs
│   ├── SidebarWidthConverter.cs          StringEqualsToVisibilityConverter.cs
│   ├── TabNameLocalizationConverter.cs   TemplateContentWidthConverter.cs
│   └── ZeroToAutoWidthConverter.cs
└── Hardware\                         # Telemetry, ETW/FPS pipeline, elevation
    ├── ElevatedEtwProbeRunner.cs         # Runs the ETW probe elevated
    ├── EtwAccessRequirements.cs          # ETW/privilege requirement checks
    ├── FpsSetupService.cs                 # FPS/ETW setup check (live probe) + one-time auto-fix
    ├── EtwProbeRunner.cs, FpsEtwProbeAgent.cs   # Diagnostic ETW probe (probe agent mode)
    ├── FpsMeter.cs, FpsNormalizer.cs     # FPS measurement + smoothing
    ├── GameProcessClassifier.cs          # Single "is this a game?" evidence policy
    ├── GpuProcessMemory.cs               # Per-process dedicated VRAM readout
    ├── HardwareInfoProvider.cs, HardwareMonitorSnapshot.cs
    ├── HardwareOverviewCache.cs          # Shared startup-loaded hardware overview
    ├── HardwareVendorLogoCache.cs        # Frozen embedded vendor logos (preloaded)
    ├── HardwareMonitorAgent.cs           # Elevated worker (--monitor-agent)
    ├── MonitorStateChannel.cs            # Live snapshot via shared memory (no disk writes)
    ├── HardwareMonitorTaskManager.cs     # Scheduled task lifecycle ("IconGrid Monitor")
    ├── HardwareSnapshotCollector.cs
    ├── NativeFpsAgentRunner.cs, NativeFpsAgentState.cs, NativeFpsSharedMemory.cs
    ├── SmBiosMemoryParser.cs
    └── Storage\                          # Disk inventory, SMART, ATA power state
        ├── PhysicalDiskStatus.cs, SmartAttributeStatus.cs
        ├── DiskInventoryReader.cs        # WMI identity/health/media type (no wake)
        ├── StorageSmartReader.cs         # LibreHardwareMonitor SMART (slow cadence)
        ├── AtaDriveReader.cs             # ATA CHECK POWER MODE + IDENTIFY word 217
        ├── DiskActivityReader.cs         # Live I/O via Win32_PerfFormattedData
        └── DiskStatusCollector.cs        # Cadence orchestration + SMART cache
├── Monitoring\                       # Resources page data sources (read-only, no elevation)
│   ├── ProcessDiskActivityReader.cs  # Per-process disk B/sec (Win32_PerfFormattedData_PerfProc_Process)
│   ├── LogicalDiskActivityReader.cs  # Per-volume queue/throughput (…PerfDisk_LogicalDisk)
│   ├── TcpConnectionReader.cs        # Active TCP connections + owning PID (GetExtendedTcpTable)
│   ├── ProcessIoReader.cs            # Cumulative per-process write bytes (GetProcessIoCounters)
│   ├── DiskWriteTotalsTracker.cs     # Per-program writes from Windows' cumulative I/O counter (memory only)
│   └── ProcessLookup.cs              # PID → name/path cache
├── Launcher\                         # Launcher runtime behaviour (window/state/telemetry)
│   ├── DevOverlayController.cs           LayoutMenuController.cs
│   ├── DisplayResolutionService.cs       MonitorPollingController.cs
│   ├── DynamicIconHelper.cs              PawnIoWarningController.cs
│   ├── EmbeddedIconLibrary.cs            ShellIconLabel.cs, ShellIconTextBlock.cs
│   ├── ExternalGameRegistry.cs           ShortcutHelper.cs
│   ├── IconHelper.cs                     SystemMonitor.cs
│   ├── IconResourceUpdater.cs            TrayIconController.cs
│   ├── IconResourceUpdater.cs            WindowLayoutEngine.cs
│   ├── LauncherDragDropHelper.cs         WindowLayoutSnapshotService.cs
│   ├── LauncherShortcutActions.cs        WindowTrackingService.cs
│   └── LauncherWindowInterop.cs, LauncherWindowModeController.cs
├── Logging\
│   └── AppTrace.cs                   # Size-capped shared trace writer (trace.log)
├── Settings\                         # Config, localization, startup, theming
│   ├── ConfigManager.cs                  # config.json read/write
│   ├── LocalizationHelper.cs             # da/en string dictionaries (single source of UI text)
│   ├── PawnIoHelper.cs                   # PawnIO driver helper (hardware sensor access)
│   ├── StartupTaskManager.cs             # Windows startup / scheduled task registration
│   └── ThemeHelper.cs                    # Light/dark theme resolution
└── Skin\                             # Gaming overlay skin engine (no UI)
    ├── SkinPaletteAnalyzer.cs            # Derives a palette from user-supplied game images (local, no AI)
    └── SkinPatternFactory.cs             # Procedural camo/hex/scanline/meter brushes (DrawingBrush, no assets)
```

## Models\ (data contracts and enums)

```
Models\
├── ConfigModel.cs                    # Persisted settings contract (config.json shape)
├── CustomLayoutSlot.cs               # Custom layout slot definition
├── GameAutoBehaviorMode.cs           # Overlay/launcher auto behaviour when a game runs
├── GamingOverlayPositionPreset.cs    # Top/Bottom × Left/Center/Right + Custom presets
├── GamingOverlaySkin.cs              # Gaming overlay skin tokens (colours, fonts, chips, patterns, chamfer)
├── LauncherHideMode.cs               # AlwaysVisible / ManualHide / AutoHide
├── LauncherItem.cs                   # Shortcut: DisplayName, Path, Category, GameResolution, icon
├── MonitorLayoutDefaultsSnapshot.cs  # "My default" snapshot for the monitor row layout page
├── StartupLaunchMode.cs              # Startup behavior (Run key vs Task Scheduler)
└── WindowTrackingRecord.cs           # Tracked external window (layout restore)
```

## Native\ (C++ ETW/FPS worker)

```
Native\FpsAgent\
├── FpsAgent.vcxproj      # MSBuild project (toolset v145, x64) — built separately from the WPF app
├── README.md             # Build notes for the native worker
├── src\main.cpp          # ETW/PresentMon-style FPS capture, target lock, shared-memory output
├── bin\Debug|Release\    # Build output (IconGridFpsAgent.exe)                (gitignored)
└── obj\                  # Intermediate build files                           (gitignored)
```
The WPF app only consumes the produced binary (`Native\FpsAgent\bin\<Config>\IconGridFpsAgent.exe`
→ `Tools\FpsAgent\IconGridFpsAgent.exe`). Build it with the MSBuild command in
`.local-state/regex-commands-cheatsheet.md` §9.

## ViewModels\ (MVVM)

```
ViewModels\
├── MainViewModel.cs                  # Root composition view model (partial class)
├── MainViewModel.Items.cs            # Shortcut items/tabs/categories
├── MainViewModel.Layout.cs           # Launcher layout presets and measurements
├── MainViewModel.Localization.cs     # Localized string properties + OnPropertyChanged fan-out
├── MainViewModel.Overlay.cs          # Gaming overlay state bridging
├── MainViewModel.Settings.cs         # Settings apply/save/defaults plumbing
├── Launcher\                         # Launcher-focused state/managers (keep MainViewModel lean)
│   ├── LauncherItemIconManager.cs        # Icon resolution/change for shortcuts
│   ├── LauncherItemLaunchManager.cs      # Launch flow (args, admin, resolution switch)
│   ├── LauncherItemsManager.cs           # Items collection operations
│   ├── LauncherItemsPersistence.cs       # items.json read/write
│   ├── LauncherLayoutMeasurements.cs     # Grid/carousel metrics
│   ├── LauncherLayoutState.cs            # Layout/preset state
│   ├── LauncherLocalizationState.cs      # Localization lookup used by the view model
│   ├── LauncherOverlayState.cs           # Overlay-related observable state
│   ├── LauncherShortcutManager.cs        # Shortcut creation/import
│   ├── LauncherTabsState.cs              # Tabs/categories state + ordering
│   ├── LauncherThemeCoordinator.cs       # Theme switching coordination
│   ├── LauncherThemeState.cs             # Theme state (light/dark, brushes)
│   └── WindowStateStore.cs               # Saved window positions (launcher/settings/overlay)
└── Settings\                         # Config state + persistence
    ├── ResourceMonitorViewModel.cs     # Resources page: disk/network monitor rows, filters, 1.5s polling
    ├── MainViewModelConfigState.cs       # Config → observable state mapping (+ normalization)
    ├── MainViewModelSettingsPersistence.cs # Save mapping to config.json
    └── MainViewModelSettingsState.cs     # Editable settings state
```

## Views\ (windows, settings shell and settings pages)

```
Views\
├── AboutWindow.xaml (.cs)              # About dialog
├── GamingOverlayWindowCoordinator.cs   # Overlay window lifetime + placement coordination
├── StartsideStyles.xaml                # Shared styles: cards, toggles, sliders, scrollbars
├── TemplateGuidelines.xaml             # Settings-page style set (hero/card/section/body styles)
├── Launcher\
│   ├── MainWindow.xaml (.cs)           # Launcher shell (composition only — no feature UI)
│   ├── GamingOverlayWindow.xaml (.cs)  # Always-on-top in-game overlay window (shell only)
│   └── GamingOverlayBar.xaml (.cs)     # Overlay visuals (monitor row + popups), reused as
│                                       # read-only preview on the Gaming overlay page
└── Settings\
    ├── SettingsWindow.xaml (.cs)       # Settings shell: sidebar navigation + page host
    ├── SettingsWindowCoordinator.cs    # Reuse / placement / close of the settings window
    ├── Dialogs\
    │   └── PawnIoWarningWindow.xaml (.cs)   # PawnIO driver warning dialog
    └── Pages\                          # Settings pages (DataContext = MainViewModel)
        ├── StartsidePage.xaml (.cs)         # Startup, hide modes, UI scale, language
        ├── GenvejsIkonerPage.xaml (.cs)     # Grid/carousel icon settings
        ├── LayoutPage.xaml (.cs)            # Layout presets and saved layouts
        ├── HardwarePage.xaml (.cs)          # CPU/GPU/RAM/motherboard diagnostics
        ├── ResourceMonitorPage.xaml (.cs)   # Read-only disk + network activity (Resource Monitor style)
        ├── SkinStudioPage.xaml (.cs)        # Overlay skin editor (colours/fonts/radius + image palette)
        ├── MonitorRowLayoutSection.xaml (.cs) # Monitor row gaps/dividers, overlay height, ping target (embedded in Home)
        ├── GamingOverlayPage.xaml (.cs)     # Overlay scale, position, transparency, FPS setup
        ├── GameResolutionPage.xaml (.cs)    # Per-game display resolution switching
        ├── TestSection.xaml (.cs)           # Diagnostics: FPS/ETW status, trace-log cleanup (embedded in About)
        ├── HjaelpPage.xaml (.cs)            # Help / troubleshooting
        ├── AboutPage.xaml (.cs)             # Version info, credits, and the embedded Debug / Test section
        └── TemplatePage.xaml (.cs)          # Page template: HeroContent + CardsContent
```

Settings pages inherit `MainViewModel` as DataContext from `SettingsWindow`, and bind all
user-facing text to localized properties (see `AGENT.md` → "Localization design pattern (da/en)").

> History: `MonitorPingPage.xaml` (its own sidebar entry, "MP") was merged into
> `MonitorRowLayoutPage.xaml` on 2026-09-15 — the ping target is now a card on that page.

---

## Packaging, tooling and local folders

```
IconGrid.Package\                     # MSIX packaging project
├── IconGrid.Package.wapproj          # Windows Application Packaging project
├── Package.appxmanifest              # Capabilities, identity, tile definitions
├── IconGrid.Package.assets.cache     # Packaging cache
├── Images\                           # MSIX package logos/tiles (scale-200 variants)
│   ├── StoreLogo.png, SplashScreen.scale-200.png, LockScreenLogo.scale-200.png
│   ├── Square44x44Logo*.png, Square150x150Logo*.png, Wide310x150Logo.scale-200.png
└── AppPackages\                      # Generated test packages 1.0.0.0 – 1.0.0.3_x64_Test (generated)

figma-icons\                          # Design-exported icon sources
├── figma-logo-x4.png, figma-genvejs-ikon-x4.png, figma-Layout-ikon-x4.png
├── figma-About-ikon-x4.png, help-icon-x4.png, Resolution.png, collaps-ikon.png
└── *.fig                             # Original Figma files (genvejs, Layout, Startside-logo)

tools\                                # Standalone helper projects
├── git-hooks\                        # Versioned git hooks (enable: git config core.hooksPath tools/git-hooks)
│   └── pre-commit                    # Runs the project checks, blocks the commit on a violation
└── mcp-notes-server\                 # Local MCP server "icongrid-notes"
    ├── package.json, package-lock.json, .gitignore, TESTING.md
    ├── src\index.js                  # MCP plumbing + note tools + run_copy_benchmark
    ├── src\checks.mjs                # Project checks (architecture/version/localization/security/XAML)
    ├── src\cli.mjs                   # Same checks without MCP: `node tools\mcp-notes-server\src\cli.mjs`
    ├── test\e2e.mjs                  # End-to-end test
    └── node_modules\                 # (gitignored via nested .gitignore)

certificate\                          # Signing material — never commit
├── icongrid-dev.pfx                  # (gitignored)
└── vs-icongrid.pfx                   # (gitignored)

.local-state\                         # Gitignored agent memory (see AGENT.md "Memory layout")
├── index.md                          # GENERATED overview: title/status/last_verified/tags per note
├── topics\                           # New durable knowledge notes (front-matter + last_verified)
│   └── ui-design.md                  # Settings-page design contract (colours, typography, cards)
├── fps-etw.md, gaming-overlay.md, ui-launcher.md, fast-copy.md   # Legacy topic notes at root
├── nvml-gpu-limit-notes.md, nvapi-memory-temperature-notes.md, ICONGRID_REMOTE_PLAN.md
├── sessions\                         # Per-day journal (append-only, ≤300 lines each)
├── archive\                          # Compressed older sessions + one-off snapshots
├── regex-commands-cheatsheet.md      # Verified shell command patterns (read before commands)
├── session-history.md                # Legacy index for sessions/ (superseded by index.md)
├── overlay-frame-fix.md, floating-icon-removal.md   # One-off session findings (to fold into sessions/)
└── PresentMon-reference\             # Upstream PresentMon sources used as ETW reference

> Migration rule: root-level topic notes move to `topics/` **when they are next rewritten**
> (bump `last_verified` at the same time). No bulk move, so existing references keep working.

.vscode\
└── tasks.json                        # Build/deploy tasks (launch.json, settings.json are gitignored)

publish\                              # dotnet publish / MSIX output                     (gitignored)
_backups\                             # Manual file backups                              (gitignored)
```

---

## Where new code goes (see `ARCHITECTURE_RULES.md` for the full rules)

| You are adding… | Put it in |
|---|---|
| Persisted setting value | `Models/ConfigModel.cs` + the matching state class under `ViewModels/Settings/` |
| Feature state/logic (no UI) | `Helpers/<Feature>/` or a focused state class under `ViewModels/Launcher/` / `ViewModels/Settings/` |
| Settings editing UI | `Views/Settings/Pages/` (one page per sidebar entry) or a dedicated control |
| Reusable interactive UI | `Controls/Common/` or `Controls/Launcher/` |
| WPF value converter | `Helpers/Converters/` |
| New localized text | `Helpers/Settings/LocalizationHelper.cs` (**both** `en` and `da`) + a property + `OnPropertyChanged` in `ViewModels/MainViewModel.Localization.cs`, then bind it in XAML |
| Background worker / elevation | `Helpers/Hardware/` (or a separate process/project — never the launcher shell) |
| Shared styles | `Views/StartsideStyles.xaml`, `Views/TemplateGuidelines.xaml` |

Hard rules kept short: **no** new feature UI or feature state in `MainWindow.xaml(.cs)` or
`MainViewModel.cs`; comments and commit messages in **English**; never commit certificates/secrets.

## Build, run and deploy

| Task | Command |
|---|---|
| Build the WPF app | `dotnet build E:\IconGrid-GitHub\IconGrid.csproj --nologo -v m` |
| Deploy for testing | `cmd /c E:\IconGrid-GitHub\deploy-test.cmd` → copies to `C:\icongrid` and starts it |
| Verify a fresh deploy | `Get-FileHash "<build>\IconGrid.dll","C:\icongrid\IconGrid.dll" -Algorithm SHA256` (hashes must match) |
| Rebuild the native FPS worker | MSBuild on `Native\FpsAgent\FpsAgent.vcxproj` (see `.local-state/regex-commands-cheatsheet.md` §9) |
| MCP notes server | `cd tools\mcp-notes-server; npm install` |

Always read `.local-state/regex-commands-cheatsheet.md` before running shell commands — it lists the
verified good/bad patterns for this machine.

## Runtime data (not in the repo)

User data lives in `%APPDATA%\IconGrid`: `config.json`, `items.json`, `monitor-state.json`,
`fps-state.json`, `native-fps-state.json`, `external-games.json`, `trace.log`, `error.log` and `IconPack\`.

`monitor-state.json` is no longer the live channel: the elevated agent publishes the snapshot
into the `Local\IconGrid.MonitorState.Live` shared-memory buffer and only rewrites the file
every 10 s (watchdog heartbeat + fallback for an older launcher build). `trace.log` is created
only after the user enables diagnostics (`trace-logging.enabled` marker); it is off by default.

## Ignored / local-only paths

| Path | Why |
|---|---|
| `bin\`, `obj\`, `Native\**\bin\`, `Native\**\obj\` | Build output |
| `publish\`, `_backups\`, `logs\` | Generated / local backups |
| `.local-state\` | Local agent memory and technical references |
| `.vscode\launch.json`, `.vscode\settings.json` | Machine-specific editor config |
| `certificate\*.pfx`, `*.key`, `*.pem`, `.env*` | Secrets / signing material — never commit |
| `Tools\FpsAgent\` | Runtime copy of the native FPS binary (not present before a build) |
| `kommandoer.txt`, `trace.log`, `config.json`, `items.json` | Local scratch/log files |

## Keeping this file up to date

- Update it whenever folders/files are added, moved or deleted (e.g. a settings page change or a new
  `Helpers\` sub-folder) — it is meant to mirror the working tree, not an aspiration.
- Keep the descriptions short and factual: one line per file/folder.
- Cross-check with `README.md` ("Architecture" + "Settings pages") and `ARCHITECTURE_RULES.md`
  ("Feature Placement Rules") so the three documents never contradict each other.

