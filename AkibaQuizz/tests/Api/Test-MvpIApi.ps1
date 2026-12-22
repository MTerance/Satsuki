#requires -Version 7.0
[CmdletBinding()]
param([string]$Container='akiba-quiz-dev-web',[uri]$BaseUrl='http://localhost:8092',[long]$GameId=0,[long]$Version=0)
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
if (-not $BaseUrl.IsAbsoluteUri -or -not $BaseUrl.IsLoopback -or
    $BaseUrl.Scheme -notin @('http','https') -or $BaseUrl.UserInfo -or
    $BaseUrl.Query -or $BaseUrl.Fragment -or $BaseUrl.AbsolutePath -ne '/') { throw 'URL locale racine requise.' }
$base=$BaseUrl.AbsoluteUri.TrimEnd('/')
$raw=& docker inspect $Container --format '{{json .Config.Env}}'
if ($LASTEXITCODE -ne 0) { throw 'Conteneur introuvable.' }
$envLines=@($raw | ConvertFrom-Json)
function Get-Key([string]$Name) {
    $values=@($envLines | Where-Object { $_ -clike "$Name=*" })
    if ($values.Count -ne 1) {throw "Variable $Name absente ou ambigue."}
    $v=($values[0] -split '=',2)[1]
    if ([string]::IsNullOrWhiteSpace($v)) {throw "Variable $Name vide."}
    return $v
}
$admin=@{'X-Akiba-Admin-Key'=(Get-Key 'AKIBA_ADMIN_API_KEY')}
$ciel=@{'X-Akiba-Ciel-Key'=(Get-Key 'AKIBA_CIEL_READ_API_KEY')}
$wrong=@{'X-Akiba-Ciel-Key'='invalid-mvp-i-'+[guid]::NewGuid().ToString('N')}
function Read-Status([string]$Route,[int[]]$Expected,[hashtable]$Headers=@{}) {
    try {
        $r=Invoke-WebRequest -Uri "$base$Route" -Method Get -Headers $Headers -SkipHttpErrorCheck -MaximumRedirection 0 -NoProxy -TimeoutSec 120
    } catch {throw "Echec HTTP pour $Route."}
    if ([int]$r.StatusCode -notin $Expected) {throw "$Route : HTTP $($r.StatusCode), attendu $($Expected -join '/')"}
    Write-Host "[PASS] $Route : $($r.StatusCode)" -ForegroundColor Green
    return $r
}
function Assert-NoStore($Response) {
    if (($Response.Headers['Cache-Control'] -join ',') -notmatch 'no-store') {throw 'Cache-Control no-store absent.'}
}
function Read-File([string]$Route,[string]$Sha,[long]$Size=-1) {
    $target=Join-Path ([IO.Path]::GetTempPath()) ('akiba-pub-'+[guid]::NewGuid().ToString('N'))
    try {
        $r=Invoke-WebRequest -Uri "$base$Route" -Method Get -Headers $ciel -SkipHttpErrorCheck -MaximumRedirection 0 -NoProxy -TimeoutSec 180 -OutFile $target -PassThru
        if ([int]$r.StatusCode -ne 200) {throw "$Route : HTTP $($r.StatusCode)."}
        Assert-NoStore $r
        if (($r.Headers['X-Akiba-SHA256'] -join '') -cne $Sha -or
            (Get-FileHash -LiteralPath $target -Algorithm SHA256).Hash.ToLowerInvariant() -cne $Sha -or
            ($Size -ge 0 -and (Get-Item -LiteralPath $target).Length -ne $Size)) {throw "Empreinte ou taille invalide : $Route"}
        Write-Host "[PASS] Empreinte : $Route" -ForegroundColor Green
        if ($Size -lt 0) {return (Get-Content -LiteralPath $target -Raw | ConvertFrom-Json -AsHashtable -Depth 100)}
    } finally {Remove-Item -LiteralPath $target -Force -ErrorAction SilentlyContinue}
}
try {
    $null=Read-Status '/api/health/ready' @(200)
    $route='/api/v2/catalog/publications'
    $null=Read-Status $route @(401)
    $null=Read-Status $route @(401) $wrong
    $null=Read-Status "${route}?page=0" @(400) $ciel
    $r=Read-Status $route @(200) $ciel
    Assert-NoStore $r
    $page=$r.Content | ConvertFrom-Json -AsHashtable
    if (-not $page.Contains('items') -or -not $page.Contains('totalCount')) {throw 'Contrat de catalogue invalide.'}
    $null=Read-Status $route @(200) $admin
    $both=@{'X-Akiba-Admin-Key'=$admin['X-Akiba-Admin-Key'];'X-Akiba-Ciel-Key'=$ciel['X-Akiba-Ciel-Key']}
    $null=Read-Status $route @(401) $both
    $null=Read-Status '/api/v2/admin/games/1/publication' @(401) $ciel
    $null=Read-Status '/api/v2/admin/games/0/publication' @(400) $admin
    $null=Read-Status '/api/v2/admin/games/9223372036854775807/publication' @(404) $admin
    $null=Read-Status "$route/0/1/snapshot" @(400) $ciel
    $null=Read-Status "$route/9223372036854775807/1/snapshot" @(404) $ciel
    if($GameId -gt 0) {
        $r=Read-Status "/api/v2/admin/games/$GameId/publication" @(200) $admin
        Assert-NoStore $r
        $report=$r.Content | ConvertFrom-Json -AsHashtable
        if($report.gameId -ne $GameId -or -not $report.Contains('canPublish') -or -not $report.Contains('issues')) {throw 'Rapport invalide.'}
        Write-Host ("Jeu #{0} : publiable={1}, anomalies={2}" -f $GameId,$report.canPublish,@($report.issues).Count)
        if($Version -gt 0) {
            $r=Read-Status "${route}?gameId=$GameId&latestOnly=false&pageSize=100" @(200) $ciel
            $items=($r.Content | ConvertFrom-Json -AsHashtable).items
            $selected=@($items | Where-Object version -eq $Version)
            if($selected.Count -ne 1) {throw 'Version absente des 100 dernieres publications.'}
            $prefix="$route/$GameId/$Version"
            $null=Read-Status "$prefix/snapshot" @(401)
            $snapshot=Read-File "$prefix/snapshot" $selected[0].snapshotSha256
            if($snapshot.schemaVersion -ne 1 -or $snapshot.game.id -ne $GameId -or
                @($snapshot.assets).Count -ne $selected[0].assetCount) {throw 'Snapshot incoherent.'}
            foreach($asset in $snapshot.assets) {
                $null=Read-Status "$prefix/assets/$($asset.key)" @(401)
                Read-File "$prefix/assets/$($asset.key)" $asset.sha256 $asset.sizeBytes
            }
        }
    }
    Write-Host '[PASS] MVP-I HTTP lecture et authentification. Aucune ecriture.' -ForegroundColor Green
} finally {
    $admin.Clear();$ciel.Clear();$wrong.Clear()
    Remove-Variable admin,ciel,wrong,both,raw,envLines -ErrorAction SilentlyContinue
}
