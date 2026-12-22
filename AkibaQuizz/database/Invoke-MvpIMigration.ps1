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
$sqlFile = (Resolve-Path -LiteralPath (Join-Path $root 'database/migrations/011_MvpI_GamePublications.sql')).Path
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
    if ((Invoke-ReadSql $Path "SELECT count(*) FROM SchemaMigrations WHERE Id='MVP-I-001';") -ne '1') {
        throw 'Migration non enregistree.'
    }
    if ((Invoke-ReadSql $Path "SELECT (SELECT count(*) FROM PublishedGameVersions)+(SELECT count(*) FROM PublishedGameAssets)+(SELECT count(*) FROM PublishedAssetBlobs);") -ne '0') {
        throw 'Des publications ont ete creees pendant la migration.'
    }
}
# JSON arrays retain field boundaries and distinguish NULL from empty strings.
# Capture all historical rows, not just row counts.
$legacyQueries = @(
    'SELECT * FROM Games ORDER BY Id;'
    'SELECT * FROM GameDraftConfigurations ORDER BY IdGame;'
    'SELECT * FROM GameModes ORDER BY Id;'
    "SELECT * FROM SchemaMigrations WHERE Id<>'MVP-I-001' ORDER BY Id;"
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
    'SELECT * FROM ChallengeTypes ORDER BY Code;'
    'SELECT * FROM ChallengeTypeModes ORDER BY TypeCode,IdGameMode;'
    'SELECT * FROM Challenges ORDER BY Id;'
    'SELECT * FROM ChallengeModes ORDER BY IdChallenge,IdGameMode;'
    'SELECT * FROM StageDecorations ORDER BY Id;'
    'SELECT * FROM StageCaptures ORDER BY Id;'
    'SELECT Sha256,WidthPx,HeightPx,hex(Png) AS PngHex FROM StageMapImages ORDER BY Sha256;'
    'SELECT * FROM StageGeometryRevisions ORDER BY Id;'
    'SELECT * FROM StageGeometrySurfaces ORDER BY IdGeometry,SurfaceId;'
    'SELECT * FROM StageGeometryConnections ORDER BY IdGeometry,ConnectionId;'
    'SELECT * FROM BoardLayouts ORDER BY Id;'
    'SELECT * FROM BoardLayoutCells ORDER BY IdBoard,CellId;'
    'SELECT * FROM BoardLayoutLinks ORDER BY IdBoard,LinkId;'
    'SELECT * FROM BoardLayoutLinkSteps ORDER BY IdBoard,LinkId,Position;'
    'SELECT * FROM BoardLayoutGrids ORDER BY IdBoard,SurfaceId;'
    'SELECT * FROM BoardGameplayDrafts ORDER BY IdGame;'
    'SELECT * FROM BoardMechanics ORDER BY Code;'
    'SELECT * FROM BoardMechanicRevisions ORDER BY Code,Revision;'
    'SELECT * FROM BoardRuleDrafts ORDER BY IdGame;'
    'SELECT * FROM AuditEvents ORDER BY Id;' 
    "SELECT COALESCE((SELECT seq FROM sqlite_sequence WHERE name='AuditEvents'),0) AS AuditSequence;"
    "SELECT name,seq FROM sqlite_sequence WHERE name<>'AuditEvents' ORDER BY name;"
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

# Require all previous migrations and an untouched I schema.
if ((Invoke-ReadSql $db "SELECT count(*) FROM SchemaMigrations WHERE Id IN ('MVP-A-001','MVP-B-001','MVP-E-001','MVP-F1-001','MVP-F3-001','MVP-F4-001','MVP-F5-001','MVP-F6-001','MVP-G-001','MVP-H-001');") -ne '10') {
    throw 'Migrations MVP-A a MVP-H requises.'
}
if ((Invoke-ReadSql $db "SELECT count(*) FROM sqlite_master WHERE name IN ('PublishedGameVersions','PublishedGameAssets','PublishedAssetBlobs');") -ne '0' -or
    (Invoke-ReadSql $db "SELECT count(*) FROM SchemaMigrations WHERE Id='MVP-I-001';") -ne '0') {
    throw 'Schema I deja modifie : ne pas reappliquer automatiquement MVP-I-001.'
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

$dir = Join-Path $root ('backups/MVP-I-' + $Action + '-' + (Get-Date -Format 'yyyyMMdd-HHmmss-fff'))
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
    Write-Host 'Demarrer UNIQUEMENT la nouvelle image MVP-I.'
} else {
    Write-Host '[PASS] Base reelle non modifiee par ce script.' -ForegroundColor Green
}
Get-FileHash -LiteralPath $backup -Algorithm SHA256 | Format-List
Write-Host "Sauvegarde : $backup"
