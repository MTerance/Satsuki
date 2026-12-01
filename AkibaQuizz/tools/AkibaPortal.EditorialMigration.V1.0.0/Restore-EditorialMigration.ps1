# Version 1.0.0 - restores Orchard App_Data only. Explicit confirmation mandatory.
[CmdletBinding()]
param([Parameter(Mandatory=$true)][string]$BackupDirectory,[switch]$ConfirmRestore)
. "$PSScriptRoot\tools\Common.ps1"
if (-not $ConfirmRestore) { throw 'Restore replaces the complete Orchard volume. Pass -ConfirmRestore only after reading README.' }
$dir = (Resolve-Path -LiteralPath $BackupDirectory).Path
if ($dir.Contains(',')) { throw 'Backup path cannot contain a comma.' }
$m = Get-Content -LiteralPath (Join-Path $dir 'backup.json') -Raw -Encoding UTF8 | ConvertFrom-Json
if ($m.Archive -cne 'orchard-app-data.tar.gz' -or $m.Container -cne 'akiba-quiz-dev-web' -or $m.Volume -cne 'akiba-quiz-dev_orchard-data') { throw 'Backup not from expected DEV environment.' }
if ((Get-FileHash -LiteralPath (Join-Path $dir $m.Archive) -Algorithm SHA256).Hash -cne $m.SHA256) { throw 'Backup hash mismatch.' }
$volume = Get-OrchardMount $m.Container
if ($volume -cne $m.Volume) { throw 'Volume mismatch.' }
Invoke-Docker image inspect $m.HelperImage | Out-Null
# Validate archive before stopping or changing anything.
Invoke-Docker run --rm --mount "type=bind,source=$dir,target=/backup,readonly" $m.HelperImage sh -ec 'tar -tzf /backup/orchard-app-data.tar.gz >/dev/null'
$emergency = 'orchard-before-restore-'+(Get-Date -Format 'yyyyMMdd-HHmmss')+'.tar.gz'
if (Test-Path -LiteralPath (Join-Path $dir $emergency)) { throw 'Emergency archive already exists.' }
Invoke-Docker stop $m.Container | Out-Null
$modified = $false
try {
    Assert-VolumeIdle $volume
    Invoke-Docker run --rm --mount "type=volume,source=$volume,target=/source,readonly" --mount "type=bind,source=$dir,target=/backup" $m.HelperImage sh -ec 'tar -czf "/backup/$1" -C /source .; tar -tzf "/backup/$1" >/dev/null' sh $emergency
    $modified = $true
    Invoke-Docker run --rm --mount "type=volume,source=$volume,target=/target" --mount "type=bind,source=$dir,target=/backup,readonly" $m.HelperImage sh -ec 'find /target -mindepth 1 -maxdepth 1 -exec rm -rf {} +; tar -xzf /backup/orchard-app-data.tar.gz -C /target'
} catch {
    if (-not $modified) { Invoke-Docker start $m.Container | Out-Null }
    else { Write-Warning "Restore interrupted; container left stopped. Emergency archive: $emergency" }
    throw
}
Invoke-Docker start $m.Container | Out-Null
Write-Host '[OK] Orchard volume restored. Verify the portal and health endpoints.' -ForegroundColor Green
