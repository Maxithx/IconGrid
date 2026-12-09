# IconGrid — Short-term Memory

> **Rewritten 2026-12-05** (the file used to be 5,213 lines / 528 KB). Full history lives in
> `git log` and `.local-state/archive/CHAT_STATE-2026-12-05-full.md`.
> **Rule: rewrite this file every session — never append. Budget ≤120 lines. Numbers must come from the CLI.**

## Current date
2026-12-05

## Current status
- ✅ **Skin Studio import ("Hele overlayet som én snippet") virker** — et nyt design lægges i sin egen
  gruppe, standard-overlayet røres ikke, og den nye folder bliver nu **markeret + scrollet frem** i
  lag-panelet (før: lå uden for viewport + markeringen sprang til index 0). Importen aktiverer ikke
  designet i spillet — det kræver Fil → "Aktiver valgt gruppe som overlay".
- ✅ **Fase 1: maskinelt håndhævede arkitekturregler** — `architecture-baseline.json` (grænser +
  dokumenterede tolerancer) + `tools/mcp-notes-server/src/checks.mjs` (én implementering til både
  MCP og CLI) + `node tools\mcp-notes-server\src\cli.mjs` (exit 1 ved violation).
- 🚧 **Fase 2: .MD-oprydning** — dubletter og forældede noter slettet/flettet; CHAT_STATE erstattet
  af denne slanke fil; topics får front-matter.
- App: **0.7.0-beta.7**, deployet til `C:\IconGrid` (DLL 05-12 18:44).

## Architecture status (maskin-verificeret — kør selv `node tools\mcp-notes-server\src\cli.mjs`)
- 203 `.cs`-filer scannet · **0 violations** · 3 dokumenterede tolerancer (review 2026-12-31):
  `MainViewModel.cs` 2170/1200 · `SkinStudioPage.xaml.cs` 1703/1200 · `SystemMonitor.cs` 1321/1000
- Version `0.7.0-beta.7` konsistent (AssemblyInfo.cs + README.md)
- Lokalisering **588 en / 588 da** · ingen staged secrets · 6 pre-existing XAML-danske linjer (warning)

## Working tree (ikke committet — kræver bruger-godkendelse)
- Skin Studio/import: `ViewModels/MainViewModel.Overlay.Blueprint.cs`,
  `Views/Settings/Pages/SkinStudioPage.xaml.cs`, `ViewModels/MainViewModel.Overlay.Groups.cs`
- Håndhævelse: `architecture-baseline.json` (ny), `tools/mcp-notes-server/src/checks.mjs` (ny),
  `src/cli.mjs` (ny), `check.cmd` (ny wrapper), `src/index.js` (−329 linjer, bruger nu checks.mjs),
  `package.json`
- Docs: `.clinerules`, `AGENT.md`, `ARCHITECTURE_RULES.md`, `PROJECT_STRUCTURE.md`, `VERSIONING.md`,
  `CHAT_STATE.md`
- Slettet i Fase 2: `COLLABORATOR_GUIDE.md` (tracked → git) + 10 `.local-state`-noter
  (backup: `_backups/md-consolidation-2026-12-05/`)

## Good next steps
1. **Zoom-funktion på Skin Studio-canvas** (zoom ind/ud, Ctrl+hjul, nulstil til 100 %) — tag
   arkitektur-beslutningen først (Refactor Trigger: `SkinStudioPage.xaml.cs` er 1703 linjer).
2. **Fase 3**: SQLite/FTS5-hukommelse — `session_start`, `log_session`, `search_notes`, `reindex`.
3. **Fase 4**: pre-commit hook + `npm run session-end` (rewrite CHAT_STATE, opdater index, kør checks).
4. Ryd tolerancerne når tid: split `SystemMonitor` (FPS-state ud), udtræk Skin Studio-viewport.

## Afventer bruger-test (fra tidligere sessioner — detaljer i arkivet)
- Hardware-siden + GPU Tuning-siden (XAML-rødder ændret; runtime ikke klik-testet).
- PoE-overlay skal vise ~1700 MHz mens spillet har fokus (GPU-tuning).
- Launcher-menuer/drag&drop/layout + Gaming Overlay-siden (toggles, placering, størrelse).

## Memory layout (gældende)
- `CHAT_STATE.md` = NU (denne fil, ≤120 linjer, overskrives)
- `.local-state/topics/<emne>.md` = varig viden, front-matter + `last_verified`, overskrives
- `.local-state/sessions/YYYY-MM-DD.md` = journal pr. dag (append-only, ≤300 linjer)
- `.local-state/archive/` = komprimeret historik · `.local-state/index.md` = genereret indeks
- Ingen `next-session-*.md` filer — åbent arbejde hører i `TODO.md` eller her.
