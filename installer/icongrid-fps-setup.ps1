# icongrid-fps-setup.ps1
#
# One-time FPS/ETW setup for IconGrid, used by the installer and the uninstaller.
#
# What it does
#   Install   : adds the installing user to Performance Log Users (SID S-1-5-32-559)
#               and verifies ETW FPS access with a real probe run elevated.
#               The elevated agent path means FPS works without signing out.
#   Uninstall : removes the user from Performance Log Users again, so a fresh
#               install starts from a clean state.
#
# Everything is logged to %ProgramData%\IconGrid\fps-setup.log.
# This file is intentionally ASCII-only: Windows PowerShell 5.1 reads a BOM-less
# script as ANSI, so non-ASCII characters would be mangled.

param(
    [ValidateSet('Install', 'Uninstall')]
    [string]$Action = 'Install',
    [string]$ExePath = '',
    [switch]$ShowResult,
    [switch]$Elevated,
    [switch]$NoElevate
)

$ErrorActionPreference = 'Stop'

$GroupSid = 'S-1-5-32-559'
$ResultCodeReady = 0
$ResultCodeSignOutNeeded = 1
$ResultCodeUnknown = 2

$logDir = Join-Path $env:ProgramData 'IconGrid'
$logPath = Join-Path $logDir 'fps-setup.log'
$userRecordPath = Join-Path $logDir 'fps-setup.user'
$groupName = ''
$userName = ''
$probeOutput = ''
$probeOk = $false
$memberAfter = $false
$CurrentUserSid = ''

function Write-SetupLog([string]$Message) {
    try {
        if (-not (Test-Path -LiteralPath $logDir)) {
            New-Item -ItemType Directory -Path $logDir -Force | Out-Null
        }
        $line = '[' + (Get-Date -Format 'yyyy-MM-dd HH:mm:ss') + '] ' + $Message
        Add-Content -LiteralPath $logPath -Value $line -Encoding UTF8
        Write-Host $line
    }
    catch {
        # Logging must never break the install.
    }
}

