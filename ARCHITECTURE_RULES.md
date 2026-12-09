# Architecture Rules For IconGrid

This document defines the guardrails we should follow when extending IconGrid so `MainWindow` and `MainViewModel` do not become large, fragile integration points again.

## Core Principle

Keep feature logic close to the feature that owns it.

Do not let launcher-shell code become the default place for new behavior.

## MainWindow Rules

- `Views/Launcher/MainWindow.xaml` is the launcher shell, not the home for feature-specific UI.
- `Views/Launcher/MainWindow.xaml.cs` may coordinate shell-level behavior, window interop, and composition of modules.
- Do not add new feature UI directly to `MainWindow` when it can live in a dedicated control or settings page.
- Do not place feature-specific state in `MainWindow.xaml.cs` unless it is strictly window-lifetime or Win32 integration state.

## MainViewModel Rules

- `ViewModels/MainViewModel.cs` is the root composition view model, not the storage place for all business logic.
- `MainViewModel` should expose properties and delegate work to focused state/helper classes.
- New feature logic should prefer dedicated classes under `ViewModels/Launcher/`, `ViewModels/Settings/`, `Helpers/`, or a feature-specific control/view model.
- If a feature needs multiple related properties, persistence rules, or calculations, move them into a focused state class instead of expanding `MainViewModel` directly.

## Feature Placement Rules

- Launcher runtime behavior belongs in launcher-focused modules.
- Settings-specific editing UI belongs in `Views/Settings/Pages/` or dedicated controls used by those pages.
- Reusable interactive UI should become a control under `Controls/`.
- Shared calculations, transforms, or persistence helpers should become focused helper/state classes.
- WPF converters stay in `Helpers/Converters/`.
- Background or worker-process responsibilities should stay outside the launcher shell and UI view models.
- Cross-process state handoff should prefer dedicated helper/agent classes instead of leaking process concerns into `MainWindow` or `MainViewModel`.

## Preferred Extension Pattern

When adding a feature:

1. Add persisted values to `ConfigModel` only if the feature truly needs saved state.
2. Add focused state handling in the relevant state class, such as `LauncherLayoutState`.
3. Expose only the minimal properties needed through `MainViewModel`.
4. Build dedicated UI in a settings page or separate control.
5. Keep Win32/runtime window placement logic isolated in the launcher shell where necessary.

## Recent Good Examples

- Gaming overlay UI stayed in `Views/Launcher/GamingOverlayWindow.xaml` instead of being folded into `MainWindow`.
- Overlay-side FPS display behavior stayed in `Helpers/Launcher/SystemMonitor.cs` instead of turning `MainViewModel` into a realtime telemetry loop.
- Native ETW FPS capture stayed in `Native/FpsAgent/src/main.cpp` and `Helpers/Hardware/NativeFpsAgentRunner.cs` instead of bleeding native/worker concerns into launcher UI files.
- Shared-memory live FPS handoff was added as a focused helper (`Helpers/Hardware/NativeFpsSharedMemory.cs`) instead of spreading IPC details across multiple view or shell files.
- Hardware and FPS background flow remained in `Helpers/Hardware/HardwareMonitorAgent.cs` rather than pushing worker orchestration into `MainWindow.xaml.cs`.
- The window-arranging engine lives in `Helpers/Launcher/WindowLayoutEngine.cs` instead of `MainWindow.xaml.cs` (layout presets, slot matching, window enumeration).
- Window-position persistence lives in `ViewModels/Launcher/WindowStateStore.cs` instead of directly in `MainViewModel` (main/settings/overlay/floating-icon positions).
- FPS normalization state and logic live in `Helpers/Hardware/FpsNormalizer.cs` (`FpsNormalizerState`) instead of stateful ref-parameters inside `HardwareMonitorAgent`.

## Coordinator / Helper Rule

- If a feature opens, owns, or reuses a separate window, prefer a focused coordinator/helper instead of growing shell code.
- If a feature needs cross-process orchestration, state polling, or IPC, prefer a focused helper/agent class instead of adding that logic to a view model.
- If a feature has a dedicated hot path, such as live FPS updates, isolate that path in the smallest responsible module and keep fallback/diagnostic behavior separate.

## When To Create A Separate Control

Create a dedicated control when any of these are true:

- The UI has its own interaction model, such as drag, preview, selection, or custom rendering.
- The XAML block is large enough to obscure the surrounding page structure.
- The feature will likely be reused or evolved independently.
- The code-behind would otherwise grow inside a page or shell file.

## Refactor Trigger

If a change adds:

- many new bindings to one existing page
- several new persisted properties
- custom pointer or drag logic
- non-trivial preview rendering

then stop and ask whether the feature should become its own module or control before continuing.

Also stop and ask the same question if a change starts adding:

- worker-process launch/restart logic to UI files
- IPC/shared-memory details to view models
- realtime polling loops to `MainViewModel`
- feature-specific window ownership logic directly in the launcher shell

