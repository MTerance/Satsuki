
param(
    [string]$BaseUrl = "http://localhost:8093",

    [ValidateSet(200, 503)]
    [int]$ExpectedReadiness = 200,

    [string]$Scenario = "HT-01",

    [int]$TimeoutSeconds = 10
)

$ErrorActionPreference = "Stop"

$Version = "1.0.0"

$BaseUrl = $BaseUrl.TrimEnd("/")

function Test-HealthEndpoint {

    param(
        [string]$Endpoint,
        [int]$ExpectedHttp,
        [string]$ExpectedStatus
    )

    $http = 0
    $status = ""
    $jsonValid = $false
    $noStore = $false
    $contractValid = $false
    $errorMessage = ""

    $bodyFile = [System.IO.Path]::GetTempFileName()
    $headersFile = [System.IO.Path]::GetTempFileName()

    $timer = [System.Diagnostics.Stopwatch]::StartNew()

    try {

        $httpResult = & curl.exe `
            --silent `
            --show-error `
            --max-time $TimeoutSeconds `
            --dump-header $headersFile `
            --output $bodyFile `
            --write-out '%{http_code}' `
            "$BaseUrl$Endpoint"

        $curlExitCode = $LASTEXITCODE

        if ($curlExitCode -ne 0) {
            throw "curl exit code: $curlExitCode"
        }

        $http = [int]$httpResult

        $headers = Get-Content $headersFile -Raw

        $body = Get-Content $bodyFile -Raw -Encoding UTF8

        $noStore = (
            $headers -match '(?im)^Cache-Control:.*\bno-store\b'
        )

        $jsonContentType = (
            $headers -match '(?im)^Content-Type:\s*application/json\b'
        )

        if ($jsonContentType) {

            $json = ConvertFrom-Json `
                -InputObject $body `
                -ErrorAction Stop

            $jsonValid = $true

            $status = [string]$json.status

            $properties = @(
                $json.PSObject.Properties.Name
            )

            if ($Endpoint -eq "/api/health") {

                $expectedProperties = @(
                    "status",
                    "application",
                    "timestamp"
                )

                $differences = @(
                    Compare-Object `
                        -ReferenceObject $expectedProperties `
                        -DifferenceObject $properties
                )

                $parsedTimestamp = [DateTimeOffset]::MinValue

                $timestampValid = [DateTimeOffset]::TryParse(
                    [string]$json.timestamp,
                    [ref]$parsedTimestamp
                )

                $contractValid = (
                    $differences.Count -eq 0 -and
                    $json.application -eq "Akiba Quiz REST API" -and
                    $timestampValid
                )
            }
            else {

                $contractValid = (
                    $properties.Count -eq 1 -and
                    $properties[0] -eq "status"
                )
            }
        }
    }
    catch {

        $errorMessage = $_.Exception.Message
    }
    finally {

        $timer.Stop()

        Remove-Item $bodyFile `
            -Force -ErrorAction SilentlyContinue

        Remove-Item $headersFile `
            -Force -ErrorAction SilentlyContinue
    }

    $passed = (
        $http -eq $ExpectedHttp -and
        $status -ceq $ExpectedStatus -and
        $jsonValid -and
        $noStore -and
        $contractValid -and
        [string]::IsNullOrEmpty($errorMessage)
    )

    [PSCustomObject]@{
        Scenario = $Scenario
        Endpoint = $Endpoint
        ExpectedHttp = $ExpectedHttp
        HTTP = $http
        ExpectedStatus = $ExpectedStatus
        Status = $status
        JSON = $jsonValid
        NoStore = $noStore
        Contract = $contractValid
        DurationMs = [Math]::Round(
            $timer.Elapsed.TotalMilliseconds, 2
        )
        Resultat = if ($passed) {
            "OK"
        } else {
            "ECHEC"
        }
        Error = $errorMessage
    }
}

Write-Host ""
Write-Host "========================================"
Write-Host "AKIBAQUIZZ - HEALTH ENDPOINT TESTS"
Write-Host "========================================"
Write-Host "Version  : $Version"
Write-Host "Scenario : $Scenario"
Write-Host "Base URL : $BaseUrl"
Write-Host "Readiness: $ExpectedReadiness"
Write-Host ""

$readinessStatus = if ($ExpectedReadiness -eq 200) {
    "Healthy"
} else {
    "Unhealthy"
}

$results = @(

    Test-HealthEndpoint `
        -Endpoint "/api/health" `
        -ExpectedHttp 200 `
        -ExpectedStatus "Healthy"

    Test-HealthEndpoint `
        -Endpoint "/api/health/live" `
        -ExpectedHttp 200 `
        -ExpectedStatus "Healthy"

    Test-HealthEndpoint `
        -Endpoint "/api/health/ready" `
        -ExpectedHttp $ExpectedReadiness `
        -ExpectedStatus $readinessStatus
)

$results |
    Select-Object `
        Endpoint,
        ExpectedHttp,
        HTTP,
        Status,
        JSON,
        NoStore,
        Contract,
        DurationMs,
        Resultat |
    Format-Table -AutoSize

$failed = @(
    $results |
        Where-Object Resultat -eq "ECHEC"
)

$success = $results.Count - $failed.Count

Write-Host ""
Write-Host "Total  : $($results.Count)"
Write-Host "Succes : $success"
Write-Host "Echecs : $($failed.Count)"

if ($failed.Count -gt 0) {

    $failed | Format-List

    exit 1
}

Write-Host ""
Write-Host "[SUCCESS] All health tests passed." `
    -ForegroundColor Green

exit 0
