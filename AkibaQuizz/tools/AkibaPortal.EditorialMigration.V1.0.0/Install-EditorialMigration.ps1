# Version 1.0.2 - checks + stopped-volume backup; authenticated import remains manual.
[CmdletBinding()]
param(
    [Parameter(Mandatory=$true)][string]$CurrentExport,
    [string]$Container='akiba-quiz-dev-web',
    [string]$BackupRoot='.\backups',
    [string]$HelperImage='alpine:3.22'
)
. "$PSScriptRoot\tools\Common.ps1"

# Load reference manifest - PowerShell 5.1 / 7 compatible
$parsedManifest = Get-Content `
    -LiteralPath "$PSScriptRoot\reference\inventory.json" `
    -Raw `
    -Encoding UTF8 |
    ConvertFrom-Json

$manifest = @(
    foreach ($item in $parsedManifest) {
        $item
    }
)

# Load current Orchard export
$pages = @(Get-Pages (Read-Recipe $CurrentExport))

Write-Host "========================================"
Write-Host "AKIBA PORTAL - EDITORIAL MIGRATION"
Write-Host "Version : 1.0.2"
Write-Host "========================================"

Write-Host "Reference pages : $($manifest.Count)"
Write-Host "Exported pages  : $($pages.Count)"

if ($manifest.Count -ne 15) {
    throw "Invalid reference manifest: expected 15 items, found $($manifest.Count)."
}

if ($pages.Count -ne 15) {
    throw "Invalid Orchard export: expected 15 AkibaPage items, found $($pages.Count)."
}

Write-Host "[OK] Page inventory" -ForegroundColor Green
foreach ($m in $manifest) {
    $a = @($pages | Where-Object ContentItemId -ceq $m.Id)
    if ($a.Count -ne 1) { throw "Missing or duplicate page: $($m.Key)" }
    $p = $a[0]
    if ($p.ContentItemVersionId -cne $m.OldVersion -or $p.DisplayText -cne $m.Title -or $p.TitlePart.Title -cne $m.Title -or $p.AkibaPage.PageKey.Text -cne $m.Key -or $p.AliasPart.Alias -cne $m.Alias -or $p.AutoroutePart.Path -cne $m.Path -or -not $p.Published -or -not $p.Latest -or $p.AutoroutePart.Disabled) { throw "Current export differs: $($m.Key). Do not import stale package." }
}
$archive = Join-Path $PSScriptRoot 'deployments\AkibaPortal.Editorial.Import.zip'
$expected = (Get-Content -LiteralPath "$PSScriptRoot\reference\import.sha256.txt" -Raw).Trim()
if ((Get-FileHash -LiteralPath $archive -Algorithm SHA256).Hash -cne $expected) { throw 'Import archive hash mismatch.' }
$volume = Get-OrchardMount $Container
Invoke-Docker image inspect $HelperImage | Out-Null
$backupDir = Join-Path ([IO.Path]::GetFullPath($BackupRoot)) ('AkibaEditorialBefore-'+(Get-Date -Format 'yyyyMMdd-HHmmss'))
if (Test-Path -LiteralPath $backupDir) { throw 'Backup directory already exists.' }
New-Item -ItemType Directory -Path $backupDir | Out-Null
if ($backupDir.Contains(',')) { throw 'Backup path cannot contain a comma.' }
Copy-Item -LiteralPath $CurrentExport -Destination (Join-Path $backupDir 'BeforeExport.zip')

Invoke-Docker stop $Container | Out-Null

try {

    Assert-VolumeIdle $volume

    $tar = Join-Path $backupDir "orchard-app-data.tar.gz"

    New-OrchardVolumeBackup `
        -Volume $volume `
        -Destination $tar `
        -HelperImage $HelperImage

    $file = Get-Item -LiteralPath $tar

    if ($file.Length -le 0) {
        throw "Empty backup."
    }

    $hash = (
        Get-FileHash `
            -LiteralPath $tar `
            -Algorithm SHA256
    ).Hash

    $metadata = [ordered]@{
        Version     = "1.0.2"
        Container   = $Container
        Volume      = $volume
        HelperImage = $HelperImage
        Archive     = "orchard-app-data.tar.gz"
        SHA256      = $hash
        CreatedUtc  = (Get-Date).ToUniversalTime().ToString("o")
    }

    $metadata |
        ConvertTo-Json |
        Set-Content `
            -LiteralPath (Join-Path $backupDir "backup.json") `
            -Encoding UTF8

    Write-Host "[OK] Backup metadata created" `
        -ForegroundColor Green

    Write-Host "SHA256 : $hash"

}
finally {

    Write-Host "[INFO] Restarting Orchard container"

    Invoke-Docker start $Container | Out-Null
}

Write-Host "[OK] Backup: $backupDir" -ForegroundColor Green
Write-Host "Import only this archive via Tools > Deployments > Package Import:"
Write-Host $archive
Write-Host 'No automatic import performed. Follow README and run Test-EditorialMigration.ps1 afterwards.'
