#requires -Version 7.0
[CmdletBinding()]
param([string]$Container='akiba-quiz-dev-web',[uri]$BaseUrl='http://localhost:8092',[string]$StageZip)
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
$wrong=@{'X-Akiba-Admin-Key'='invalid-mvp-f1-'+[guid]::NewGuid().ToString('N')}
function Invoke-Status([string]$Route,[int[]]$Expected,[hashtable]$Headers=@{},[hashtable]$Form=$null) {
    $params=@{
        Uri="$base$Route"; Method='Get'; Headers=$Headers; SkipHttpErrorCheck=$true
        MaximumRedirection=0; NoProxy=$true; TimeoutSec=60
    }
    if ($null -ne $Form) { $params.Method='Post'; $params.Form=$Form }
    try { $r=Invoke-WebRequest @params } catch { throw "Echec HTTP pour $Route." }
    if ([int]$r.StatusCode -notin $Expected) {
        throw "$Route : HTTP $($r.StatusCode), attendu $($Expected -join '/')"
    }
    Write-Host "[PASS] $Route : $($r.StatusCode)" -ForegroundColor Green
    return $r
}
function Download-Checked([string]$Route,[string]$Path) {
    $params=@{Uri="$base$Route"; Method='Get'; Headers=$auth; SkipHttpErrorCheck=$true
        MaximumRedirection=0; NoProxy=$true; TimeoutSec=60; OutFile=$Path; PassThru=$true}
    try { $r=Invoke-WebRequest @params } catch { throw "Echec telechargement : $Route" }
    if ([int]$r.StatusCode -ne 200) { throw "$Route : HTTP $($r.StatusCode)" }
    Write-Host "[PASS] $Route : 200" -ForegroundColor Green
    return $r
}
try {
    $null=Invoke-Status '/api/health/ready' @(200)
    $null=Invoke-Status '/api/v2/admin/stages' @(401,403)
    $null=Invoke-Status '/api/v2/admin/stages' @(401,403) $wrong
    $r=Invoke-Status '/api/v2/admin/stages?page=1&pageSize=100' @(200) $auth
    if (($r.Headers['Cache-Control'] -join ',') -notmatch 'no-store') { throw 'Cache-Control no-store absent.' }
    $page=ConvertFrom-Json -AsHashtable -InputObject $r.Content
    if ($page.page -ne 1 -or $page.pageSize -ne 100 -or $page.totalCount -lt @($page.items).Count) { throw 'Page de decors invalide.' }
    foreach($stage in $page.items) {
        if ($stage.id -le 0 -or $stage.captureCount -lt 1 -or $stage.lastImported.id -le 0) { throw 'Catalogue incoherent.' }
        $null=Invoke-Status "/api/v2/admin/stages/$($stage.id)/captures" @(200) $auth
        $null=Invoke-Status "/api/v2/admin/stages/captures/$($stage.lastImported.id)" @(200) $auth
    }
    $null=Invoke-Status '/api/v2/admin/stages?page=0' @(400) $auth
    $null=Invoke-Status '/api/v2/admin/stages/captures/0' @(400) $auth
    Write-Host '[PASS] MVP-F1 HTTP lecture.' -ForegroundColor Green
    if (-not $StageZip) {
        Write-Host 'Aucune ecriture. Passer -StageZip uniquement pour importer volontairement le package de reference.'
        return
    }
    $sample=Get-Item -LiteralPath $StageZip
    if ($sample.PSIsContainer -or $sample.Extension -ne '.zip') { throw 'ZIP Stage Studio requis.' }
    if ((Read-Host "Importer/reimporter ce decor dans la base reelle ? Saisir IMPORT") -cne 'IMPORT') { throw 'Import annule.' }
    $first=Invoke-Status '/api/v2/admin/stages/import' @(200,201) $auth @{package=$sample}
    $f=ConvertFrom-Json -AsHashtable -InputObject $first.Content
    $id=[long]$f.detail.capture.id
    if ($id -le 0) { throw 'Capture invalide.' }
    $second=Invoke-Status '/api/v2/admin/stages/import' @(200) $auth @{package=$sample}
    $s=ConvertFrom-Json -AsHashtable -InputObject $second.Content
    if ($s.created -ne $false -or [long]$s.detail.capture.id -ne $id) { throw 'Reimport non idempotent.' }
    $null=Invoke-Status "/api/v2/admin/stages/captures/$id" @(200) $auth
    $tmp=Join-Path ([IO.Path]::GetTempPath()) ('AkibaF1-'+[guid]::NewGuid().ToString('N'))
    New-Item -ItemType Directory -Path $tmp | Out-Null
    try {
        $png=Join-Path $tmp 'stage.png'
        $zip=Join-Path $tmp 'stage.zip'
        $mapResponse=Download-Checked "/api/v2/admin/stages/captures/$id/map" $png
        if (($mapResponse.Headers['Content-Type'] -join ';') -notlike 'image/png*') { throw 'Type MIME PNG invalide.' }
        $expected=$f.detail.manifest.map.imageSha256
        if ((Get-FileHash -LiteralPath $png -Algorithm SHA256).Hash -ne $expected) { throw 'PNG restitue different du manifeste.' }
        $null=Download-Checked "/api/v2/admin/stages/captures/$id/package" $zip
        $z=[IO.Compression.ZipFile]::OpenRead($zip)
        try {
            if ($z.Entries.Count -ne 2) { throw 'Package exporte invalide.' }
            $jsonEntry=$z.GetEntry('stage.json')
            $pngEntry=$z.GetEntry('stage.png')
            if ($null -eq $jsonEntry -or $null -eq $pngEntry) { throw 'Fichiers exportes manquants.' }
            $jr=[IO.StreamReader]::new($jsonEntry.Open())
            try { $m=ConvertFrom-Json -AsHashtable -InputObject ($jr.ReadToEnd()) }
            finally { $jr.Dispose() }
            $ps=$pngEntry.Open()
            try { $hash=(Get-FileHash -InputStream $ps -Algorithm SHA256).Hash } finally { $ps.Dispose() }
            if ($m.stageId -cne $f.detail.manifest.stageId -or
                $m.captureRevision -cne $f.detail.manifest.captureRevision -or
                $m.map.imageSha256 -ne $expected -or $hash -ne $expected) { throw 'Export different du manifeste/PNG conserve.' }
        } finally { $z.Dispose() }
        Write-Host "[PASS] Import, reimport idempotent, PNG et ZIP intacts. Capture #$id." -ForegroundColor Green
    } finally { Remove-Item -LiteralPath $tmp -Recurse -Force }
} finally { Remove-Variable raw,envLines,candidates,secret,auth,wrong -ErrorAction SilentlyContinue }
