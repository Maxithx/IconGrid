# IconGrid — Short-term Memory

> **Rewritten 2026-12-11.** Full history lives in `git log` and `.local-state/archive/CHAT_STATE-2026-12-05-full.md`.
> **Rule: rewrite this file every session — never append. Budget ≤120 lines. Numbers must come from the CLI.**

## Current date
2026-12-14

## Skift til stationær PC
- Stationær-repo = `E:\IconGrid-GitHub` (laptop = `C:\THX-Projekter\IconGrid-GitHub`, samme origin).
- **Første skridt på stationæren:** `cd E:\IconGrid-GitHub; git pull --ff-only` → henter `21c65f1`, `94fef9e`, `23f8f06`. Derefter build → `cmd /c E:\IconGrid-GitHub\deploy-test.cmd` → `node tools\mcp-notes-server\src\cli.mjs`.
- Kun på laptoppen (følger ikke med): `.local-state/` og `tools/ec-probe/` (bør slettes). Åbent: version `0.7.0-beta.8`, test af "Export diagnostics" + vennens MSI/Intel-ZIP.

## Current status — disk-skrivninger skåret ned (~8×)
Målt FØR: `monitor-state.json` = 32.187 B/s (≈2,7 GB/døgn) + ukontrolleret `trace.log` (4 skrivestier omgik disabled/10 MB-loft).
Målt EFTER: **~3,8 KB/s** for begge processer, `trace.log` = 0 B vækst, `monitor-state.json` kun hvert 10. s.

- ✅ **Trace-logging er nu opt-in (fra som standard)** — `Helpers/Logging/AppTrace.cs` kræver
  `%APPDATA%\IconGrid\trace-logging.enabled`; den gamle `trace-logging.disabled` respekteres stadig
  og skrives når brugeren slår fra. `SetEnabled` opretter/sletter begge markører.
- ✅ **Alle 4 direkte `File.AppendAllText`-skrivere er rutet gennem `AppTrace.Write`**
  (`LauncherWindowModeController` PeekZone/SlideAnim/SlidePeek/SlideVisible,
  `GamingOverlayWindow.LogTrace`, `LauncherItemLaunchManager.WriteTrace`), så disable-markøren og
  10 MB-trimningen virker overalt. `[PeekZone]` logges nu kun ved tilstands-skift + 5 s heartbeat;
  overlayets `LocationChanged` maks. 1×/s.
- ✅ **Monitor-state går over shared memory** — ny `Helpers/Hardware/MonitorStateChannel.cs`
  (`Local\IconGrid.MonitorState.Live`, sequence-lock, 256 KB payload). Agenten publicerer 1 Hz i RAM
  og skriver filen kun hvert **10. s** (`SnapshotFileWriteInterval`) som watchdog-heartbeat +
  fallback for ældre builds. Læsere: `SystemMonitor.ReadHardwareSnapshot` (nu 1 linje →
  `MonitorStateChannel.TryReadSnapshot`), `HardwareHotspotSection.RefreshFromState`,
  `GpuTuningHostBase.RefreshHotspot`. `HardwareSnapshotMaxAge` 10 → 15 s (skal være > fil-intervallet).
  Verificeret live: MMF `magic=0x49474D53`, payload `captured/cpuTemp/gpuTemp/disks/trend` korrekt;
  `monitor-state.json` mtime hoppede kun ~2 gange pr. 20 s.