## Enforced Guardrails (machine-checked)

The limits below are not prose — they live in `architecture-baseline.json` at the repo root and are
verified by `tools/mcp-notes-server/src/checks.mjs`. That module powers **both** the MCP tool
`check_architecture_rules` and the CLI, so enforcement works even when no AI client is connected.

Run it:

```powershell
cd tools\mcp-notes-server
node src\cli.mjs              # all checks: architecture, version, localization, git security, XAML
node src\cli.mjs arch -v      # architecture only, including the files that pass
# exit code 0 = pass, 1 = violation
```

`architecture-baseline.json` has three parts:

| Key | Meaning |
|---|---|
| `maxLinesPerFile` | Generic ceiling for every `.cs` file in the scanned folders (currently 1500) |
| `strictLimits[]` | Per-file ceilings tighter than the generic one (MainWindow 1000, MainViewModel 1200, …) |
| `documentedTolerances[]` | Files allowed to exceed their limit — **with a reason, a review date and a next step** |

What the checker enforces:

1. **No silent growth** — a file above its limit without a tolerance is a violation.
2. **A tolerance may not grow** — its `lines` value is a frozen ceiling; exceeding it is a violation.
3. **Tolerances expire** — once `reviewBy` has passed, the file is a violation until it is split or
   the tolerance is renewed with a new reason.
4. **Resolved tolerances are reported** — when a file drops below its limit the check asks you to
   remove the entry, so the baseline stays honest instead of accumulating dead exceptions.

This makes the "deliberate, traceable, time-boxed" policy below mechanical rather than a promise.

**Enforced at commit time:** `tools/git-hooks/pre-commit` runs the checks and blocks the commit on a
violation (install once per clone with `git config core.hooksPath tools/git-hooks`). `git commit
--no-verify` exists for deliberate work-in-progress commits only — never to silence a real violation.

## File Size Limit Policy (documented tolerance)

The line/method limits enforced by `check_architecture_rules` are a **proxy for cognitive complexity**, not a goal in themselves. A cohesive 1200-line file beats three artificially split 400-line files.

A **deliberate, traceable, time-boxed** over-limit is acceptable during feature work. Every over-limit must satisfy all three conditions:

1. **Document it immediately** — add an entry to `architecture-baseline.json`
   (`documentedTolerances`) with the line count, the reason, a `reviewBy` date and the next step.
   Duplicating the summary in `CHAT_STATE.md` is optional.
2. **Keep it time-boxed** — plan the cleanup within a bounded number of sessions. A violation that lasts forever is not "later cleanup", it is permanent decay.
3. **Re-evaluate at commit time** — if the feature pushed a file over the limit and there is a quick cohesive extraction (minutes), do it now. If not, document and commit anyway — but say so explicitly.

This keeps the limits as a **conversation trigger** at commit time (visible and debatable whenever they are threatened) instead of letting code grow into an unnoticed monster.

## Code Comments Language

- All code comments, doc comments, and commit messages must be written in **English**.
- Danish (or any other language) is only acceptable inside user-facing localized UI strings (e.g. `RefreshLocalizedText` / `MainViewModel.Localization`), never in code comments or commit messages.
- Rationale: the codebase is public on GitHub, and non-English comments create noise for contributors and future maintainers. English keeps the repo consistent, searchable, and reviewable by anyone.

## Security Checklist (Repo Contents)

- Never commit signing certificates (`.pfx`), private keys (`.key`, `.pem`), or secret files (`.env`) to git.
- If a secret was ever pushed to a public repo, assume it is compromised and rotate it — removing the file from git is not enough (it remains in history).
- Secrets that must exist on disk (e.g. `certificate/*.pfx` for packaging) stay gitignored; keep backups outside the repo (e.g. `E:\IconGrid Backup`).
- Before committing, run `git status` and scan with `git ls-files | findstr /i ".pfx .key .pem .env"` to confirm no secrets are staged.
- The GitHub repo is currently PUBLIC — treat anything in it as world-readable until it is made private.

## Refactor Workflow

Refactors (especially large files such as `MainWindow.xaml.cs`, `MainViewModel.cs`, or `HardwareMonitorAgent.cs`) MUST be done in small steps with continuous verification:

1. **Small steps only** — one isolated change per step; never a big-bang rewrite.
2. **Build after every step** — do not move on until the project compiles cleanly.
3. **Run `check_architecture_rules` after each step** — confirm the refactor actually reduces line/method counts and introduces no new violations.
4. **Manual UI test after each functional step** — verify the affected flow still works (launcher, gaming overlay, settings).
5. **Commit at stable checkpoints only** — after tests pass and the user approves.
6. **Stop and split** if a step grows beyond its original scope.

## Goal

Better modular structure should make features easier to maintain, safer to change, and less likely to regress unrelated launcher behavior.
