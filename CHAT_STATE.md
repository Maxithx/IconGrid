# IconGrid — Short-term Memory

> **Rewritten 2026-12-09.** Full history lives in `git log` and `.local-state/archive/CHAT_STATE-2026-12-05-full.md`.
> **Rule: rewrite this file every session — never append. Budget ≤120 lines. Numbers must come from the CLI.**

## Current date
2026-12-09

## Current status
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
- ✅ **Lokalisering:** 4 nye nøgler (`SkinStudioZoomLabel/In/Out/Reset`) → **592 en / 592 da**.
- ✅ Verifikation: build 0/0, `node tools\mcp-notes-server\src\cli.mjs` = PASS, smoke-harness
  (`help-smoke import-ui`) renderer siden + importerer uden XamlParseException.
- App: **0.7.0-beta.7**, deployet til `C:\IconGrid` (SHA256 `a3efc00f…`, build = deploy).

## Architecture status (maskin-verificeret — kør selv `node tools\mcp-notes-server\src\cli.mjs`)
- 204 `.cs`-filer scannet · **0 violations** · 3 dokumenterede tolerancer (review 2026-12-31):
  `MainViewModel.cs` 2170/1200 · `SkinStudioPage.xaml.cs` 1364/1364 · `SystemMonitor.cs` 1321/1000
- Version `0.7.0-beta.7` konsistent (AssemblyInfo.cs + README.md)
- Lokalisering **592 en / 592 da** · ingen staged secrets · 6 pre-existing XAML-danske linjer (warning)

## Working tree
- **Ikke committet** (kræver separat godkendelse): 6 ændrede filer + 2 nye
  (`Controls/Common/SkinStudioCanvasViewport.xaml` + `.xaml.cs`), dvs. zoom + viewport-udtræk.
  Sidste commit på `main`: pre-commit hook'en (`tools/git-hooks/pre-commit` + doc-opdateringer).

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
