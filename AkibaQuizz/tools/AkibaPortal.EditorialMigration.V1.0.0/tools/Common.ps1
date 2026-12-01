Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
function Invoke-Docker {
    & docker @args
    if ($LASTEXITCODE -ne 0) { throw "Docker failed (exit $LASTEXITCODE): $($args[0])" }
}
function Get-OrchardMount([string]$Container) {
    $inspect = (Invoke-Docker inspect $Container | Out-String) | ConvertFrom-Json
    $i = @($inspect)[0]
    if (-not $i.State.Running) { throw 'Expected a running DEV container.' }
    $m = @($i.Mounts | Where-Object Destination -eq '/app/App_Data')
    $q = @($i.Mounts | Where-Object Destination -eq '/app/QuizData')
    if ($m.Count -ne 1 -or $m[0].Type -ne 'volume' -or $q.Count -ne 1 -or $q[0].Type -ne 'bind' -or $m[0].Source -eq $q[0].Source) { throw 'Unexpected mounts. Stop and inspect; no changes made.' }
    if (@($i.Config.Env | Where-Object { $_ -eq 'AKIBA_DB_PATH=/app/QuizData/Quizz.db' }).Count -ne 1) { throw 'Unexpected quiz DB location.' }
    if ($m[0].Name -ne 'akiba-quiz-dev_orchard-data') { throw 'Unexpected DEV volume name.' }
    return $m[0].Name
}
function Assert-VolumeIdle([string]$Volume) {
    $active = @(Invoke-Docker ps -q --filter "volume=$Volume")
    if ($active.Count -gt 0) { throw 'Another running container uses Orchard volume.' }
}
function Read-Recipe([string]$Path) {
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $z = [IO.Compression.ZipFile]::OpenRead((Resolve-Path -LiteralPath $Path).Path)
    try {
        $e = $z.GetEntry('Recipe.json')
        if ($null -eq $e) { throw 'Recipe.json missing.' }
        $reader = [IO.StreamReader]::new($e.Open(),[Text.Encoding]::UTF8)
        try { return ($reader.ReadToEnd() | ConvertFrom-Json) } finally { $reader.Dispose() }
    } finally { $z.Dispose() }
}
function Get-Pages($Recipe) {
    foreach ($s in @($Recipe.steps | Where-Object name -eq 'content')) {
        foreach ($p in @($s.data | Where-Object ContentType -eq 'AkibaPage')) { $p }
    }
}

# V1.0.2 - Backup without writable Windows bind mount

function New-OrchardVolumeBackup {

    [CmdletBinding()]
    param(
        [Parameter(Mandatory=$true)]
        [string]$Volume,

        [Parameter(Mandatory=$true)]
        [string]$Destination,

        [string]$HelperImage = "alpine:3.22"
    )

    $Destination = [IO.Path]::GetFullPath($Destination)
    $partial = "${Destination}.partial"

    if (Test-Path -LiteralPath $Destination) {
        throw "Backup archive already exists: $Destination"
    }

    if (Test-Path -LiteralPath $partial) {
        throw "Partial backup already exists: $partial"
    }

    Assert-VolumeIdle $Volume

    $containerId = $null

    try {

        Write-Host "[INFO] Creating backup container"

        $containerId = (
            Invoke-Docker create `
                --mount "type=volume,source=$Volume,target=/source,readonly" `
                $HelperImage `
                sh -ec 'tar -czf /tmp/orchard-app-data.tar.gz -C /source .; tar -tzf /tmp/orchard-app-data.tar.gz >/dev/null' |
            Out-String
        ).Trim()

        if ([string]::IsNullOrWhiteSpace($containerId)) {
            throw "Backup container was not created."
        }

        Write-Host "[INFO] Creating and validating archive"

        Invoke-Docker start -a $containerId | Out-Null

        $exitCode = (
            Invoke-Docker inspect `
                --format '{{.State.ExitCode}}' `
                $containerId |
            Out-String
        ).Trim()

        if ($exitCode -ne "0") {
            throw "Backup container failed: $exitCode"
        }

        Write-Host "[INFO] Copying archive to Windows"

        Invoke-Docker cp `
            "${containerId}:/tmp/orchard-app-data.tar.gz" `
            $partial | Out-Null

        if (-not (Test-Path -LiteralPath $partial -PathType Leaf)) {
            throw "Backup archive not found after copy."
        }

        $file = Get-Item -LiteralPath $partial

        if ($file.Length -le 0) {
            throw "Backup archive is empty."
        }

        Move-Item `
            -LiteralPath $partial `
            -Destination $Destination

        Write-Host "[OK] Backup archive created" `
            -ForegroundColor Green

        Write-Host "Path : $Destination"
        Write-Host "Size : $($file.Length) bytes"

    }
    finally {

        if (-not [string]::IsNullOrWhiteSpace($containerId)) {

            try {
                Invoke-Docker rm -f $containerId | Out-Null
            }
            catch {
                Write-Warning "Unable to remove backup container: $containerId"
            }
        }

        if (Test-Path -LiteralPath $partial) {
            Remove-Item -LiteralPath $partial -Force
        }
    }
}
