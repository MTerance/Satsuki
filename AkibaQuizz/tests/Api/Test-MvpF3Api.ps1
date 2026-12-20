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
$wrong=@{'X-Akiba-Admin-Key'='invalid-mvp-f3-'+[guid]::NewGuid().ToString('N')}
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
    $null=Invoke-Status '/api/v2/admin/stages/captures/1/geometries' @(401,403)
    $null=Invoke-Status '/api/v2/admin/stages/geometries/1' @(401,403) $wrong
    $null=Invoke-Status '/api/v2/admin/stages/captures/0/geometries' @(400) $auth
    $null=Invoke-Status '/api/v2/admin/stages/geometries/0' @(400) $auth
    foreach($stage in $page.items) {
        $captureId=[long]$stage.lastImported.id
        $list=Invoke-Status "/api/v2/admin/stages/captures/$captureId/geometries?page=1&pageSize=100" @(200) $auth
        $history=$list.Content | ConvertFrom-Json -AsHashtable
        foreach($g in $history.items) {
            $r=Invoke-Status "/api/v2/admin/stages/geometries/$($g.id)" @(200) $auth
            $d=$r.Content | ConvertFrom-Json -AsHashtable
            if ($d.geometry.id -ne $g.id -or $g.idCapture -ne $captureId -or
                @($d.manifest.surfaces).Count -ne $g.surfaceCount -or
                @($d.manifest.connections).Count -ne $g.connectionCount) { throw 'Geometrie incoherente.' }
        }
    }
    Write-Host '[PASS] MVP-F3 HTTP lecture, aucune ecriture.' -ForegroundColor Green
    if (-not $StageZip) { return }
    $sample=Get-Item -LiteralPath $StageZip
    if ($sample.PSIsContainer -or $sample.Extension -ne '.zip') { throw 'ZIP Stage Studio requis.' }
    $sourceZip=[IO.Compression.ZipFile]::OpenRead($sample.FullName)
    try {
        $inputEntries=@($sourceZip.Entries | Where-Object { $_.Name -ceq 'stage-surfaces.json' })
        if ($inputEntries.Count -ne 1) { throw 'Manifeste de geometrie absent ou duplique.' }
        $reader=[IO.StreamReader]::new($inputEntries[0].Open())
        try { $expectedRaw=$reader.ReadToEnd() } finally { $reader.Dispose() }
        $expectedGeometry=$expectedRaw | ConvertFrom-Json -AsHashtable
    } finally { $sourceZip.Dispose() }
    if ((Read-Host "Importer/reimporter ce decor et sa geometrie dans la base reelle ? Saisir IMPORT") -cne 'IMPORT') { throw 'Import annule.' }
    $first=Invoke-Status '/api/v2/admin/stages/import' @(200,201) $auth @{package=$sample}
    $f=$first.Content | ConvertFrom-Json -AsHashtable
    if ($null -eq $f.geometry -or $f.geometry.geometry.surfaceRevision -cne $expectedGeometry.surfaceRevision) {
        throw 'Revision de geometrie inattendue.'
    }
    $id=[long]$f.geometry.geometry.id
    $captureId=[long]$f.detail.capture.id
    if ($id -le 0 -or $captureId -le 0 -or $f.geometry.geometry.idCapture -ne $captureId) { throw 'Identifiants invalides.' }
    $second=Invoke-Status '/api/v2/admin/stages/import' @(200) $auth @{package=$sample}
    $s=$second.Content | ConvertFrom-Json -AsHashtable
    if ($s.created -ne $false -or $s.geometry.created -ne $false -or
        $s.geometry.geometry.id -ne $id -or $s.detail.capture.id -ne $captureId) { throw 'Reimport non idempotent.' }
    $detail=Invoke-Status "/api/v2/admin/stages/geometries/$id" @(200) $auth
    $d=$detail.Content | ConvertFrom-Json -AsHashtable
    if ($d.geometry.surfaceCount -ne @($expectedGeometry.surfaces).Count -or
        $d.geometry.connectionCount -ne @($expectedGeometry.connections).Count) { throw 'Comptage inattendu.' }
    $null=Invoke-Status "/api/v2/admin/stages/captures/$captureId/geometries" @(200) $auth
    $tmp=Join-Path ([IO.Path]::GetTempPath()) ('AkibaF3-'+[guid]::NewGuid().ToString('N'))
    New-Item -ItemType Directory -Path $tmp | Out-Null
    try {
        $out=Join-Path $tmp 'geometry.zip'
        $null=Download-Checked "/api/v2/admin/stages/geometries/$id/package" $out
        $z=[IO.Compression.ZipFile]::OpenRead($out)
        try {
            if ($z.Entries.Count -ne 3) { throw 'ZIP complet invalide.' }
            foreach($name in @('stage.json','stage.png','stage-surfaces.json')) {
                if ($null -eq $z.GetEntry($name)) { throw "Entree absente : $name" }
            }
            $jr=[IO.StreamReader]::new($z.GetEntry('stage-surfaces.json').Open())
            try { $exportedRaw=$jr.ReadToEnd() } finally { $jr.Dispose() }
            if ($exportedRaw -cne $expectedRaw) { throw 'Manifeste de geometrie restitue different.' }
            $ps=$z.GetEntry('stage.png').Open()
            try { $hash=(Get-FileHash -InputStream $ps -Algorithm SHA256).Hash } finally { $ps.Dispose() }
            if ($hash -ne $expectedGeometry.imageSha256) { throw 'PNG restitue different.' }
        } finally { $z.Dispose() }
        Write-Host "[PASS] Import, reimport idempotent et export. Capture #$captureId, geometrie #$id, $($d.geometry.surfaceCount) surfaces, $($d.geometry.connectionCount) connexions." -ForegroundColor Green
    } finally { Remove-Item -LiteralPath $tmp -Recurse -Force }
} finally { Remove-Variable raw,envLines,candidates,secret,auth,wrong -ErrorAction SilentlyContinue }
