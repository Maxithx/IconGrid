# IconGrid — Short-term Memory

> **Rewritten 2026-12-09.** Full history lives in `git log` and `.local-state/archive/CHAT_STATE-2026-12-05-full.md`.
> **Rule: rewrite this file every session — never append. Budget ≤120 lines. Numbers must come from the CLI.**

## Current date
2026-12-09

## Current status
- ✅ **Hardware: GPU Usage-gauge + ens rækkefølge CPU/GPU** — GPU har nu en **Live Usage**-gauge (binder `SystemMonitor.GpuUsage`).
  Begge rækker følger nu **Temp → Usage → Clock → (Boost / Hukommelses-clock) → (VRAM) → Spænding → Effekt → Blæser → (Hotspot)**.
  GPU-farver rettet så de matcher metric: blæser = teal (`FanBrush`), hukommelses-clock = grøn (`ClockBrush`). Deployet 08:01 (DLL 2 339 840 B).
- ✅ **Ny side: Ressourcer (disk + netværk, Resource Monitor-stil)** — read-only live-overvågning.
  Per-proces disk læs/skriv (WMI `Win32_PerfFormattedData_PerfProc_Process`), per-drev kø/gennemstrømning
  (`Win32_PerfFormattedData_PerfDisk_LogicalDisk`) og aktive TCP-forbindelser + ejer-PID (`GetExtendedTcpTable`).
  Søgefilter pr. tabel (`ICollectionView`), live-sortering, 1,5 s polling kun mens siden er synlig. Nye filer under
  `Helpers/Monitoring/` + `ViewModels/Settings/ResourceMonitorViewModel.cs` + `Views/Settings/Pages/ResourceMonitorPage.xaml(.cs)`.
  Sidebar-punkt **`Ressourcer`** (Segoe MDL2-glyph E9D9) med **faner Disk / Netværk** i toppen + 32 lokaliseringsnøgler (626/626 en/da).
  Siden er nu et fuldhøjde-Grid med **trækbare dividere** (`GridSplitter`) mellem panelerne, og hvert panel kan **foldes
  sammen/ud** via en chevron i panel-hovedet (sammenklappet panel krymper til titlen og giver pladsen til det andet; pane-højderne
  styres i page code-behind). Fast panelhøjde + intern scroll, så sektionerne ikke hopper med antallet af processer (som resmon). Build 0/0, arkitektur PASS.
  Deployet 07:06 (DLL 2 320 896 B) — fold-knapperne fik en `_isReady`-guard, fordi `IsChecked="True"` udløser
  `Checked` under XAML-load og gav en `NullReferenceException` i `ApplyPaneState` (navngivne elementer endnu ikke wired).
  **Mangler:** per-proces netværks-*hastighed* (B/sek) kræver ETW Kernel-Network
  (næste fase) — TCP-listen viser forbindelser + fjernværter, ikke bytes.
- ✅ **"Skriver mest over tid" (Disk-fanen):** tredje sammenklappelige panel med pr. program **Skrevet i alt · Denne session · Sidst set**.
  Kumulativ `GetProcessIoCounters`-delta pr. PID akkumuleres pr. exe og **persisteres** i `%APPDATA%\IconGrid\disk-write-totals.json`
  (flush ~30 s + ved Stop), så totaler overlever genstart og inkluderer lukkede programmer. Noten er flyttet ind i indholdet, så alle
  foldede panel-hoveder er én linje = samme højde; **Nulstil historik** er nu en rigtig accent-knap nederst i sektionen. 632/632 en/da.
  Deployet 07:39 (DLL 2 338 304 B) — dividerne bruger Skin Studio-grebet; ny **"Spids"/"Peak" (max B/s)**-kolonne, og
  statuslabel rettet fra "disk-I/O" til **"I/O"** (tælleren er al proces-I/O, inkl. netværk/pipes). 
  Forbehold: måles kun mens IconGrid kører, og tal = al I/O (alle drev), ikke kun SSD. **Næste fase:** per-fil ETW (Kernel-File).
