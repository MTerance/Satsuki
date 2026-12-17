#requires -Version 7.0
[CmdletBinding()]
param(
    [switch]$Diagnostic,
    [switch]$Automatic,
    [string]$Destination,
    [ValidatePattern('^[A-Za-z0-9_-]{1,60}$')][string]$Reason = 'Manual',
    [switch]$IncludeImage
)
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false
$Version = '1.0.0-rc1'
$Root = $PSScriptRoot
$Container = 'akiba-quiz-dev-web'
$Orchard = 'akiba-quiz-dev_orchard-data'
$Keys = 'akiba-quiz-dev_aspnet-keys'
$Helper = 'alpine:3.22'
$StartedUtc = [DateTime]::UtcNow
$Partial = $null
$Stopped = $false

function D {
    & docker @args
    if ($LASTEXITCODE -ne 0) { throw "Docker failed (exit $LASTEXITCODE): $($args[0])" }
}
function Sql {
    & sqlite3 -batch -bail -list -noheader @args
    if ($LASTEXITCODE -ne 0) { throw "SQLite failed (exit $LASTEXITCODE)." }
}
function Assert-True([bool]$Condition, [string]$Message) {
    if (-not $Condition) { throw $Message }
}
function Check-Db([string]$Path) {
    Assert-True (Test-Path -LiteralPath $Path -PathType Leaf) "Missing database: $Path"
    Assert-True ((Get-Item -LiteralPath $Path).Length -gt 0) "Empty database: $Path"
    $i = @(Sql -readonly $Path 'PRAGMA integrity_check;')
    Assert-True ($i.Count -eq 1 -and $i[0] -ceq 'ok') "SQLite integrity failure: $Path"
    $f = @(Sql -readonly $Path 'PRAGMA foreign_key_check;')
    Assert-True ($f.Count -eq 0) "SQLite foreign key failure: $Path"
    Write-Host "[PASS] SQLite: $(Split-Path -Leaf $Path)"
}
function Normalize-HostPath([string]$Path) {
    $p = $Path.Replace('\','/')
    if ($p -match '^/(?:run/desktop/mnt/host|host_mnt|mnt)/([A-Za-z])/(.*)$') {
        $p = "$($Matches[1]):/$($Matches[2])"
    }
    return [IO.Path]::GetFullPath($p).TrimEnd([char[]]'\/')
}
function Is-Within([string]$Path,[string]$Parent) {
    $p = $Parent.TrimEnd([char[]]'\/')
    return ($Path -ieq $p -or $Path.StartsWith($p + [IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase))
}
function Write-Json([object]$Value,[string]$Path) {
    $Value | ConvertTo-Json -Depth 20 | Set-Content -LiteralPath $Path -Encoding utf8
}
function Check-Health([string]$Id) {
    $deadline = [DateTime]::UtcNow.AddSeconds(120)
    do {
        $s = D inspect $Id --format '{{.State.Health.Status}}'
        if ($s -eq 'healthy') { return }
        Start-Sleep -Seconds 2
    } while ([DateTime]::UtcNow -lt $deadline)
    throw 'Healthcheck did not become healthy. Inspect the service; do not reset Orchard.'
}

Push-Location -LiteralPath $Root
try {
    Assert-True ($IsWindows) 'This release targets Windows / Docker Desktop only.'
    Get-Command docker, sqlite3, icacls.exe -ErrorAction Stop | Out-Null
    $Root = (Resolve-Path -LiteralPath $Root).Path
    $DataDir = (Resolve-Path -LiteralPath (Join-Path $Root 'data')).Path
    $MediaDir = (Resolve-Path -LiteralPath (Join-Path $Root 'persistence/media')).Path
    foreach ($f in @('compose.yaml','compose.healthtest.yaml','Dockerfile','deployments/RST17/AkibaPortal.Restoration.zip','data/Quizz.db')) {
        Assert-True (Test-Path -LiteralPath (Join-Path $Root $f) -PathType Leaf) "Missing required file: $f"
    }
    D compose config --quiet
    $ids = @(D compose ps -a -q web)
    Assert-True ($ids.Count -eq 1) 'Exactly one compose web container is required.'
    $Id = (D inspect $ids[0] --format '{{.Id}}')
    $ci = (D inspect $Id | Out-String | ConvertFrom-Json)[0]
    Assert-True ($ci.Name -eq "/$Container") 'Unexpected container name.'
    Assert-True ($ci.State.Running -and $ci.State.Health.Status -eq 'healthy') 'Service must be running and healthy before backup.'
    $imageId = [string]$ci.Image
    $imageRef = [string]$ci.Config.Image
    $tagId = D image inspect $imageRef --format '{{.Id}}'
    Assert-True ($tagId -eq $imageId) 'Image tag and running image differ.'
    D image inspect $Helper --format '{{.Id}}' | Out-Null
    $mounts = @($ci.Mounts)
    Assert-True ($mounts.Count -eq 5) 'Unexpected mount count; review backup scope.'
    $expected = @(
        @{Target='/app/App_Data';Type='volume';Source=$Orchard},
        @{Target='/root/.aspnet/DataProtection-Keys';Type='volume';Source=$Keys},
        @{Target='/app/MediaCache';Type='volume';Source='akiba-quiz-dev_media-cache'},
        @{Target='/app/QuizData';Type='bind';Source=$DataDir},
        @{Target='/app/App_Data/Sites/Default/Media';Type='bind';Source=$MediaDir}
    )
    foreach ($e in $expected) {
        $m = @($mounts | Where-Object Destination -ceq $e.Target)
        Assert-True ($m.Count -eq 1 -and $m[0].Type -eq $e.Type -and $m[0].RW) "Unexpected mount: $($e.Target)"
        if ($e.Type -eq 'volume') {
            Assert-True ($m[0].Name -eq $e.Source) "Unexpected volume: $($e.Target)"
            D volume inspect $e.Source --format '{{.Name}}' | Out-Null
        } else {
            Assert-True ((Normalize-HostPath $m[0].Source) -ieq (Normalize-HostPath $e.Source)) "Unexpected host source: $($e.Target)"
        }
    }
    $cfg = D compose config --format json | Out-String | ConvertFrom-Json
    Assert-True ($cfg.volumes.'orchard-data'.external -eq $true -and $cfg.volumes.'orchard-data'.name -eq $Orchard) 'Orchard volume is not the expected external volume.'
    Assert-True ($cfg.volumes.'aspnet-keys'.external -eq $true -and $cfg.volumes.'aspnet-keys'.name -eq $Keys) 'Key volume is not the expected external volume.'
    Assert-True ($cfg.services.web.image -eq $imageRef) 'Compose image differs from the running container.'
    $configured = @($cfg.services.web.volumes)
    Assert-True ($configured.Count -eq 5) 'Compose mount count differs from the running container.'
    foreach ($e in $expected) {
        $c = @($configured | Where-Object target -ceq $e.Target)
        Assert-True ($c.Count -eq 1 -and $c[0].type -eq $e.Type -and -not $c[0].read_only) "Compose mount differs: $($e.Target)"
        if ($e.Type -eq 'volume') {
            $declared = $cfg.volumes.PSObject.Properties[[string]$c[0].source].Value
            Assert-True ($declared.name -eq $e.Source) "Compose volume differs: $($e.Target)"
        } else {
            Assert-True ((Normalize-HostPath $c[0].source) -ieq (Normalize-HostPath $e.Source)) "Compose host path differs: $($e.Target)"
        }
    }
    $cfg = $null # never serialize resolved environment or inspect object
    D exec $Id sh -c 'set -eu; test -s /app/App_Data/Sites/Default/OrchardCore.db; test -s /app/App_Data/tenants.json; test -n "$(find /app/App_Data/Sites/Default/DataProtection-Keys -type f -name "*.xml")"; test -n "$(find /root/.aspnet/DataProtection-Keys -type f -name "*.xml")"' | Out-Null
    Write-Host '[PASS] Container, image, critical mounts and key directories.'
    if ($Diagnostic) { Write-Host 'Diagnostic only: no backup or service interruption.'; return }
    if (-not $Destination) {
        $kind = if ($Automatic) { 'automatic' } else { 'manual' }
        $Destination = Join-Path $Root "backups/$kind"
    }
    $Destination = [IO.Path]::GetFullPath($Destination)
    Assert-True (-not (Is-Within $Root $Destination)) 'Backup destination cannot contain the project root.'
    if (Is-Within $Destination $Root) {
        Assert-True (Is-Within $Destination (Join-Path $Root 'backups')) 'Inside the project, only backups/ is allowed.'
    }
    Assert-True ($Destination -notmatch '[,\"]') 'Destination cannot contain commas or double quotes (Docker mount syntax).'
    if (-not $Automatic) {
        Write-Host 'Close other SQLite editors and stop external writers/uploads. The web service will be stopped temporarily.'
        if ((Read-Host 'Type BACKUP to continue') -cne 'BACKUP') { Write-Host 'Cancelled.'; return }
    }
    New-Item -ItemType Directory -Path $Destination -Force | Out-Null
    $name = 'AkibaQuizz-' + (Get-Date -Format 'yyyyMMdd-HHmmss-fff') + '-' + $Reason
    $Final = Join-Path $Destination $name
    $Partial = "$Final.partial"
    Assert-True (-not (Test-Path -LiteralPath $Final) -and -not (Test-Path -LiteralPath $Partial)) 'Backup already exists.'
    New-Item -ItemType Directory -Path $Partial | Out-Null
    $sid = [Security.Principal.WindowsIdentity]::GetCurrent().User.Value
    & icacls.exe $Partial /inheritance:r /grant:r "*${sid}:(OI)(CI)F" '*S-1-5-18:(OI)(CI)F' | Out-Null
    Assert-True ($LASTEXITCODE -eq 0) 'Could not protect backup directory with Windows ACLs.'
    foreach ($dir in @('databases','orchard','media','security','configuration','verification')) {
        New-Item -ItemType Directory -Path (Join-Path $Partial $dir) | Out-Null
    }
    foreach ($f in @('compose.yaml','compose.healthtest.yaml','Dockerfile','.dockerignore','.gitignore','Backup-AkibaQuizz.ps1','Reset-Orchard.ps1')) {
        if (Test-Path -LiteralPath (Join-Path $Root $f) -PathType Leaf) {
            Copy-Item -LiteralPath (Join-Path $Root $f) -Destination (Join-Path $Partial 'configuration')
        }
    }
    $envFiles = @(Get-ChildItem -LiteralPath $Root -File -Force | Where-Object { $_.Name -eq '.env' -or $_.Name -like '.env.*' })
    foreach ($f in $envFiles) { Copy-Item -LiteralPath $f.FullName -Destination (Join-Path $Partial 'configuration') }
    Copy-Item -LiteralPath (Join-Path $Root 'deployments') -Destination $Partial -Recurse
    Write-Json ([ordered]@{Reference=$imageRef;Id=$imageId;Helper=$Helper;Platform=$ci.Platform}) (Join-Path $Partial 'configuration/image-metadata.json')
    if ($IncludeImage) { D image save -o (Join-Path $Partial 'configuration/image.tar') $imageRef }
    if ($envFiles.Count -eq 0) { Write-Warning 'No root .env file found.' }
    Write-Warning 'Secrets provided by the external process environment are not captured. Keep a separate protected copy.'
    # Stop only the verified container. No compose up, volume creation, or deletion.
    $Stopped = $true
    D stop $Id | Out-Null
    $state = D inspect $Id --format '{{.State.Running}}|{{.State.ExitCode}}'
    Assert-True ($state -eq 'false|0') 'Web did not stop cleanly.'
    # Refuse unknown data files rather than silently omit them. Current data layout is flat.
    $dataEntries = @(Get-ChildItem -LiteralPath $DataDir -Force)
    $dbs = @($dataEntries | Where-Object { -not $_.PSIsContainer -and $_.Extension -ieq '.db' })
    foreach ($f in $dataEntries) {
        Assert-True (-not $f.PSIsContainer -and $f.Name -match '(?i)\.db(?:-wal|-shm|-journal)?$' -and -not ($f.Attributes -band [IO.FileAttributes]::ReparsePoint)) "Unsupported data entry: $($f.Name)"
        if ($f.Extension -ine '.db') {
            Assert-True (($f.Name -replace '(?i)-(wal|shm|journal)$','') -in $dbs.Name) "Orphan SQLite sidecar: $($f.Name)"
        }
    }
    Assert-True ('Quizz.db' -in $dbs.Name) 'Quizz.db is missing.'
    foreach ($db in $dbs) {
        $out = Join-Path (Join-Path $Partial 'databases') $db.Name
        $sqlitePath = $out.Replace('\','/')
        Sql -readonly $db.FullName ".backup `"$sqlitePath`"" | Out-Null
        Check-Db $out
    }
    $archiveCommand = @'
set -eu
set -o pipefail
for d in /orchard /media /keys; do
  test -d "$d"
  test -z "$(find "$d" -type l)"
done
test -s /orchard/Sites/Default/OrchardCore.db
test -s /orchard/tenants.json
test -n "$(find /orchard/Sites/Default/DataProtection-Keys -type f -name '*.xml')"
test -n "$(find /keys -type f -name '*.xml')"
# Media in the parent volume is obsolete; archive the active bind separately.
# Build the archive from explicit top-level and tenant entries rather than
# relying on tar --exclude (not available in every BusyBox build).
# Preserve metadata for files and directories that are actually archived.
(
  cd /orchard
  set --
  for p in ./* ./.[!.]* ./..?*; do
    test -e "$p" || continue
    test "$p" != ./Sites || continue
    set -- "$@" "$p"
  done
  for p in ./Sites/* ./Sites/.[!.]* ./Sites/..?*; do
    test -e "$p" || continue
    test "$p" = ./Sites/Default || { echo "Unexpected tenant in Sites" >&2; exit 1; }
  done
  for p in ./Sites/Default/* ./Sites/Default/.[!.]* ./Sites/Default/..?*; do
    test -e "$p" || continue
    test "$p" != ./Sites/Default/Media || continue
    set -- "$@" "$p"
  done
  tar -czf /backup/orchard/App_Data.tar.gz "$@"
)
tar -tzf /backup/orchard/App_Data.tar.gz > /backup/orchard/inventory.txt
if grep -E '^\./Sites/Default/Media(/|$)' /backup/orchard/inventory.txt; then exit 1; fi
tar -czf /backup/media/originals.tar.gz -C /media .
tar -tzf /backup/media/originals.tar.gz > /backup/media/inventory.txt
tar -czf /backup/security/AspNet-DataProtection-Keys.tar.gz -C /keys .
tar -tzf /backup/security/AspNet-DataProtection-Keys.tar.gz > /backup/security/inventory.txt
# Extract the archived Orchard DB and possible SQLite sidecars for verification.
mkdir -p /tmp/orchard-check
tar -xzf /backup/orchard/App_Data.tar.gz -C /tmp/orchard-check
for f in /tmp/orchard-check/Sites/Default/OrchardCore.db*; do
  test -f "$f"
  cp "$f" /backup/verification/
done
# Compare active media bytes with the archive, one file manifest per tree.
mkdir -p /tmp/media-check
tar -xzf /backup/media/originals.tar.gz -C /tmp/media-check
(cd /media; find . -type f -exec sha256sum {} \; | sort) > /tmp/media-source.sha256
(cd /tmp/media-check; find . -type f -exec sha256sum {} \; | sort) > /tmp/media-archive.sha256
cmp /tmp/media-source.sha256 /tmp/media-archive.sha256
cp /tmp/media-source.sha256 /backup/media/files.sha256
mkdir -p /tmp/keys-check
tar -xzf /backup/security/AspNet-DataProtection-Keys.tar.gz -C /tmp/keys-check
(cd /keys; find . -type f -exec sha256sum {} \; | sort) > /tmp/keys-source.sha256
(cd /tmp/keys-check; find . -type f -exec sha256sum {} \; | sort) > /tmp/keys-archive.sha256
cmp /tmp/keys-source.sha256 /tmp/keys-archive.sha256
cp /tmp/keys-source.sha256 /backup/security/files.sha256
'@
    D run --rm --pull never --network none `
        --mount "type=volume,source=$Orchard,target=/orchard,readonly" `
        --mount "type=bind,source=$MediaDir,target=/media,readonly" `
        --mount "type=volume,source=$Keys,target=/keys,readonly" `
        --mount "type=bind,source=$Partial,target=/backup" `
        $Helper sh -c ($archiveCommand -replace "`r",'')
    Check-Db (Join-Path $Partial 'verification/OrchardCore.db')
    Remove-Item -LiteralPath (Join-Path $Partial 'verification') -Recurse -Force
    Write-Host '[PASS] Orchard archive, active media and ASP.NET keys.'
    D start $Id | Out-Null
    Check-Health $Id
    $Stopped = $false
    Write-Host '[PASS] Original web container healthy.'
    $report = [ordered]@{
        FormatVersion=1; ScriptVersion=$Version; Status='VerifiedBackup'; Reason=$Reason
        StartedUtc=$StartedUtc.ToString('o'); FinishedUtc=[DateTime]::UtcNow.ToString('o')
        ContainerId=$Id; ImageId=$imageId; ImageIncluded=[bool]$IncludeImage
        DatabaseNames=@($dbs.Name); OrchardMediaExcluded=$true; ActiveMediaArchived=$true
        SQLiteIntegrity='PASS'; ForeignKeys='PASS'; MediaArchiveHashes='PASS'; AspNetKeyArchiveHashes='PASS'; HealthAfterBackup='healthy'
        RootEnvFiles=@($envFiles.Name); ExternalEnvironmentCaptured=$false; SourcesCaptured=$false
        RestoreTested=$false; EncryptionConfiguredByScript=$false
    }
    Write-Json $report (Join-Path $Partial 'backup-report.json')
    $entries = @(Get-ChildItem -LiteralPath $Partial -File -Recurse -Force | Sort-Object FullName | ForEach-Object {
        [ordered]@{Path=$_.FullName.Substring($Partial.Length+1).Replace('\','/');Length=$_.Length;SHA256=(Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash}
    })
    Write-Json ([ordered]@{FormatVersion=1;Files=$entries}) (Join-Path $Partial 'manifest.json')
    $entries | ForEach-Object { "$($_.SHA256.ToLowerInvariant())  $($_.Path)" } | Set-Content -LiteralPath (Join-Path $Partial 'checksums.sha256') -Encoding utf8
    foreach ($e in $entries) {
        $p = Join-Path $Partial $e.Path
        Assert-True ((Get-Item -LiteralPath $p).Length -eq $e.Length -and (Get-FileHash -LiteralPath $p -Algorithm SHA256).Hash -eq $e.SHA256) "Manifest verification failed: $($e.Path)"
    }
    Move-Item -LiteralPath $Partial -Destination $Final
    $Partial = $null
    Write-Host "[PASS] Verified backup: $Final" -ForegroundColor Green
    Write-Host "Manifest entries: $($entries.Count)"
    Write-Host 'Restore test not yet performed. Keep an encrypted independent copy.'
}
catch {
    Write-Warning 'Backup not qualified. Do not use a .partial directory as a validated backup.'
    if ($Partial) { Write-Warning "Partial directory: $Partial" }
    throw
}
finally {
    try {
        if ($Stopped) {
            Write-Warning 'Attempting to restart the original web container after failure.'
            D start $Id | Out-Null
            Check-Health $Id
            Write-Host '[PASS] Original service restarted.'
        }
    } finally { Pop-Location }
}
