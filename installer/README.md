# IconGrid installer

Builds a standard Windows `setup.exe` with Inno Setup 6.

## Requirements

- .NET 10 SDK (for `dotnet publish`)
- Inno Setup 6 (`winget install --id JRSoftware.InnoSetup --exact`)
- The native FPS agent built in Release (`Native\FpsAgent\bin\Release\IconGridFpsAgent.exe`)

The installer is **self-contained**: the .NET 10 Desktop runtime files are bundled, so the target machine does not need a separate .NET installation.

The installer performs the FPS/ETW setup automatically:

- it adds the installing Windows user to `Performance Log Users` (`Brugere af ydelseslog`, SID `S-1-5-32-559`) as the fallback path for non-elevated runs;
- it immediately verifies ETW FPS access with an elevated probe and shows the result at the end of setup;
- because IconGrid starts its FPS agent elevated, a successful probe means FPS works immediately — **no sign-out or reboot needed**. A sign-out/in is only required when the probe cannot get ETW access;
- uninstalling removes the user from the group again, so a fresh install can be tested from a clean state.

### Uninstalling

Uninstall from **Settings → Apps → Installed apps** (or Control Panel) as usual. The Inno Setup uninstaller is built with the same admin manifest as the installer, so Windows shows the normal **UAC prompt** for the uninstall — that is expected and is what lets the cleanup run.

If the UAC prompt is declined (or the uninstaller is started without elevation), the script asks Windows for elevation itself; if that is declined too, the uninstall still completes and only the group membership is left untouched. The next install re-verifies and re-configures it, so nothing breaks.

Silent uninstalls (for example from a deployment tool) never prompt: the cleanup is skipped and logged to `%ProgramData%\IconGrid\fps-setup.log`.

The helper script is `installer/icongrid-fps-setup.ps1` (ASCII-only: Windows PowerShell 5.1 reads a BOM-less script as ANSI). It logs to `%ProgramData%\IconGrid\fps-setup.log`.

## Build

From the repository root:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\installer\build-installer.ps1
```

Or double-click `build-installer.cmd`.

Output:

```text
.local-state\installer\output\IconGrid-<version>-Setup.exe
```

The installer places IconGrid in `Program Files\IconGrid`, creates Start Menu shortcuts,
offers an optional desktop shortcut, and preserves `%APPDATA%\IconGrid` user data when uninstalling.
