<#
    Applies a downloaded IconGrid update in place.

    Called by IconGrid.exe (elevated) after the portable ZIP has been downloaded, verified against
    its SHA256 and unpacked:

        powershell -File Tools\IconGridUpdate.ps1 -InstallDir "<dir>" -Source "<staging>" -RestartExe "<exe>"

    The launcher cannot replace its own files, so this script waits for every IconGrid process to
    exit, backs up the current installation and copies the new files in. On failure the backup is
    restored. User data (%APPDATA%\IconGrid) is never touched.

    ASCII only: Windows PowerShell 5.1 reads a BOM-less script as ANSI.
#>
param(
    [Parameter(Mandatory = $true)][string]$InstallDir,
    [Parameter(Mandatory = $true)][string]$Source,
    [string]$RestartExe,
    [int]$WaitForExitSeconds = 90
)

$ErrorActionPreference = 'Stop'

$install = $InstallDir.TrimEnd('\')
$backup = $install + '.old'
$appData = Join-Path $env:APPDATA 'IconGrid'
$logPath = Join-Path $appData 'update.log'

if (-not (Test-Path -LiteralPath $appData)) {
    New-Item -ItemType Directory -Path $appData -Force | Out-Null
}

function Write-Log([string]$message) {
    $line = ('[{0}] {1}' -f (Get-Date).ToString('yyyy-MM-dd HH:mm:ss'), $message)
    try {
        Add-Content -LiteralPath $logPath -Value $line -Encoding UTF8
    } catch {
    }
}

function Test-IconGridRunning {
    $names = @('IconGrid', 'IconGridFpsAgent')
    foreach ($name in $names) {
        if (Get-Process -Name $name -ErrorAction SilentlyContinue) {
            return $true
        }
    }
    return $false
}

Write-Log ('Update started. install={0} source={1}' -f $install, $Source)

try {
    if (-not (Test-Path -LiteralPath $install)) {
        throw ('Install directory not found: ' + $install)
    }
    if (-not (Test-Path -LiteralPath (Join-Path $Source 'IconGrid.exe')) -or
        -not (Test-Path -LiteralPath (Join-Path $Source 'IconGrid.dll'))) {
        throw ('The update package is incomplete: ' + $Source)
    }

    # Ask the elevated monitor agent to stop gracefully, then wait for all IconGrid processes.
    try {
        $stopEvent = [System.Threading.EventWaitHandle]::OpenExisting('Local\IconGrid.HardwareMonitorAgent.RequestStop')
        $stopEvent.Set() | Out-Null
        $stopEvent.Dispose()
        Write-Log 'Requested the monitor agent to stop.'
    } catch {
        Write-Log 'Monitor agent stop event not available (not running).'
    }

    $deadline = (Get-Date).AddSeconds($WaitForExitSeconds)
    while ((Test-IconGridRunning) -and ((Get-Date) -lt $deadline)) {
        Start-Sleep -Milliseconds 500
    }

    if (Test-IconGridRunning) {
        throw 'IconGrid is still running after the wait period; the update was not applied. Close IconGrid (and the FPS agent) and try again.'
    }

    # Back up the current installation (rename is fast and fails loudly if a file is locked).
    if (Test-Path -LiteralPath $backup) {
        Remove-Item -LiteralPath $backup -Recurse -Force
    }

    Move-Item -LiteralPath $install -Destination $backup
    Write-Log ('Backed up the previous installation to ' + $backup)

    try {
        New-Item -ItemType Directory -Path $install -Force | Out-Null
        Copy-Item -Path (Join-Path $Source '*') -Destination $install -Recurse -Force

        # Keep files the package does not contain but the installation needs.
        $fpsSetup = Join-Path $install 'Tools\icongrid-fps-setup.ps1'
        if (-not (Test-Path -LiteralPath $fpsSetup)) {
            $backupFpsSetup = Join-Path $backup 'Tools\icongrid-fps-setup.ps1'
            if (Test-Path -LiteralPath $backupFpsSetup) {
                if (-not (Test-Path -LiteralPath (Split-Path -Parent $fpsSetup))) {
                    New-Item -ItemType Directory -Path (Split-Path -Parent $fpsSetup) -Force | Out-Null
                }
                Copy-Item -LiteralPath $backupFpsSetup -Destination $fpsSetup -Force
                Write-Log 'Kept the FPS setup script from the previous installation.'
            }
        }

        # Keep the Inno Setup uninstaller if the ZIP does not ship it.
        foreach ($uninstaller in @('unins000.exe', 'unins000.dat')) {
            $target = Join-Path $install $uninstaller
            $source = Join-Path $backup $uninstaller
            if (-not (Test-Path -LiteralPath $target) -and (Test-Path -LiteralPath $source)) {
                Copy-Item -LiteralPath $source -Destination $target -Force
            }
        }
    } catch {
        Write-Log ('Copy failed: {0}. Restoring the previous installation.' -f $_.Exception.Message)
        if (Test-Path -LiteralPath $install) {
            Remove-Item -LiteralPath $install -Recurse -Force -ErrorAction SilentlyContinue
        }
        Move-Item -LiteralPath $backup -Destination $install
        throw
    }

    Write-Log 'Update copied. Restarting IconGrid.'

    if ([string]::IsNullOrWhiteSpace($RestartExe)) {
        $RestartExe = Join-Path $install 'IconGrid.exe'
    }

    if (Test-Path -LiteralPath $RestartExe) {
        Start-Process -FilePath $RestartExe -WorkingDirectory $install
        Write-Log ('Restarted ' + $RestartExe)
    } else {
        Write-Log ('Restart executable not found: ' + $RestartExe)
    }

    # The previous installation is only removed once the new files are in place and the app is
    # started; a failure above already restored it.
    Start-Sleep -Seconds 2
    try {
        Remove-Item -LiteralPath $backup -Recurse -Force
    } catch {
        Write-Log ('Could not remove the backup yet: ' + $_.Exception.Message)
    }

    Write-Log 'Update finished successfully.'
    exit 0
} catch {
    Write-Log ('Update FAILED: ' + $_.Exception.Message)
    exit 1
}
