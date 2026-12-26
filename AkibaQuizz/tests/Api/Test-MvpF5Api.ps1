#requires -Version 7.0
[CmdletBinding()]
param([string]$Container='akiba-quiz-dev-web',[uri]$BaseUrl='http://localhost:8092',[long]$BoardId=0)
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
$wrong=@{'X-Akiba-Admin-Key'='invalid-mvp-f5-'+[guid]::NewGuid().ToString('N')}
function Read-Status([string]$Route,[int[]]$Expected,[hashtable]$Headers=@{}) {
    try {
        $r=Invoke-WebRequest -Uri "$base$Route" -Method Get -Headers $Headers -SkipHttpErrorCheck -MaximumRedirection 0 -NoProxy -TimeoutSec 60
    } catch { throw "Echec HTTP pour $Route." }
    if ([int]$r.StatusCode -notin $Expected) { throw "$Route : HTTP $($r.StatusCode), attendu $($Expected -join '/')" }
    Write-Host "[PASS] $Route : $($r.StatusCode)" -ForegroundColor Green
    return $r
}
function Check-Board([long]$Id) {
    $r=Read-Status "/api/v2/admin/board-layouts/$Id" @(200) $auth
    $d=$r.Content | ConvertFrom-Json -AsHashtable
    if ($d.draft.board.id -ne $Id -or $d.draft.board.idGeometry -ne $d.geometry.geometry.id -or
        $d.draft.board.idCapture -ne $d.capture.capture.id -or $d.draft.board.revision -le 0 -or
        $d.draft.board.cellCount -ne @($d.draft.cells).Count) { throw 'Brouillon incoherent.' }
    $byId=@{}
    foreach ($s in $d.geometry.manifest.surfaces) { $byId[$s.id]=$s }
    $seen=[Collections.Generic.HashSet[string]]::new()
    foreach ($c in $d.draft.cells) {
        $p=$c.placement
        if (-not $seen.Add($p.cellId)) { throw 'Identifiant de case duplique.' }
        $s=$byId[$p.surfaceId]
        if ($null -eq $s -or -not $s.placementAllowed -or $p.u -lt 0 -or $p.u -gt 1 -or $p.v -lt 0 -or $p.v -gt 1) {
            throw 'Placement invalide.'
        }
        foreach ($axis in @('x','y','z')) {
            $expected=$s.center[$axis]+($p.u-.5)*$s.width*$s.axisU[$axis]+($p.v-.5)*$s.depth*$s.axisV[$axis]
            if ([Math]::Abs($expected-$c.position[$axis]) -gt .000001) { throw "Coordonnee $axis incoherente." }
        }
    }
    $network=$d.draft.network
    if ($network.defaultDiameter -lt .05 -or $network.defaultDiameter -gt 1000 -or
        $network.minimumSpacing -lt 0 -or $network.minimumSpacing -gt 1000) { throw 'Dimensions F5 invalides.' }
    $byCell=@{}
    foreach ($c in $d.draft.cells) {
        $p=$c.placement
        if ($p.role -notin @('Normal','Start','Finish') -or
            ($null -ne $p.diameter -and ($p.diameter -lt .05 -or $p.diameter -gt 1000))) { throw 'Case F5 invalide.' }
        $byCell[$p.cellId]=$c
    }
    $connections=@{}
    foreach($c in $d.geometry.manifest.connections) { $connections[$c.id]=$c }
    $paths=@{}
    foreach($p in $d.draft.paths) { $paths[$p.linkId]=$p.points }
    foreach($l in $network.links) {
        if (-not $byCell.ContainsKey($l.fromCellId) -or -not $byCell.ContainsKey($l.toCellId)) { throw 'Extremite absente.' }
        $at=$byCell[$l.fromCellId].placement.surfaceId
        $points=@($byCell[$l.fromCellId].position)
        foreach($step in $l.steps) {
            $c=$connections[$step.connectionId]
            if ($null -eq $c -or (-not $c.bidirectional -and ($step.reverse -or $l.bidirectional))) { throw 'Transition interdite.' }
            if ($step.reverse) {$from=$c.to;$to=$c.from} else {$from=$c.from;$to=$c.to}
            if ($at -ne $from.surfaceId) { throw 'Trajet discontinu.' }
            $at=$to.surfaceId
            $points+=@($from.position,$to.position)
        }
        if ($at -ne $byCell[$l.toCellId].placement.surfaceId) { throw 'Destination incorrecte.' }
        $points+=@($byCell[$l.toCellId].position)
        $actual=@($paths[$l.linkId])
        if ($points.Count -ne $actual.Count) { throw 'Nombre de points incoherent.' }
        for($i=0;$i -lt $points.Count;$i++){
            foreach($axis in @('x','y','z')){
                if ([Math]::Abs($points[$i][$axis]-$actual[$i][$axis]) -gt .000001) { throw 'Coordonnee de trajet incoherente.' }
            }
        }
    }
    if ($paths.Count -ne @($network.links).Count) { throw 'Nombre de chemins incoherent.' }
    foreach($key in @('geometry','rush','quest')) {
        if (-not $d.draft.validation.Contains($key)) { throw 'Rapport F5 absent.' }
    }
    Write-Host "[PASS] Reseau #$Id : $(@($network.links).Count) liaisons, diametre $($network.defaultDiameter), controles presents."
    Write-Host "[PASS] Plateau #$Id, revision $($d.draft.board.revision), $($d.draft.board.cellCount) cases et XYZ verifies." -ForegroundColor Green
}
try {
    $null=Read-Status '/api/health/ready' @(200)
    $null=Read-Status '/api/v2/admin/board-layouts' @(401,403)
    $null=Read-Status '/api/v2/admin/board-layouts' @(401,403) $wrong
    $null=Read-Status '/api/v2/admin/board-layouts/1' @(401,403)
    $null=Read-Status '/api/v2/admin/board-layouts?page=0' @(400) $auth
    $null=Read-Status '/api/v2/admin/board-layouts/0' @(400) $auth
    $r=Read-Status '/api/v2/admin/board-layouts?page=1&pageSize=100' @(200) $auth
    if (($r.Headers['Cache-Control'] -join ',') -notmatch 'no-store') { throw 'Cache-Control no-store absent.' }
    $page=$r.Content | ConvertFrom-Json -AsHashtable
    if ($page.page -ne 1 -or $page.pageSize -ne 100 -or $page.totalCount -lt @($page.items).Count) { throw 'Page invalide.' }
    foreach ($b in $page.items) { Check-Board ([long]$b.id) }
    if ($BoardId -gt 0 -and $BoardId -notin @($page.items | ForEach-Object {$_.id})) { Check-Board $BoardId }
    Write-Host '[PASS] MVP-F5 HTTP lecture, aucune ecriture.' -ForegroundColor Green
} finally { Remove-Variable raw,envLines,candidates,secret,auth,wrong -ErrorAction SilentlyContinue }