- ✅ **Live-tabellerne "hopper" ikke længere (resmon-adfærd):** stabil rækkefølge (ingen live-sortering pr. tick) og **10 s grace**,
  så en proces der bliver stille bliver stående med 0 B/s et stykke tid og først derefter fjernes. Gælder både Disk- og
  Netværk-fanens proces-tabeller. Desuden 8 px højre-luft på tabelindhold + headere, så scrollbars ikke rører teksten.
  Deployet 07:53 (DLL 2 339 840 B).
- ✅ **Canvas-zoom på Skin Studio (0.7.0-beta.7)** — 50–300 % i trin på 25 %
  (10 % pr. mushjul): `−` / `<pct> %` (klik = 100 %) / `+` i canvas-toolbaren, **3 punkter i Vis-menuen**
  (Zoom ind · Zoom ud · Faktisk størrelse), **musehjulet zoomer direkte** over arbejdsområdet
  (Ctrl+hjul gør præcis det samme), **Ctrl+0 / Ctrl+±** via window-PreviewKeyDown (virker uanset fokus i
  settings-vinduet). Panorering sker med scrollbarerne. Zoomen er view-state og persisteres ikke.
- ✅ **Canvas-viewport udtrukket til `Controls/Common/SkinStudioCanvasViewport`** (401 XAML + 521 cs):
  toolbar (File/Edit/View/Group), zoombart canvas med gruppe-barer, flytbar værktøjsrail og statuslinje.
  Siden ejer stadig modulbibliotek, lag-liste og egenskabspaneler; alt der kræver dem meldes tilbage som
  events (`ModuleDropped`, `GroupSelectionRequested`, `ToggleLockRequested`, `DeleteLayerRequested`,
  `SaveOverlayFileRequested`, `OpenOverlayFileRequested`).
- ✅ **Ejerskab efter flytning:** `SkinStudioPage.xaml.cs` **1703 → 1364** linjer, `SkinStudioPage.xaml`
  **1024 → 708**. Tolerancen er **reduceret** (1364), ikke resolved — den kræver lag-panelet ud også.
- ✅ **Vandret scrollbar i canvas-bunden fikset (globalt):** de delte scrollbar-styles havde kun en
  lodret template (Track stod lodret → thumb kollapsede til en prik). `SettingsPageScrollBarStyle` har nu
  `Orientation="{TemplateBinding Orientation}"` på Track + en `Horizontal`-trigger, og den nye
  `SettingsPageScrollBarHorizontalTemplate` deles med den hidtil ubrugte
  `SettingsPageScrollBarHorizontalStyle`. Gælder alle settings-sider, ikke kun Skin Studio.
- ✅ **CPU-sektionen har nu samme telemetri som GPU'en:** to nye chips **Effekt** (W) og **Blæser** (RPM).
  Data tilføjet hele kæden: `HardwareSnapshotCollector` (`CaptureCpuPower` = CPU'ens egen Power-sensor,
  "Package" prioriteret; `CaptureCpuFan` = Super I/O **sub-hardware** under Motherboard, "CPU"-kanal
  prioriteret, ellers hurtigste kanal) → `HardwareMonitorSnapshot.CpuPower/CpuFan` →
  `SystemMonitor.CpuPower/CpuFan` → HardwarePage. Verificeret live i `monitor-state.json`
  (`"cpuPower":"38 W"`, `"cpuFan":"846 RPM"`).
