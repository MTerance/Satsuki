#requires -Version 7.0
[CmdletBinding()]
param([string]$Container='akiba-quiz-dev-web',[uri]$BaseUrl='http://localhost:8092')
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
if (-not $BaseUrl.IsAbsoluteUri -or -not $BaseUrl.IsLoopback -or
    $BaseUrl.Scheme -notin @('http','https') -or $BaseUrl.UserInfo -or
    $BaseUrl.Query -or $BaseUrl.Fragment -or $BaseUrl.AbsolutePath -ne '/') { throw 'URL locale racine requise.' }
$base=$BaseUrl.AbsoluteUri.TrimEnd('/')
$raw=& docker inspect $Container --format '{{json .Config.Env}}'
if ($LASTEXITCODE -ne 0) { throw 'Conteneur introuvable.' }
$envLines=@($raw | ConvertFrom-Json)
$candidates=@($envLines | Where-Object { $_ -clike 'AKIBA_ADMIN_API_KEY=*' })
if ($candidates.Count -ne 1) { throw 'Une unique variable Admin est requise.' }
$secret=($candidates[0] -split '=',2)[1]
if ([string]::IsNullOrWhiteSpace($secret)) { throw 'Cle Admin vide.' }
$auth=@{'X-Akiba-Admin-Key'=$secret}
$wrong=@{'X-Akiba-Admin-Key'='invalid-mvp-h-'+[guid]::NewGuid().ToString('N')}
function Read-Status([string]$Route,[int[]]$Expected,[hashtable]$Headers=@{}) {
    try {
        $r=Invoke-WebRequest -Uri "$base$Route" -Method Get -Headers $Headers -SkipHttpErrorCheck -MaximumRedirection 0 -NoProxy -TimeoutSec 60
    } catch { throw "Echec HTTP pour $Route." }
    if ([int]$r.StatusCode -notin $Expected) { throw "$Route : HTTP $($r.StatusCode), attendu $($Expected -join '/')" }
    Write-Host "[PASS] $Route : $($r.StatusCode)" -ForegroundColor Green
    return $r
}


try {
    $null=Read-Status '/api/health/ready' @(200)
    $route='/api/v2/admin/games/1/board-rules'
    $null=Read-Status $route @(401,403)
    $null=Read-Status $route @(401,403) $wrong
    $null=Read-Status '/api/v2/admin/games/0/board-rules' @(400) $auth
    $null=Read-Status '/api/v2/admin/games/9223372036854775807/board-rules' @(404) $auth
    $r=Read-Status '/api/v2/admin/games' @(200) $auth
    $games=@(ConvertFrom-Json -InputObject $r.Content -AsHashtable)
    $checked=0
    foreach($game in $games) {
        $route="/api/v2/admin/games/$($game.id)/board-rules"
        if ($game.modeTag -eq 'ARCADE') {
            $null=Read-Status $route @(400) $auth
            continue
        }
        $r=Read-Status $route @(200) $auth
        if (($r.Headers['Cache-Control'] -join ',') -notmatch 'no-store') { throw 'Cache-Control no-store absent.' }
        $d=$r.Content | ConvertFrom-Json -AsHashtable
        if ($d.game.id -ne $game.id -or $d.game.modeTag -ne $game.modeTag -or
            $d.game.draftRevision -ne $game.draftRevision -or
            $d.policy.version -ne 1 -or $d.policy.inventory.capacity -ne 4 -or
            $d.policy.turns.maxObjectsPerTurn -ne 1 -or $d.policy.movement.maxExtraMovesPerTurn -ne 1 -or
            $d.policy.encounters.failedInterceptionPenaltyPercent -ne 50 -or
            $d.policy.victory.sessionTimerHasPriority -ne $true -or
            -not $d.Contains('issues') -or -not $d.Contains('needsRebase') -or
            -not $d.Contains('canSave')) { throw 'Contrat H incoherent.' }
        if ($game.modeTag -eq 'AKIBA_RUSH') {
            if ($d.policy.victory.requiresFinish -or $d.policy.victory.rule -ne 'HighestScoreAtTimeLimit') {throw 'Victoire Rush incoherente.'}
            if (-not $d.needsRebase -and ($null -eq $d.configuration.rushFinale -or $null -ne $d.configuration.questProgress)) {
                throw 'Configuration Rush invalide.'
            }
        } elseif ($game.modeTag -eq 'AKIBA_QUEST') {
            if (-not $d.policy.victory.requiresFinish -or -not $d.policy.victory.arrivalCountsOnPassage) {throw 'Objectif Quest incoherent.'}
            if (-not $d.needsRebase -and ($null -ne $d.configuration.rushFinale -or $null -eq $d.configuration.questProgress)) {
                throw 'Configuration Quest invalide.'
            }
        }
        if ($null -ne $d.saved) {
            if ($d.saved.revision -le 0 -or $d.saved.schemaVersion -ne 1 -or $d.saved.idGame -ne $game.id) {
                throw 'Brouillon H invalide.'
            }
            if (-not $d.needsRebase -and ($d.saved.gameRevision -ne $game.draftRevision -or
                $d.saved.idBoard -ne $d.board.id -or $d.saved.boardRevision -ne $d.board.revision -or
                $d.saved.gameplayRevision -ne $d.gameplayRevision)) {throw 'Revision H incoherente.'}
        }
        if ($d.canSave -and ($null -eq $d.board -or $null -eq $d.gameplayRevision -or $d.game.isArchived)) {
            throw 'Edition des regles possible sans jeu et cases valides.'
        }
        Write-Host "[PASS] Jeu #$($game.id) : politique H, mode, revisions et configuration."
        $checked++
    }
    Write-Host "[PASS] MVP-H HTTP lecture, $checked jeux controles. Aucune ecriture." -ForegroundColor Green
    if($checked -eq 0) {Write-Warning 'Aucun jeu Rush/Quest actif : tester manuellement dans Orchard.'}
} finally {
    $auth.Clear()
    $wrong.Clear()
    Remove-Variable secret,auth,wrong,raw,envLines,candidates -ErrorAction SilentlyContinue
}
