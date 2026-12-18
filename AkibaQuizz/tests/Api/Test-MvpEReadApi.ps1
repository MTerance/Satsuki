#requires -Version 7.0
[CmdletBinding()]
param([string]$Container = 'akiba-quiz-dev-web', [uri]$BaseUrl = 'http://localhost:8092')

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
if (-not $BaseUrl.IsAbsoluteUri -or -not $BaseUrl.IsLoopback -or
    $BaseUrl.Scheme -notin @('http','https') -or $BaseUrl.UserInfo -or
    $BaseUrl.Query -or $BaseUrl.Fragment -or $BaseUrl.AbsolutePath -ne '/') {
    throw 'URL locale racine requise.'
}
$base = $BaseUrl.AbsoluteUri.TrimEnd('/')
$raw = & docker inspect $Container --format '{{json .Config.Env}}'
if ($LASTEXITCODE -ne 0) { throw 'Conteneur introuvable.' }
$envLines = @($raw | ConvertFrom-Json)
$candidates = @($envLines | Where-Object { $_ -clike 'AKIBA_ADMIN_API_KEY=*' })
if ($candidates.Count -ne 1) { throw 'Une unique variable AKIBA_ADMIN_API_KEY est requise.' }
$secret = ($candidates[0] -split '=', 2)[1]
if ([string]::IsNullOrWhiteSpace($secret)) { throw 'Cle Admin vide.' }
$auth = @{ 'X-Akiba-Admin-Key' = $secret }
$wrong = @{ 'X-Akiba-Admin-Key' = 'invalid-mvp-e-' + [guid]::NewGuid().ToString('N') }

function Get-Test([string]$Route, [int[]]$Expected, [hashtable]$Headers = @{}) {
    try {
        $r = Invoke-WebRequest -Uri "$base$Route" -Method Get -Headers $Headers -SkipHttpErrorCheck -MaximumRedirection 0 -NoProxy -TimeoutSec 20
    } catch { throw "Echec HTTP pour $Route." }
    if ([int]$r.StatusCode -notin $Expected) {
        throw "$Route : HTTP $($r.StatusCode), attendu $($Expected -join '/')"
    }
    Write-Host "[PASS] $Route : $($r.StatusCode)" -ForegroundColor Green
    return $r
}

try {
    $null = Get-Test '/api/health/ready' @(200)
    $null = Get-Test '/api/v2/admin/challenges' @(401,403)
    $null = Get-Test '/api/v2/admin/challenges' @(401,403) $wrong
    $types = Get-Test '/api/v2/admin/challenges/types' @(200) $auth
    $typeArray = ConvertFrom-Json -AsHashtable -NoEnumerate -InputObject $types.Content
    if ($typeArray -isnot [array] -or $typeArray.Count -ne 8) { throw 'Huit types attendus.' }
    foreach ($code in @('QUESTION_ANSWER','QCM_SINGLE','TRUE_FALSE','QCM_MULTIPLE','ESTIMATION','VIDEO_EXTRACT','RISK','ALL_OR_NOTHING')) {
        $found = @($typeArray | Where-Object code -eq $code)
        if ($found.Count -ne 1 -or $found[0].allowedModeTags.Count -ne 3) {
            throw "Type ou compatibilite non conforme : $code"
        }
        foreach ($mode in @('ARCADE','AKIBA_RUSH','AKIBA_QUEST')) {
            if ($mode -notin $found[0].allowedModeTags) { throw "Mode manquant : $code / $mode" }
        }
    }
    Write-Host '[PASS] Huit types, trois modes, 24 compatibilites' -ForegroundColor Green
    $catalog = Get-Test '/api/v2/admin/challenges?page=1&pageSize=100' @(200) $auth
    if (($catalog.Headers['Cache-Control'] -join ',') -notmatch 'no-store') { throw 'Cache-Control no-store absent.' }
    $page = ConvertFrom-Json -AsHashtable -InputObject $catalog.Content
    if ($page.page -ne 1 -or $page.pageSize -ne 100 -or $page.totalCount -lt @($page.items).Count) {
        throw 'Page de catalogue invalide.'
    }
    foreach ($item in $page.items) {
        if ($item.isArchived -ne $false -or $item.revision -le 0 -or $item.modeTags.Count -lt 1) {
            throw "Epreuve active invalide : $($item.id)"
        }
        $r = Get-Test "/api/v2/admin/challenges/$($item.id)" @(200) $auth
        $d = ConvertFrom-Json -AsHashtable -InputObject $r.Content
        if ($d.challenge.id -ne $item.id -or $d.challenge.revision -ne $item.revision -or
            $d.configurationSchemaVersion -ne 1) { throw 'Brouillon incoherent.' }
    }
    $null = Get-Test '/api/v2/admin/challenges?typeCode=UNKNOWN' @(400) $auth
    $null = Get-Test '/api/v2/admin/challenges/0' @(400) $auth
    $null = Get-Test '/api/v2/admin/challenges?status=archived' @(200) $auth
    Write-Host '[PASS] MVP-E HTTP lecture. Aucune ecriture.' -ForegroundColor Green
}
finally {
    Remove-Variable raw,envLines,candidates,secret,auth,wrong -ErrorAction SilentlyContinue
}
