
# ==================================================
# AKIBA QUIZ SHOW
# Test-AkibaPublicPages.ps1
# Version : 1.0.0
# Orchard Core : 3.0.1
# ==================================================

param(
    [string]$BaseUrl = "http://localhost:8092",

    [int]$TimeoutSeconds = 15
)

$ErrorActionPreference = "Stop"
$BaseUrl = $BaseUrl.TrimEnd("/")

$routes = @(
    @{
        Name = "Accueil"
        Path = "/"
        Expected = "La culture japonaise entre en jeu"
    },
    @{
        Name = "Le jeu"
        Path = "/le-jeu"
        Expected = "Le concept"
    },
    @{
        Name = "Modes"
        Path = "/modes"
        Expected = "Arcade"
    },
    @{
        Name = "Arcade"
        Path = "/modes/arcade"
        Expected = "Arcade"
    }
)

Write-Host ""
Write-Host "========================================"
Write-Host "AKIBA QUIZ SHOW - PUBLIC PAGES TEST"
Write-Host "Version : 1.0.0"
Write-Host "Base URL : $BaseUrl"
Write-Host "========================================"

$results = @(foreach ($route in $routes) {

    $status = 0
    $html = ""
    $errorMessage = ""

    $watch = [System.Diagnostics.Stopwatch]::StartNew()

    try {

        $response = Invoke-WebRequest `
            -Uri "$BaseUrl$($route.Path)" `
            -UseBasicParsing `
            -MaximumRedirection 0 `
            -TimeoutSec $TimeoutSeconds `
            -ErrorAction Stop

        $status = [int]$response.StatusCode
        $html = $response.Content

    }
    catch {

        $errorMessage = $_.Exception.Message

        if ($null -ne $_.Exception.Response) {
            $status = [int]$_.Exception.Response.StatusCode
        }

    }
    finally {
        $watch.Stop()
    }

    $httpOk = $status -eq 200

    $cssOk = $html -match "akiba-multipage\.css"

    $contentOk = $html -match (
        [regex]::Escape($route.Expected)
    )

    $fallbackOk = $httpOk -and (
        $html -notmatch "Page indisponible"
    )

    $success = (
        $httpOk -and
        $cssOk -and
        $contentOk -and
        $fallbackOk
    )

    [PSCustomObject]@{
        Page = $route.Name
        Route = $route.Path
        HTTP = $status
        CSS = $cssOk
        Content = $contentOk
        NoFallback = $fallbackOk
        DurationMs = [Math]::Round(
            $watch.Elapsed.TotalMilliseconds, 2
        )
        Resultat = if ($success) {
            "OK"
        } else {
            "ECHEC"
        }
        Erreur = $errorMessage
    }
})

$results |
    Select-Object Page, Route, HTTP, CSS, Content,
        NoFallback, DurationMs, Resultat |
    Format-Table -AutoSize

# Verification de la ressource CSS

$cssPath = "/Vanilla.OrchardCore/css/akiba-multipage.css"

$cssStatus = 0
$cssLength = 0
$cssType = ""
$cssSuccess = $false

try {

    $cssResponse = Invoke-WebRequest `
        -Uri "$BaseUrl$cssPath" `
        -UseBasicParsing `
        -MaximumRedirection 0 `
        -TimeoutSec $TimeoutSeconds `
        -ErrorAction Stop

    $cssStatus = [int]$cssResponse.StatusCode
    $cssLength = $cssResponse.RawContentLength
    $cssType = [string]$cssResponse.Headers["Content-Type"]

    $cssSuccess = (
        $cssStatus -eq 200 -and
        $cssLength -gt 0 -and
        $cssType -match "^text/css"
    )

}
catch {
    Write-Host "[ECHEC] CSS : $($_.Exception.Message)"
}

Write-Host ""
Write-Host "CSS HTTP : $cssStatus"
Write-Host "CSS Size : $cssLength bytes"
Write-Host "CSS Type : $cssType"

$passed = @(
    $results | Where-Object Resultat -eq "OK"
).Count

$failed = $results.Count - $passed

Write-Host ""
Write-Host "========================================"
Write-Host "TEST SUMMARY"
Write-Host "========================================"

Write-Host "Pages   : $($results.Count)"
Write-Host "Success : $passed"
Write-Host "Failed  : $failed"
Write-Host "CSS     : $cssSuccess"

if ($failed -gt 0) {

    $results |
        Where-Object Resultat -eq "ECHEC" |
        Select-Object Page, Route, HTTP, Erreur |
        Format-List

}

if ($failed -eq 0 -and $cssSuccess) {

    Write-Host "[OK] ALL TESTS PASSED" `
        -ForegroundColor Green

    exit 0

}

Write-Host "[ECHEC] TESTS FAILED" `
    -ForegroundColor Red

exit 1