- ✅ **`config.json` coalesces + dedupes** — `SaveSettingsToConfig` skriver maks. 1×/500 ms med en
  afsluttende skrivning (`FlushPendingSettingsSave` kaldes i `MainWindow.Window_Closing`), og
  `ConfigManager.SaveConfig` springer over når JSON er identisk med det der ligger på disken
  (verificeret mod filen, så en anden IconGrid-proces' ændring ikke overskrives). Før: 102 settere
  skrev 25 KB + temp + `File.Replace` pr. slider-tick.
- ✅ **`disk-write-totals.json` er afskaffet** — `DiskWriteTotalsTracker` bruger nu **Windows' egen
  kumulative `GetProcessIoCounters`** (samme tal som Task Manager viser) + session-delta i RAM.
  Ingen persistering; den gamle fil er slettet fra `%APPDATA%`. Noten på Ressourcer-siden er
  opdateret (en+da) til at sige at tallene læses live fra Windows.
- ✅ Dokumentation: `README.md` + `PROJECT_STRUCTURE.md` opdateret (Resources, runtime-data, `trace.log`
  off by default, `MonitorStateChannel`).
- ✅ Verifikation: build 0/0 efter hvert skridt, `node tools\mcp-notes-server\src\cli.mjs` = **PASS**,
  deployeret til `C:\IconGrid` (SHA256 `DA809E30…`, build = deploy). Ressource-siden er
  render-verificeret i `.local-state\help-smoke` (`resources`-mode): grupperet/per-PID, knob-switch,
  label-farve i **begge** temaer (#94A3B8 mørk / #3F3F46 lys) og per-drev-skrivning (78 MB/s) → PASS.
- ✅ **"Processer med diskaktivitet" grupperes nu pr. program** — Chromium/svchost/Code kører
  mange processer (målt her: 31× brave.exe, 88× svchost, 14× Code), så tabellen viste samme navn
  10+ gange. Rækkerne er nøglet på **programnavn** med summeret læse/skrive og "N processer" i
  PID-kolonnen (header = "PID / antal"); en **knob-switch** (`ToggleSwitchStyle`, som Startside/
  Hardware) i panel-hovedet slår tilbage til per-PID-visning. Labelen binder til temaets
  `SettingsSubtextForeground` (rettet: den viste sort tekst på mørkt tema — nu #94A3B8 i mørkt,
  #3F3F46 i lyst, verificeret i smoke-harnesset). Valget gemmes ikke (ingen config-skrivning).
  3 nye lokaliseringsnøgler → **636 en / 636 da**.

## Målinger (2026-12-11)
- `monitor-state.json` gik fra 32.187 B @ 1 Hz (≈2,7 GB/døgn) til hvert 10. s · IconGrid idle I/O **~3,8 KB/s** · `trace.log` 0 B vækst

## Brave/SSD-analyse (2026-12-11) — kort
- "Skrivning/I alt" er **process-I/O** (filer+pipes+netværk), ikke SSD-skrivning: Brave 58,5 MB "write" mens C: kun skrev 12,6 MB (video-stream).
- Drev-tabellen brugte en WMI-klasse der altid gav 0 → nu raw+delta (`PercentDiskTime`, `CurrentDiskQueueLength`), verificeret 78 MB/s.
- Pane-divider altid synlig/trækbar (også foldet) · Ressourcer-ikon fra `figma-icons/Resources.png` · tooltips + "Nulstil historik" pr. program.

## Indbygget opdatering (fase 1+2 — 2026-12-11)
- `Helpers/Updates/`: `SemVer` (prerelease-regler) + `UpdateService` (GitHub Releases, dagligt tjek med ETag,
  beta-kanal, zip-asset + SHA256 fra asset-`digest`, staging i `%APPDATA%\IconGrid\updates`, `update-state.json`).
- About-siden: status, "Tjek for opdateringer", "Hent og opdater" (blokeres hvis gaming overlay kører),
  "Spring denne version over", release notes, auto-check-switch → 651/651 nøgler.
- `installer/IconGridUpdate.ps1` (shippes som `Tools\IconGridUpdate.ps1`, kører elevated): stop-event + vent
  på processer, backup til `<install>.old`, kopiér, behold `icongrid-fps-setup.ps1`/uninstaller, genstart,
  rollback ved fejl, log i `%APPDATA%\IconGrid\update.log`. Verificeret end-to-end 2026-12-11.
- Test: `tools\make-test-update.ps1` laver `%APPDATA%\IconGrid\update-test\latest.json` + zip; About →
  Diagnostics → "Simulate update (test feed)". Næste: UAC-fri via scheduled task, delta (`files.json`), signing.

## Architecture status (maskin-verificeret — kør selv `node tools\mcp-notes-server\src\cli.mjs`)
- 219 `.cs`-filer scannet · **0 violations** · 3 dokumenterede tolerancer (review 2026-12-31):
  `MainViewModel.cs` 2170/2170 · `SkinStudioPage.xaml.cs` 1364/1364 · `SystemMonitor.cs` **1321/1328**
- Version `0.7.0-beta.7` konsistent (AssemblyInfo.cs + README.md) — **ingen version bump** denne session
- Lokalisering **653 en / 653 da** · ingen staged secrets · 6 pre-existing XAML-danske linjer (warning)

## Working tree
- **Committet + pushet (2026-12-14, slut):** `21c65f1` (hybrid-GPU/Armoury Crate/meter-fix), `94fef9e` (About-frysning async)
  + denne commit (blæser-RPM via ATKACPI × 100, "Export diagnostics"-knap). `main` = `origin/main`, træet **rent**; version `0.7.0-beta.7`.

## Laptop-sync + hybrid-GPU (2026-12-14) — se `.local-state/sessions/2026-12-14.md`
- Laptop-klonen hentet `6e7432c` → `fe6a427`; 3 laptop-fixes bevaret (committet i `21c65f1`): `deploy-test.cmd` `%~dp0`, Release-native-agent, `PositionFullWindow`-clamp.
- ✅ **Hybrid-GPU-fix**: `SelectPrimaryGpu()` (NVIDIA → dedikeret VRAM → ikke-integreret) bruges nu af ALLE GPU-felter.
  Overlay/Hardware viste APU'ens 200 MHz; nu 1005 MHz, spænding 0,6313 V, effekt 21 W. Stationæren uændret (ét GPU-node).
- ✅ **Begge GPU'er** på Hardware-siden (`GpuSnapshot` + `SystemMonitor.GpuDevices`, 653/653 lok).
  Tema-fix: nye `HardwareGpuDevice*`-styles binder Foreground via Window (de gamle fejlede i DataTemplate → sort tekst).
  Tomme metrics skjules nu (`TextToVisibilityConverter`); APU viser delt VRAM (`D3D Shared Memory`).
- ✅ **Blæser-RPM LØST**: ASUS ATKACPI `DSTS 0x00110013/14` er **RPM/100** (24 → 2400 RPM, verificeret mod Armoury Crate) →
  `AsusAtkFanReader` (read-only user-mode, ingen EC) som fallback i collectoren; GPU-listen viser også RPM. EC-forsøg via PawnIO lukkede maskinen ned → droppet.
- ✅ **Armoury Crate-detektion** på Hardware → Motherboard (kun ASUS-boards): status Installeret/Ikke installeret
  + version + knap til ASUS-siden. `Helpers/Hardware/ArmouryCrateDetector.cs` (uninstall-nøgler, service, mappe). 657/657 lok.
- Build 0/0 · deploy `C:\IconGrid` (DLL 2.430.976, 20:18:25) · `cli.mjs` = **PASS** (223 filer, 657/657 lok). ✅ "Export diagnostics" (renset ZIP: summary/sensors/snapshot/trace-tail) i About → Debug/Test.

## Afventer bruger-test (kør fra `C:\IconGrid`)
1. **Monitor-rækken** (live CPU/GPU-temp via shared memory, også efter watchdog-genstart) og
   **Hardware-siden** (hotspot-graf/historik + SMART-disklisten) skal vise data som før.
3. **Ressourcer → Disk**: totaler fra Windows, **Nulstil historik** (kun sessionen), "Gruppér pr. program",
   drev-tabellens rigtige tal (C: skriver når noget skriver). ✅ Dividere + træk mens foldet = bekræftet.
4. **Debug/Test (About)**: trace til → `trace.log` vokser, fra → den står stille. Slider-træk i settings
   må ikke skrive `config.json` pr. tick, men slutværdien skal være gemt efter app-luk.
5. **Opdatering (test-feed)**: About → Diagnostics → "Simulate update (test feed)" → About viser
   `0.7.0-beta.99` → "Hent og opdater" → UAC → app genstarter → `update-test-marker.txt` i install-mappen.

## Gode næste skridt (hvis mere skal skæres)
1. **`fps-state.json` 10 Hz under spil** (≈1,7 KB/s + 600 renames/min): læs FPS fra native-agentens
   shared memory (`NativeFpsSharedMemory.TryRead`) i `SystemMonitor` og skriv filen kun som fallback.
2. **Heartbeat uden indhold**: watchdogen kan læse `CapturedTicks` fra `MonitorStateChannel` i stedet for fil-mtime → færre `monitor-state.json`-skrivninger.
3. `items.json` (890 KB) + `gpu-power-saving-state.json`: kompakt JSON/coalesce; fjern `SystemMonitor`-tolerancen (1321/1328).

## Memory layout (gældende)
- `CHAT_STATE.md` = NU (≤120 linjer, overskrives) · `.local-state/topics/<emne>.md` = varig viden · `.local-state/sessions/YYYY-MM-DD.md` = journal (append-only, ≤300 linjer)
- `.local-state/archive/` = komprimeret historik · `.local-state/index.md` = genereret indeks · ingen `next-session-*.md` (åbent arbejde i `TODO.md`/her)

