#requires -Version 7.0
[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [string]$ProjectRoot,
    [ValidateSet('Test','Apply')]
    [string]$Action = 'Test'
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$root = (Resolve-Path -LiteralPath $ProjectRoot).Path
$db = (Resolve-Path -LiteralPath (Join-Path $root 'data/Quizz.db')).Path
$sqlFile = (Resolve-Path -LiteralPath (Join-Path $root 'database/migrations/002_MvpB_GameDraftConfigurations.sql')).Path
$null = Get-Command sqlite3 -ErrorAction Stop
if ($db -match '["\r\n]') { throw 'Chemin SQLite incompatible avec cette procedure.' }

function Invoke-ReadSql([string]$Path,[string]$Sql) {
    $result = & sqlite3 -batch -bail -readonly -list -noheader $Path $Sql
    if ($LASTEXITCODE -ne 0) { throw "Lecture SQLite en echec : $Path" }
    return ($result -join "`n")
}
function Assert-Integrity([string]$Path) {
    if ((Invoke-ReadSql $Path 'PRAGMA integrity_check;') -ne 'ok' -or
        (Invoke-ReadSql $Path 'PRAGMA foreign_key_check;') -ne '') {
        throw "Integrite invalide : $Path"
    }
}
function Save-SqliteBackup([string]$From,[string]$To) {
    $safe = $To.Replace([char]92,[char]47)
    if ($safe -match '["\r\n]') { throw 'Chemin de sauvegarde incompatible.' }
    & sqlite3 -batch -bail -readonly $From ".backup `"$safe`""
    if ($LASTEXITCODE -ne 0 -or -not (Test-Path -LiteralPath $To -PathType Leaf)) {
        throw 'Echec de la sauvegarde SQLite.'
    }
    Assert-Integrity $To
}
function Invoke-Migration([string]$Path) {
    Get-Content -LiteralPath $sqlFile -Raw | & sqlite3 -batch -bail $Path
    if ($LASTEXITCODE -ne 0) { throw "Migration interrompue : $Path" }
    Assert-Integrity $Path
    if ((Invoke-ReadSql $Path "SELECT count(*) FROM SchemaMigrations WHERE Id='MVP-B-001';") -ne '1') {
        throw 'Migration non enregistree.'
    }
    if ((Invoke-ReadSql $Path "SELECT count(*) FROM GameModes WHERE Tag IN ('ARCADE','AKIBA_RUSH','AKIBA_QUEST');") -ne '3') {
        throw 'Referentiel incomplet.'
    }
    if ((Invoke-ReadSql $Path "SELECT count(*) FROM Games g LEFT JOIN GameDraftConfigurations d ON d.IdGame=g.Id WHERE d.IdGame IS NULL OR d.SchemaVersion<>1 OR d.ModeJson IS NOT NULL OR d.LegacyCompatible<>1;") -ne '0') {
        throw 'Rattachement historique non conforme.'
    }
}
# JSON arrays retain field boundaries and distinguish NULL from empty strings.
# Capture all historical rows, not just row counts.
$legacyQueries = @(
    'SELECT * FROM Games ORDER BY Id;'
    'SELECT * FROM GameModes ORDER BY Id;'
    "SELECT * FROM SchemaMigrations WHERE Id<>'MVP-B-001' ORDER BY Id;"
    'SELECT * FROM GameRounds ORDER BY Id;'
    'SELECT * FROM RoundQuestions ORDER BY Id;'
    'SELECT * FROM QuestionsAnswers ORDER BY Id;'
    'SELECT * FROM QCMQuestion ORDER BY Id;'
    'SELECT * FROM QCMAnswer ORDER BY Id;'
    'SELECT * FROM QCMQuizz ORDER BY Id;'
    'SELECT * FROM Categories ORDER BY Id;'
    'SELECT * FROM Tags ORDER BY Id;'
    'SELECT * FROM TagQuizz ORDER BY Id;'
    'SELECT * FROM TypeMedia ORDER BY Id;'
    'SELECT * FROM Medias ORDER BY Id;'
    'SELECT * FROM MediaQuizz ORDER BY Id;'
    'SELECT * FROM AuditEvents ORDER BY Id;'
)
function Get-LegacyDigest([string]$Path) {
    $hash = [Security.Cryptography.IncrementalHash]::CreateHash([Security.Cryptography.HashAlgorithmName]::SHA256)
    try {
        foreach ($query in $legacyQueries) {
            $lines = & sqlite3 -batch -bail -readonly -json $Path $query
            if ($LASTEXITCODE -ne 0) { throw "Lecture de controle en echec : $query" }
            $hash.AppendData([Text.Encoding]::UTF8.GetBytes("$query`n$($lines -join "`n")`n"))
        }
        return [Convert]::ToHexString($hash.GetHashAndReset())
    } finally { $hash.Dispose() }
}

# Require the qualified MVP-A schema, reject retries and unexpected data.
if ((Invoke-ReadSql $db "SELECT count(*) FROM SchemaMigrations WHERE Id='MVP-A-001';") -ne '1') {
    throw 'MVP-A-001 non appliquee.'
}
if ((Invoke-ReadSql $db "SELECT count(*) FROM sqlite_master WHERE type='table' AND name='GameDraftConfigurations';") -ne '0' -or
    (Invoke-ReadSql $db "SELECT count(*) FROM SchemaMigrations WHERE Id='MVP-B-001';") -ne '0') {
    throw 'Schema B deja modifie : ne pas reappliquer automatiquement MVP-B-001.'
}
if ($Action -eq 'Apply') {
    Push-Location $root
    try {
        $running = & docker compose ps --status running -q web
        if ($LASTEXITCODE -ne 0) { throw 'Impossible de verifier Docker Compose.' }
        if ($running) { throw 'Arreter web avec docker compose stop web avant Apply.' }
    } finally { Pop-Location }
    Write-Host 'Fermer les editeurs SQLite et tout processus externe ecrivant dans Quizz.db.'
    if ((Read-Host 'Saisir APPLY pour autoriser la migration de la base reelle') -cne 'APPLY') {
        throw 'Migration annulee.'
    }
}

$dir = Join-Path $root ('backups/MVP-B-' + $Action + '-' + (Get-Date -Format 'yyyyMMdd-HHmmss-fff'))
New-Item -ItemType Directory -Path $dir | Out-Null
if ($IsWindows) {
    $sid = [Security.Principal.WindowsIdentity]::GetCurrent().User.Value
    & icacls.exe $dir /inheritance:r /grant:r "*${sid}:(OI)(CI)F" '*S-1-5-18:(OI)(CI)F'
    if ($LASTEXITCODE -ne 0) { throw 'Impossible de proteger le dossier de sauvegarde.' }
}
$backup = Join-Path $dir 'Quizz.before.db'
$trial = Join-Path $dir 'Quizz.trial.db'
Save-SqliteBackup $db $backup
$baseline = Get-LegacyDigest $backup
Copy-Item -LiteralPath $backup -Destination $trial
Invoke-Migration $trial
if ((Get-LegacyDigest $trial) -ne $baseline) {
    throw 'Les donnees historiques ont change sur la copie de test. Ne pas deployer.'
}
Write-Host "[PASS] Migration qualifiee sur copie : $trial" -ForegroundColor Green

if ($Action -eq 'Apply') {
    Assert-Integrity $db
    if ((Get-LegacyDigest $db) -ne $baseline) {
        throw 'La base reelle a change depuis la sauvegarde. Ne pas deployer.'
    }
    Invoke-Migration $db
    if ((Get-LegacyDigest $db) -ne $baseline) {
        throw "Controle apres migration en echec ! Garder web arrete. Sauvegarde : $backup"
    }
    Write-Host '[PASS] Base reelle migree. Donnees historiques identiques.' -ForegroundColor Green
    Write-Host 'Demarrer UNIQUEMENT la nouvelle image MVP-B.'
} else {
    Write-Host '[PASS] Base reelle non modifiee par ce script.' -ForegroundColor Green
}
Get-FileHash -LiteralPath $backup -Algorithm SHA256 | Format-List
Write-Host "Sauvegarde : $backup"