- ✅ **CPU "Live clock" er nu virkelig live:** LHM's aggregat-sensor **"Core Max"** rapporterer den
  *ratede* boost (4,20 GHz = Ryzen 5 3600's max), så tallet stod stille uanset belastning. Nu bruges
  **gennemsnittet af per-core "Core #n"**-sensorerne (aggregater/bus speed udeladt), med den gamle
  prioritering som fallback. Verificeret mod `monitor-state.json`: 2,1–2,4 GHz @ ~8 % last →
  2,9 GHz @ ~40 % last (CPU-effekt 38 → 67 W). CPU-kortets titel viser stadig "@ 4.20 GHz" = spec/boost.
- ✅ **Telemetri-skiftet er nu en toggle-switch** (samme `ToggleSwitchStyle` som Startside: label + "Slået
  til/fra" + knob) **placeret øverst til venstre** på Hardware-siden i stedet for en afkrydsningsboks —
  stadig bundet til `HardwareGaugeTelemetry`. De faste tekstbredder i den delte style (46/32 px) er gjort
  indholdsstyrede, så "Slået til" ikke længere står med store huller (gælder alle switches i appen).
- ✅ **Dæmpet gauge-palet:** farverne er ~20–25 % mindre mættede og samlet som brushes i
  `HardwarePageResources.xaml` (`HardwareGaugeTemp/Usage/Clock/Boost/Voltage/Power/Fan/HotspotBrush`), så
  en justering er ét sted i stedet for 15 literaler. Gløden følger automatisk den dæmpede farve.
- ✅ **Gauge-rækkerne er responsive:** `UniformGrid` (7/8 kolonner) kunne ikke ombryde → skiftet til
  `WrapPanel ItemWidth="112"` på både CPU og GPU, så gauges wrapper til næste række på smalle vinduer
  (verificeret: 136 px → 272 px højde ved 760 px vindue = 2 rækker). `HardwareGaugeTileStyle` har fået
  bund-margin 8, så rækkerne ikke rører hinanden.
- ✅ **Skift mellem gauge og klassisk telemetri (CPU + GPU):** en `CheckBox` øverst på Hardware-siden
  (`HardwareGaugeTelemetry`, persisteret i config) skifter begge kort mellem gauge-rækken og de gamle
  metric-chips. GPU har fået sin egen gauge-række (8 gauges: temp · clock · hukommelses-clock · VRAM ·
  effekt · blæser · spænding · hotspot); CPU-rækken er de 7 gauges. Chips-visningen er uændret og stadig
  standard-alternativet. Nøgle: `HardwareGaugeTelemetryLabel`. Verificeret i harness: 15 gauges
  (7 + 8), visibility skifter korrekt frem og tilbage, `gauge-gpu-preview.png` renderer rækken.
- ✅ **CPU-telemetri som gauge-række (design-mockup):** den store ring er fjernet og erstattet af
  **7 kompakte gauges** i ét `UniformGrid Columns="7"` i CPU-kortet: temp · usage · clock · boost ·
  spænding · effekt · blæser. Nyt kontrol `Controls/Common/TelemetryGauge.xaml(.cs)` (88 px ring,
  8 px stroke, rund arc fra kl. 12 + glød, tal/enhed i midten, label under).
  **Faste farver pr. metric** (grøn/blå/grøn/lilla/amber/orange/teal) — tema-farver er bevidst ude af
  gauge-telemetrien; kun ringens spor og tal-tema følger lys/mørk tema. `Value`, `MaxValue`,
  `DisplayFormat`, `ValueFontSize`, `Unit`, `Label`, `AccentBrush` er dependency properties.
  Kerner/tråde er nu **pills** ved modelnavnet i stedet for chips. Værdierne kommer fra
  `FormattedNumberToDoubleConverter` ("43°C"→43, "856 MHz"→0,856). Verificeret i smoke-harness
  (`hardware`-mode): 7 gauges fundet med korrekte labels/enheder, `gauge-preview.png` (rækken) og
  `gauge-closeup.png` matcher mockup'et.
  **Gløden er dæmpet** (blur 10→6, opacity 0,65→0,35) og gjort justerbar via `GlowBlurRadius`/`GlowOpacity`
  på kontrolen; sammenligningen (0,65/10 · 0,35/6 · 0,15/4) ligger i `.local-state\gauge-glow-comparison.png`.
  **Spor og bue er nu pixel-identiske:** begge tegnes som `Path` fra samme center/radius (44 / 38) i kode —
  før blev sporet tegnet med et `Ellipse`-element, hvis layout-boks kunne ramme ±0,5 px forskelligt.
  4x-bevis: `.local-state\gauge-closeup.png`.
- ✅ **Chip-rækkerne fik lodret luft:** `HardwareMetricTileStyle` havde kun vandret margin, så GPU'ens
  anden række (Spænding/Hotspot) rørte rækken ovenover. Nu `Margin="0,0,10,10"` + de to
  "sidste chip"-overrides sat til `0,0,0,10`.
- ✅ **Lokalisering:** 4 zoom-nøgler (`SkinStudioZoom*`) + 2 CPU-nøgler (`HardwareCpuPowerLabel`,
  `HardwareCpuFanLabel`) → **594 en / 594 da**.
- ✅ Verifikation: build 0/0, `node tools\mcp-notes-server\src\cli.mjs` = PASS, smoke-harness
  (`help-smoke import-ui`) renderer siden + importerer uden XamlParseException.
- App: **0.7.0-beta.7**, deployet til `C:\IconGrid` (SHA256 `40df8ff3…`, build = deploy).

## Architecture status (maskin-verificeret — kør selv `node tools\mcp-notes-server\src\cli.mjs`)
- 204 `.cs`-filer scannet · **0 violations** · 3 dokumenterede tolerancer (review 2026-12-31):
  `MainViewModel.cs` 2170/1200 · `SkinStudioPage.xaml.cs` 1364/1364 · `SystemMonitor.cs` 1328/1000
  (hævet fra 1321 med 7 linjer til CPU-effekt/blæser — næste skridt er stadig FPS-udtrækket)
- Version `0.7.0-beta.7` konsistent (AssemblyInfo.cs + README.md)
- Lokalisering **594 en / 594 da** · ingen staged secrets · 6 pre-existing XAML-danske linjer (warning)

## Working tree
- **Committet + pushet:** `236c1bb` *Hardware: gauge telemetry for CPU and GPU with a display switch*
  (18 filer, +904/−43) — pre-commit hook = PASS, `main` = `origin/main`.
  Forrige: `a0ffdca` (Skin Studio zoom + canvas viewport).
- Kun denne `CHAT_STATE.md`-opdatering står lokalt bagefter (ikke committet).

## Good next steps
1. **Bruger-test af zoom** i Skin Studio: mushjul (zoomer nu uden Ctrl), `−`/`%`/`+`, Ctrl+0 og
   Vis-menuen; zoom ind/ud må ikke ændre barernes position (træk i en bar ved 200 % for at bekræfte
   koordinaterne). Panorering = scrollbarerne.
2. **Fuldfør tolerance-oprydningen for Skin Studio:** udtræk lag-listen + dens drag/drop til
   `Controls/Common/SkinStudioLayerPanel` (så `SkinStudioPage.xaml.cs` kommer under 1200 og tolerancen
   kan fjernes helt).
3. Ryd de to øvrige tolerancer: split `SystemMonitor` (FPS-state ud) og `MainViewModel` i selvstændige
   refactor-sessioner.
4. **Fase 3 (FTS5-hukommelse) er bevidst udskudt** — grep + `index.md` er rigeligt indtil korpus vokser.
5. **CPU tuning/undervolt er bevidst udskudt (2026-12-09)** — analyse + de fire muligheder ligger i
   `.local-state/topics/cpu-tuning.md` (ingen officiel AMD-API på Windows; Curve Optimizer findes ikke
   på Zen 2). Tag den op igen når brugeren efterspørger det — start med A (powercfg) + B (guide).

## Afventer bruger-test
- **Skin Studio zoom** (`−`/`%`/`+`, Ctrl+hjul, Ctrl+0, 3 punkter i Vis-menuen) + at Fil/Rediger/
  Vis/Gruppe-menuen og værktøjsrailen stadig opfører sig som før flytningen til det nye control.
- Hardware-siden + GPU Tuning-siden (XAML-rødder ændret; runtime ikke klik-testet).
- PoE-overlay skal vise ~1700 MHz mens spillet har fokus (GPU-tuning).
- Launcher-menuer/drag&drop/layout + Gaming Overlay-siden (toggles, placering, størrelse).

## Session journal
- 2026-12-09: canvas-zoom + udtræk af `SkinStudioCanvasViewport` (detaljer i `.local-state/sessions/2026-12-09.md`).

## Memory layout (gældende)
- `CHAT_STATE.md` = NU (denne fil, ≤120 linjer, overskrives)
- `.local-state/topics/<emne>.md` = varig viden, front-matter + `last_verified`, overskrives
- `.local-state/sessions/YYYY-MM-DD.md` = journal pr. dag (append-only, ≤300 linjer)
- `.local-state/archive/` = komprimeret historik · `.local-state/index.md` = genereret indeks
- Ingen `next-session-*.md` filer — åbent arbejde hører i `TODO.md` eller her.
