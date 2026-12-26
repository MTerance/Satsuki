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
$wrong=@{'X-Akiba-Admin-Key'='invalid-mvp-g-'+[guid]::NewGuid().ToString('N')}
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
    $route='/api/v2/admin/board-mechanics'
    $null=Read-Status $route @(401,403)
    $null=Read-Status $route @(401,403) $wrong
    $r=Read-Status "${route}?includeArchived=true" @(200) $auth
    if (($r.Headers['Cache-Control'] -join ',') -notmatch 'no-store') { throw 'Cache-Control no-store absent.' }
    $d=$r.Content | ConvertFrom-Json -AsHashtable
    if (@($d.types).Count -ne 29) { throw 'Types de mecanique incomplets.' }
    foreach($kind in @('Object','Bonus','Malus','Event')) {
        $expected = switch($kind) { 'Object' {9} 'Bonus' {2} 'Malus' {4} 'Event' {14} }
        if (@($d.items | Where-Object { $_.kind -eq $kind }).Count -lt $expected) { throw "Catalogue $kind incomplet." }
    }
    foreach($code in @('CADEAU_MOMO','RASSEMBLEMENT','INVASION_BONUS','RENOUVELLEMENT','CASE_EXCEPTIONNELLE','GRAND_QUIZ',
      'GRANDE_ENCHERE','DUEL_CHAMPIONS','DEFI_OUTSIDERS','DEFI_REIKA','CHOIX_SATSUKI','SURPRISE_MOMO','ROULETTE_EVENEMENTIELLE','INTERVENTION_GM')) {
        if ($code -notin @($d.items | ForEach-Object { $_.code })) { throw "Evenement absent : $code" }
    }
    $bonus=Read-Status "$route/BONUS_POINTS" @(200) $auth
    $b=$bonus.Content | ConvertFrom-Json -AsHashtable
    if ($b.code -ne 'BONUS_POINTS' -or $b.kind -ne 'Bonus' -or $b.revision -le 0) { throw 'Bonus incoherent.' }
    $history=Read-Status "$route/BONUS_POINTS/history" @(200) $auth
    $rows=@(ConvertFrom-Json -InputObject $history.Content -AsHashtable)
    if ($rows.Count -lt 1 -or $rows[0].revision -ne $b.revision) { throw 'Historique incomplet.' }
    $r=Read-Status "${route}?kind=Event&mode=AKIBA_RUSH" @(200) $auth
    $events=$r.Content | ConvertFrom-Json -AsHashtable
    if (@($events.items | Where-Object { $_.kind -ne 'Event' -or 'AKIBA_RUSH' -notin $_.configuration.modeTags -or $_.isArchived }).Count -ne 0) {throw 'Filtre modes incoherent.'}
    $null=Read-Status "${route}?mode=ARCADE" @(400) $auth
    $null=Read-Status "${route}?kind=UNKNOWN" @(400) $auth
    $null=Read-Status "$route/MVP_G_ABSENT_987654" @(404) $auth
    Write-Host '[PASS] MVP-G HTTP lecture : catalogue, 29 types, 14 evenements, historique, filtres et securite. Aucune ecriture.' -ForegroundColor Green
} finally {
    $auth.Clear()
    $wrong.Clear()
    Remove-Variable secret,auth,wrong,raw,envLines,candidates -ErrorAction SilentlyContinue
}
