#requires -Version 7.0
[CmdletBinding()]
param(
    [uri]$BaseUrl = 'http://localhost:8092',
    [string]$AdminKeyHeader
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
if (-not $BaseUrl.IsAbsoluteUri -or -not $BaseUrl.IsLoopback -or
    $BaseUrl.Scheme -notin @('http','https') -or
    $BaseUrl.UserInfo -or $BaseUrl.Query -or $BaseUrl.Fragment -or
    $BaseUrl.AbsolutePath -ne '/') {
    throw 'Utiliser une URL locale racine (par exemple http://localhost:8092).'
}
$base = $BaseUrl.AbsoluteUri.TrimEnd('/')
if (-not $AdminKeyHeader) {
    $AdminKeyHeader = Read-Host 'Nom exact de l en-tete Admin (selon AdminApiKeyFilter)'
}
if ($AdminKeyHeader -notmatch '^[A-Za-z0-9-]+$' -or
    $AdminKeyHeader -in @('Host','Content-Length','Transfer-Encoding','Connection','Cookie')) {
    throw 'Nom d en-tete invalide.'
}
$secure = Read-Host 'Valeur de l en-tete Admin (non affichee)' -AsSecureString

function Invoke-Get([string]$Route, [hashtable]$Headers = @{}) {
    try {
        # No proxy and no redirects: credentials remain on the selected loopback URL.
        return Invoke-WebRequest -Uri "$base$Route" -Method Get -Headers $Headers -SkipHttpErrorCheck -MaximumRedirection 0 -NoProxy -TimeoutSec 20
    } catch {
        throw "Echec HTTP pour la route $Route. Verifier le service local."
    }
}

function Assert-Status($Response, [int[]]$Expected, [string]$Label) {
    $status = [int]$Response.StatusCode
    if ($status -notin $Expected) {
        throw "$Label : statut HTTP $status, attendu $($Expected -join '/')"
    }
    Write-Host "[PASS] $Label : $status" -ForegroundColor Green
}

function Read-Array($Response) {
    $value = ConvertFrom-Json -InputObject $Response.Content -AsHashtable -NoEnumerate
    if ($value -isnot [array]) { throw 'Reponse catalogue non conforme (tableau JSON attendu).' }
    return ,$value
}

try {
    $secret = [System.Net.NetworkCredential]::new('', $secure).Password
    if ([string]::IsNullOrWhiteSpace($secret)) { throw 'Valeur Admin vide.' }
    $auth = @{}
    $auth[$AdminKeyHeader] = $secret
    $wrong = @{}
    $wrong[$AdminKeyHeader] = 'invalid-mvp-c-' + [guid]::NewGuid().ToString('N')

    Assert-Status (Invoke-Get '/api/health/ready') @(200) 'Readiness'
    Assert-Status (Invoke-Get '/api/v2/admin/games') @(401,403) 'Catalogue sans authentification refuse'
    Assert-Status (Invoke-Get '/api/v2/admin/games' $wrong) @(401,403) 'Cle incorrecte refuse'

    $modeResponse = Invoke-Get '/api/v2/admin/game-modes' $auth
    Assert-Status $modeResponse @(200) 'Referentiel des modes'
    $modes = Read-Array $modeResponse
    $tags = @($modes | ForEach-Object { $_.tag })
    foreach ($tag in @('ARCADE','AKIBA_RUSH','AKIBA_QUEST')) {
        if ($tag -notin $tags) { throw "Mode absent : $tag" }
    }
    Write-Host '[PASS] Trois modes officiels presents' -ForegroundColor Green

    $activeResponse = Invoke-Get '/api/v2/admin/games' $auth
    Assert-Status $activeResponse @(200) 'Catalogue multimode'
    if (($activeResponse.Headers['Cache-Control'] -join ',') -notmatch 'no-store') {
        throw 'Cache-Control no-store absent du catalogue multimode.'
    }
    Write-Host '[PASS] Cache-Control no-store' -ForegroundColor Green
    $active = Read-Array $activeResponse

    $allResponse = Invoke-Get '/api/v2/admin/games?includeArchived=true' $auth
    Assert-Status $allResponse @(200) 'Catalogue avec jeux archives'
    $all = Read-Array $allResponse
    if ($all.Count -lt $active.Count) { throw 'Catalogue avec archives incoherent.' }

    foreach ($game in $active) {
        if ($game.id -le 0 -or $game.draftRevision -le 0 -or $game.isArchived -ne $false -or
            $game.modeTag -notin @('ARCADE','AKIBA_RUSH','AKIBA_QUEST')) {
            throw 'Definition de jeu invalide.'
        }
        $detailResponse = Invoke-Get "/api/v2/admin/games/$($game.id)" $auth
        Assert-Status $detailResponse @(200) "Brouillon #$($game.id)"
        $draft = ConvertFrom-Json -InputObject $detailResponse.Content -AsHashtable
        if ($draft.game.id -ne $game.id -or $draft.game.modeTag -ne $game.modeTag -or
            $draft.game.draftRevision -ne $game.draftRevision -or
            $draft.configurationSchemaVersion -ne 1 -or $null -eq $draft.common) {
            throw "Brouillon #$($game.id) incoherent."
        }
        $mode = $game.modeTag
        $expectedSection = switch ($mode) {
            'ARCADE' { 'arcade' }
            'AKIBA_RUSH' { 'rush' }
            'AKIBA_QUEST' { 'quest' }
        }
        $sections = @(
            foreach ($section in @('arcade','rush','quest')) {
                if ($draft.Contains($section) -and $null -ne $draft[$section]) { $section }
            }
        )
        if ($sections.Count -ne 1 -or $sections[0] -ne $expectedSection) {
            throw "Configuration specialisee incorrecte : jeu #$($game.id)."
        }
    }

    Assert-Status (Invoke-Get '/api/v2/admin/games/0' $auth) @(400) 'Identifiant zero refuse'
    if ([long]::MaxValue -notin @($all | ForEach-Object { [long]$_.id })) {
        Assert-Status (Invoke-Get '/api/v2/admin/games/9223372036854775807' $auth) @(404) 'Jeu absent'
    }
    Assert-Status (Invoke-Get '/api/admin/games' $auth) @(200) 'Catalogue Arcade historique'
    Write-Host "[PASS] MVP-C HTTP lecture : $($active.Count) jeux actifs controles, aucune ecriture." -ForegroundColor Green
} finally {
    # Never print the header value or write it to disk.
    if (Get-Variable auth -ErrorAction SilentlyContinue) { $auth.Clear() }
    if (Get-Variable wrong -ErrorAction SilentlyContinue) { $wrong.Clear() }
    Remove-Variable secret,auth,wrong -ErrorAction SilentlyContinue
    $secure.Dispose()
}
