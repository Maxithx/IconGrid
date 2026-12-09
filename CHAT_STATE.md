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
- ✅ **Fase 4: pre-commit hook** — `tools/git-hooks/pre-commit` kører checkene og **blokerer commit**
  ved violation (aktiveret med `git config core.hooksPath tools/git-hooks`; verificeret: 1601-linjers
  testfil blev afvist). `git commit --no-verify` = bevidst WIP.
- 🚧 **Fase 2: .MD-oprydning** — dubletter og forældede noter slettet/flettet; CHAT_STATE erstattet
  af denne slanke fil; topics får front-matter.
- App: **0.7.0-beta.7**, deployet til `C:\IconGrid` (DLL 05-12 18:44).

## Architecture status (maskin-verificeret — kør selv `node tools\mcp-notes-server\src\cli.mjs`)
- 203 `.cs`-filer scannet · **0 violations** · 3 dokumenterede tolerancer (review 2026-12-31):
  `MainViewModel.cs` 2170/1200 · `SkinStudioPage.xaml.cs` 1703/1200 · `SystemMonitor.cs` 1321/1000
- Version `0.7.0-beta.7` konsistent (AssemblyInfo.cs + README.md)
- Lokalisering **588 en / 588 da** · ingen staged secrets · 6 pre-existing XAML-danske linjer (warning)

## Working tree
- **Rent** — alt er committet og pushet: `4ec3a55` (Skin Studio-import), `4a1c707` (håndhævelse +
  .MD-oprydning) og senest pre-commit hook'en (`tools/git-hooks/pre-commit` + doc-opdateringer).

## Good next steps
1. **Zoom-funktion på Skin Studio-canvas** i en frisk session, i to trin: (a) udtræk canvas-viewporten
   til `Controls/Common/SkinStudioCanvasViewport` (ren flytning → tolerancen for
   `SkinStudioPage.xaml.cs` bliver `resolved`), (b) tilføj zoom (50–300 %, `−`/`100 %`/`+`,
   Ctrl+hjul, Ctrl+0, 3 punkter i Vis-menuen, 3-4 nye lok.nøgler). Ikke persisteret.
2. Ryd tolerancerne: split `SystemMonitor` (FPS-state ud) som en selvstændig refactor-session.
3. **Fase 3 (FTS5-hukommelse) er bevidst udskudt** — noterne gik fra ~1,2 MB til ~250 KB, så grep +
   `index.md` er rigeligt indtil korpus vokser igen. `npm run session-end` (Fase 4-rest) kan vente.
4. Din kø af bruger-tests: Hardware-siden, GPU Tuning-siden, PoE ~1700 MHz, launcher-menuer/drag&drop.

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
