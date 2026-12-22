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
$wrong=@{'X-Akiba-Admin-Key'='invalid-mvp-h2-'+[guid]::NewGuid().ToString('N')}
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
    $route='/api/v2/admin/games/1/board-gameplay'
    $null=Read-Status $route @(401,403)
    $null=Read-Status $route @(401,403) $wrong
    $null=Read-Status '/api/v2/admin/games/0/board-gameplay' @(400) $auth
    $null=Read-Status '/api/v2/admin/games/9223372036854775807/board-gameplay' @(404) $auth
    $r=Read-Status '/api/v2/admin/games' @(200) $auth
    $games=@(ConvertFrom-Json -InputObject $r.Content -AsHashtable)
    $checked=0
    foreach($game in $games) {
        $route="/api/v2/admin/games/$($game.id)/board-gameplay"
        if ($game.modeTag -eq 'ARCADE') {
            $null=Read-Status $route @(400) $auth
            continue
        }
        $r=Read-Status $route @(200) $auth
        $d=$r.Content | ConvertFrom-Json -AsHashtable
        if($d.game.id -ne $game.id -or $d.game.modeTag -ne $game.modeTag -or
           $d.game.draftRevision -ne $game.draftRevision -or
           -not $d.Contains('issues') -or -not $d.Contains('needsRebase')) {
            throw 'Contrat fonctionnel incoherent.'
        }
        if (($r.Headers['Cache-Control'] -join ',') -notmatch 'no-store') { throw 'Cache-Control no-store absent.' }
        if($null -ne $d.saved) {
            if($d.saved.idGame -ne $game.id -or $d.saved.revision -le 0 -or $d.saved.boardRevision -le 0) {throw 'Brouillon fonctionnel invalide.'}
            if(-not $d.needsRebase -and ($d.saved.idBoard -ne $d.board.id -or
                $d.saved.boardRevision -ne $d.board.revision -or $d.saved.gameRevision -ne $game.draftRevision)) {throw 'Revision incoherente.'}
        }
        $choices=Read-Status "$route/challenges?page=1" @(200) $auth
        $items=$choices.Content | ConvertFrom-Json -AsHashtable
        if($items.page -ne 1 -or $items.pageSize -ne 50 -or -not $items.Contains('entries')) {throw 'Pagination/identites epreuves H2 incoherentes.'}
        if(-not $d.Contains('bankEntries')) {throw 'Contrat banque H2 absent.'}
        if($null -ne $d.saved -and $d.saved.configuration.Contains('questionBank') -and $null -ne $d.saved.configuration.questionBank) {
            $bank=$d.saved.configuration.questionBank
            if ($bank.whenExhausted -notin @('Neutral','Repeat') -or @($bank.challengeIds | Sort-Object -Unique).Count -ne @($bank.challengeIds).Count) {throw 'Banque H2 incoherente.'}
            Write-Host "Banque du jeu #$($game.id) : $(@($bank.challengeIds).Count) epreuves"
        }
        $r=Read-Status "/api/v2/admin/games/$($game.id)/board-rules" @(200) $auth
        $rules=$r.Content | ConvertFrom-Json -AsHashtable
        if(-not $rules.Contains('gameBankCount') -or -not $rules.Contains('gameBankAvailable')) {throw 'Contrat de duel H2 absent.'}
        $null=Read-Status "$route/challenges?page=0" @(400) $auth
        $checked++
    }
    Write-Host "[PASS] MVP-H2 HTTP lecture : $checked jeux plateau controles, aucune ecriture." -ForegroundColor Green
    if($checked -eq 0) {Write-Warning 'Aucun jeu Rush/Quest actif : creer un brouillon dans Orchard pour le test fonctionnel.'}
} finally {
    $auth.Clear()
    $wrong.Clear()
    Remove-Variable secret,auth,wrong,raw,envLines,candidates -ErrorAction SilentlyContinue
}