function Get-InstallingUser {
    try {
        return [System.Security.Principal.WindowsIdentity]::GetCurrent().Name
    }
    catch {
        if ([string]::IsNullOrWhiteSpace($env:USERDOMAIN)) {
            return $env:USERNAME
        }
        return ($env:USERDOMAIN + '\' + $env:USERNAME)
    }
}

function Get-PerfLogGroup {
    try {
        return Get-LocalGroup -SID $GroupSid -ErrorAction Stop
    }
    catch {
        Write-SetupLog ('ERROR: could not open the Performance Log Users group (SID ' + $GroupSid + '): ' + $_.Exception.Message)
        return $null
    }
}

function Test-PerfLogMembership($Group, [string]$User) {
    if ($null -eq $Group) { return $false }

    # Get-LocalGroupMember -Member expects a directory object, not a string, so
    # passing the account name silently matches nothing. Enumerate the members and
    # compare SID/name instead: that is what the app does with its Windows token.
    try
    {
        $members = @(Get-LocalGroupMember -Group $Group -ErrorAction Stop)
        foreach ($member in $members)
        {
            if ($null -ne $member.SID) {
                if ([string]::Equals($member.SID.Value, $script:CurrentUserSid, [System.StringComparison]::OrdinalIgnoreCase)) {
                    return $true
                }
            }
            if ([string]::Equals($member.Name, $User, [System.StringComparison]::OrdinalIgnoreCase)) {
                return $true
            }
        }

        return $false
    }
    catch
    {
        Write-SetupLog ('Could not enumerate the members of ' + $Group.Name + ': ' + $_.Exception.Message)
        return $false
    }
}

function Add-PerfLogMembership($Group, [string]$User) {
    if ($null -eq $Group) { return $false }
    if (Test-PerfLogMembership $Group $User) {
        Write-SetupLog ('User ' + $User + ' is already a member of ' + $Group.Name + '.')
        return $true
    }

    try {
        Add-LocalGroupMember -Group $Group -Member $User -ErrorAction Stop
        Write-SetupLog ('Added ' + $User + ' to ' + $Group.Name + '.')
        return $true
    }
    catch {
        Write-SetupLog ('Add-LocalGroupMember failed: ' + $_.Exception.Message + '. Trying net localgroup as a fallback.')
    }

    try {
        $output = & net.exe localgroup $Group.Name $User /add 2>&1
        Write-SetupLog ('net localgroup: ' + ($output -join ' '))
        return (Test-PerfLogMembership $Group $User)
    }
    catch {
        Write-SetupLog ('net localgroup fallback failed: ' + $_.Exception.Message)
        return $false
    }
}

function Remove-PerfLogMembership($Group, [string]$User) {
    if ($null -eq $Group) { return $false }
    if (-not (Test-PerfLogMembership $Group $User)) {
        Write-SetupLog ('User ' + $User + ' is not a member of ' + $Group.Name + '. Nothing to remove.')
        return $true
    }

    try {
        Remove-LocalGroupMember -Group $Group -Member $User -ErrorAction Stop
        Write-SetupLog ('Removed ' + $User + ' from ' + $Group.Name + '.')
        return $true
    }
    catch {
        Write-SetupLog ('Remove-LocalGroupMember failed: ' + $_.Exception.Message + '. Trying net localgroup as a fallback.')
    }

    try {
        $output = & net.exe localgroup $Group.Name $User /delete 2>&1
        Write-SetupLog ('net localgroup: ' + ($output -join ' '))
        return (-not (Test-PerfLogMembership $Group $User))
    }
    catch {
        Write-SetupLog ('net localgroup fallback failed: ' + $_.Exception.Message)
        return $false
    }
}


function Resolve-IconGridExe {
    if (-not [string]::IsNullOrWhiteSpace($ExePath) -and (Test-Path -LiteralPath $ExePath)) {
        return $ExePath
    }

    $candidates = @(
        (Join-Path $env:ProgramFiles 'IconGrid\IconGrid.exe'),
        (Join-Path ${env:ProgramFiles(x86)} 'IconGrid\IconGrid.exe')
    )

    foreach ($candidate in $candidates) {
        if (-not [string]::IsNullOrWhiteSpace($candidate) -and (Test-Path -LiteralPath $candidate)) {
            return $candidate
        }
    }

    return ''
}

function Invoke-EtwProbe([string]$AppExe) {
    if ([string]::IsNullOrWhiteSpace($AppExe)) {
        Write-SetupLog 'WARN: IconGrid.exe was not found. The ETW probe was skipped.'
        return ''
    }

    $probeFile = Join-Path $logDir ('etw-probe-' + [Guid]::NewGuid().ToString('N') + '.txt')
    try {
        $process = Start-Process -FilePath $AppExe -ArgumentList @('--fps-etw-probe-agent', '--probe-output', $probeFile) -Wait -PassThru -WindowStyle Hidden
        Start-Sleep -Milliseconds 300
        if (-not (Test-Path -LiteralPath $probeFile)) {
            Write-SetupLog ('WARN: the ETW probe produced no output (exit code ' + $process.ExitCode + ').')
            return ''
        }

        $text = Get-Content -LiteralPath $probeFile -Raw
        Write-SetupLog ('ETW probe output:' + [Environment]::NewLine + $text.Trim())
        return $text
    }
    catch {
        Write-SetupLog ('WARN: the ETW probe failed: ' + $_.Exception.Message)
        return ''
    }
    finally {
        if (Test-Path -LiteralPath $probeFile) {
            Remove-Item -LiteralPath $probeFile -Force -ErrorAction SilentlyContinue
        }
    }
}

function Test-ProbeSucceeded([string]$Text) {
    if ([string]::IsNullOrWhiteSpace($Text)) { return $false }
    if ($Text -notmatch 'StartTrace => 0') { return $false }
    return (($Text -match 'EnableTraceEx2\(DxgKrnl\) => 0') -or
            ($Text -match 'EnableTraceEx2\(DXGI\) => 0') -or
            ($Text -match 'EnableTraceEx2\(D3D9\) => 0'))
}

function Show-SetupResult([string]$Text, [bool]$IsWarning) {
    if (-not $ShowResult) { return }
    try {
        Add-Type -AssemblyName System.Windows.Forms
        if ($IsWarning) {
            [System.Windows.Forms.MessageBox]::Show($Text, 'IconGrid FPS setup', 'OK', 'Warning') | Out-Null
        }
        else {
            [System.Windows.Forms.MessageBox]::Show($Text, 'IconGrid FPS setup', 'OK', 'Information') | Out-Null
        }
    }
    catch {
        Write-SetupLog ('Could not show the setup result dialog: ' + $_.Exception.Message)
    }
}

# ---------------------------------------------------------------- main

try
{
    Write-SetupLog ('--- IconGrid FPS setup: action=' + $Action + ' ---')

    $userName = Get-InstallingUser
    try {
        $CurrentUserSid = ([System.Security.Principal.WindowsIdentity]::GetCurrent()).User.Value
    }
    catch {
        $CurrentUserSid = ''
    }
    $principal = New-Object Security.Principal.WindowsPrincipal([Security.Principal.WindowsIdentity]::GetCurrent())
    $isElevated = $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
    Write-SetupLog ('User context: ' + $userName + ', elevated=' + $isElevated)

    $group = Get-PerfLogGroup
    if ($null -ne $group) {
        $groupName = $group.Name
        Write-SetupLog ('Performance Log Users group: ' + $groupName)
    }

    if ($Action -eq 'Install')
    {
        $added = Add-PerfLogMembership $group $userName
        $memberAfter = Test-PerfLogMembership $group $userName

        # Remember who was configured so the uninstaller removes the right account even
        # when a different administrator runs the uninstall.
        try {
            Set-Content -LiteralPath $userRecordPath -Value $userName -Encoding UTF8
        }
        catch {
            Write-SetupLog ('WARN: could not record the installing user: ' + $_.Exception.Message)
        }

        $appExe = Resolve-IconGridExe
        Write-SetupLog ('ETW probe executable: ' + $appExe)
        $probeOutput = Invoke-EtwProbe $appExe
        $probeOk = Test-ProbeSucceeded $probeOutput

        Write-SetupLog ('Result: groupAddOk=' + $added + ', member=' + $memberAfter + ', etwProbeOk=' + $probeOk)

        if ($probeOk)
        {
            $message = 'FPS is ready.' + [Environment]::NewLine + [Environment]::NewLine +
                'IconGrid starts its FPS agent with administrator rights, so FPS works right away - no sign-out needed.' + [Environment]::NewLine + [Environment]::NewLine +
                'The installing user was also added to "Performance Log Users" as a fallback for non-elevated runs.'
            Show-SetupResult $message $false
            exit $ResultCodeReady
        }

        if ($memberAfter)
        {
            $message = 'The user was added to "Performance Log Users", but the automatic FPS test did not get ETW access.' + [Environment]::NewLine + [Environment]::NewLine +
                'Start IconGrid and a game. If FPS still shows "--", sign out of Windows and back in once and test again.' + [Environment]::NewLine + [Environment]::NewLine +
                'Log: ' + $logPath
            Show-SetupResult $message $true
            exit $ResultCodeSignOutNeeded
        }

        $message = 'The FPS setup could not be completed automatically.' + [Environment]::NewLine + [Environment]::NewLine +
            'Open IconGrid -> Settings -> Gaming overlay -> "FPS setup status" and run the fix there, or add the user manually to "Performance Log Users".' + [Environment]::NewLine + [Environment]::NewLine +
            'Log: ' + $logPath
        Show-SetupResult $message $true
        exit $ResultCodeUnknown
    }

    if ($Action -eq 'Uninstall')
    {
        $targetUser = $userName
        try {
            if (Test-Path -LiteralPath $userRecordPath) {
                $recordedUser = (Get-Content -LiteralPath $userRecordPath -Raw).Trim()
                if (-not [string]::IsNullOrWhiteSpace($recordedUser)) {
                    $targetUser = $recordedUser
                    Write-SetupLog ('Using the recorded installing user: ' + $targetUser)
                }
            }
        }
        catch {
            Write-SetupLog ('WARN: could not read the recorded installing user: ' + $_.Exception.Message)
        }

        # Windows normally elevates the uninstaller itself: Inno Setup creates the
        # uninstaller with the same admin manifest as the installer, so uninstalling
        # from Settings > Apps (or Control Panel) asks for UAC. This branch additionally
        # covers the cases where the script runs without admin (started manually,
        # silent uninstall, or an earlier UAC prompt was declined): ask Windows for
        # elevation instead of silently leaving the group behind.
        $needsRemoval = Test-PerfLogMembership $group $targetUser
        if ($needsRemoval -and -not $isElevated -and -not $NoElevate -and -not $Elevated)
        {
            Write-SetupLog 'Not elevated: requesting elevation from Windows to remove the group membership.'
            try
            {
                $quote = [char]34
                $arguments = '-NoProfile -ExecutionPolicy Bypass -File ' + $quote + $PSCommandPath + $quote + ' -Action Uninstall -Elevated'
                $elevatedProcess = Start-Process -FilePath 'powershell.exe' -ArgumentList $arguments -Verb RunAs -Wait -PassThru
                Write-SetupLog ('Elevated uninstall helper exit code: ' + $elevatedProcess.ExitCode)
            }
            catch
            {
                Write-SetupLog ('Elevation was declined or failed: ' + $_.Exception.Message + '. The group membership was left unchanged.')
            }

            exit 0
        }

        $removed = Remove-PerfLogMembership $group $targetUser
        $stillMember = Test-PerfLogMembership $group $targetUser
        Write-SetupLog ('Result: removed=' + $removed + ', stillMember=' + $stillMember + ', user=' + $targetUser)

        if (-not $stillMember) {
            try {
                if (Test-Path -LiteralPath $userRecordPath) {
                    Remove-Item -LiteralPath $userRecordPath -Force -ErrorAction SilentlyContinue
                    Write-SetupLog 'Removed the recorded installing user marker.'
                }
            }
            catch {
                Write-SetupLog ('WARN: could not remove the user marker: ' + $_.Exception.Message)
            }
        }

        exit 0
    }

    exit $ResultCodeUnknown
}
catch
{
    Write-SetupLog ('UNEXPECTED: ' + $_.Exception.ToString())
    if ($Action -eq 'Install') {
        Show-SetupResult ('The FPS setup step failed: ' + $_.Exception.Message + [Environment]::NewLine + [Environment]::NewLine + 'Log: ' + $logPath) $true
        exit $ResultCodeUnknown
    }
    exit 0
}

