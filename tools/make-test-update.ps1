<#
    Builds a local "test update" feed so the in-app updater can be verified end to end without
    publishing a real GitHub release.

    It zips the current installation (default C:\IconGrid), adds update-test-marker.txt, computes
    the SHA256 and writes a GitHub-release-shaped latest.json next to the ZIP:

        %APPDATA%\IconGrid\update-test\latest.json
        %APPDATA%\IconGrid\update-test\IconGrid-v<version>-win-x64.zip

    In IconGrid: About -> Diagnostics -> "Simulate update (test feed)". The About page then offers
    the fake version; "Download and update" installs it (elevated) and restarts IconGrid.

    ASCII only (Windows PowerShell 5.1 reads a BOM-less script as ANSI).
#>
param(
    [string]$SourceDir = 'C:\IconGrid',
    [string]$Version = '0.7.0-beta.99',
    [string]$OutputRoot
)

$ErrorActionPreference = 'Stop'

if (-not (Test-Path -LiteralPath (Join-Path $SourceDir 'IconGrid.exe'))) {
    throw ("IconGrid.exe not found in " + $SourceDir + ". Pass -SourceDir <folder>.")
}

if ([string]::IsNullOrWhiteSpace($OutputRoot)) {
    $OutputRoot = Join-Path (Join-Path $env:APPDATA 'IconGrid') 'update-test'
}

$staging = Join-Path $env:TEMP ('icongrid-test-update-' + [guid]::NewGuid().ToString('N'))
$packageDir = Join-Path $staging 'package'

New-Item -ItemType Directory -Path $packageDir -Force | Out-Null
New-Item -ItemType Directory -Path $OutputRoot -Force | Out-Null

Write-Output ('Staging ' + $SourceDir + ' -> ' + $packageDir)
Copy-Item -Path (Join-Path $SourceDir '*') -Destination $packageDir -Recurse -Force

$marker = Join-Path $packageDir 'update-test-marker.txt'
@(
    'IconGrid test update package',
    ('version: ' + $Version),
    ('created: ' + (Get-Date).ToString('yyyy-MM-dd HH:mm:ss')),
    'This file only exists in a test package produced by tools\make-test-update.ps1.'
) | Set-Content -LiteralPath $marker -Encoding UTF8

$zipName = 'IconGrid-v' + $Version + '-win-x64.zip'
$zipPath = Join-Path $OutputRoot $zipName
if (Test-Path -LiteralPath $zipPath) {
    Remove-Item -LiteralPath $zipPath -Force
}

Write-Output ('Compressing -> ' + $zipPath)
Compress-Archive -Path (Join-Path $packageDir '*') -DestinationPath $zipPath -CompressionLevel Optimal -Force

$hash = (Get-FileHash -LiteralPath $zipPath -Algorithm SHA256).Hash.ToLowerInvariant()
$size = (Get-Item -LiteralPath $zipPath).Length

# JSON needs escaped backslashes in the local path.
$jsonPath = ($zipPath -replace '\\', '\\')

$feed = @"
[
  {
    "tag_name": "v$Version",
    "name": "IconGrid $Version (test feed)",
    "draft": false,
    "prerelease": true,
    "published_at": "$((Get-Date).ToUniversalTime().ToString('yyyy-MM-ddTHH:mm:ssZ'))",
    "html_url": "https://github.com/Maxithx/IconGrid/releases",
    "body": "Local test package built from $SourceDir.\n\nApplying it reinstalls the same build and adds update-test-marker.txt, which proves the update path (download, SHA256, staging, elevated apply, restart) works.",
    "assets": [
      {
        "name": "$zipName",
        "browser_download_url": "$jsonPath",
        "digest": "sha256:$hash"
      }
    ]
  }
]
"@

$feedPath = Join-Path $OutputRoot 'latest.json'
Set-Content -LiteralPath $feedPath -Value $feed -Encoding UTF8

Remove-Item -LiteralPath $staging -Recurse -Force -ErrorAction SilentlyContinue

Write-Output ''
Write-Output ('Test update ready: ' + $zipName + ' (' + [math]::Round($size / 1MB, 1) + ' MB)')
Write-Output ('sha256: ' + $hash)
Write-Output ('feed:   ' + $feedPath)
Write-Output ''
Write-Output 'Next: IconGrid -> About -> Diagnostics -> "Simulate update (test feed)".'
