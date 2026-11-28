
# ============================================================
# AKIBAQUIZZ - RESET ORCHARD CORE
# Version : 3.0.0
# Orchard Core 3.0.1
# Windows PowerShell 5.1 / PowerShell 7
# ============================================================

param(
    [string]$ServiceName = "web",
    [switch]$Diagnostic,
    [switch]$Force,
    [switch]$NoPause
)

$ErrorActionPreference = "Stop"

$Version = "3.0.0"
$OrchardPath = "/app/App_Data"
$QuizPath = "/app/QuizData"

$Timestamp = Get-Date -Format "yyyyMMdd_HHmmss_fff"

$TranscriptStarted = $false
$ServiceStopped = $false
$ResetStarted = $false
$BackupRoot = $null
$LogFile = $null

function Write-Step {
    param([string]$Message)

    Write-Host ""
    Write-Host "========================================" -ForegroundColor Cyan
    Write-Host $Message -ForegroundColor Cyan
    Write-Host "========================================" -ForegroundColor Cyan
}

function Invoke-Docker {
    & docker @args

    if ($LASTEXITCODE -ne 0) {
        throw "Erreur Docker : $($args -join ' ')"
    }
}

function Get-Manifest {
    param([string]$Root)

    $Root = (Resolve-Path -LiteralPath $Root).Path
    $Manifest = @{}

    foreach ($File in (Get-ChildItem -LiteralPath $Root -File -Recurse -Force)) {

        $RelativePath = $File.FullName.Substring(
            $Root.Length
        ).TrimStart([char[]]"\/")

        $Manifest[$RelativePath] = (
            Get-FileHash -LiteralPath $File.FullName -Algorithm SHA256
        ).Hash
    }

    return $Manifest
}

function Compare-Manifest {
    param(
        [hashtable]$Before,
        [hashtable]$After
    )

    if ($Before.Count -ne $After.Count) {
        throw "Le nombre de fichiers a change."
    }

    foreach ($Key in $Before.Keys) {

        if (-not $After.ContainsKey($Key)) {
            throw "Fichier manquant : $Key"
        }

        if ($Before[$Key] -ne $After[$Key]) {
            throw "Fichier modifie : $Key"
        }

        Write-Host "[OK] $Key" -ForegroundColor Green
    }
}

function Test-Overlap {
    param([string]$A, [string]$B)

    $A = $A.Replace('\', '/').TrimEnd('/')
    $B = $B.Replace('\', '/').TrimEnd('/')

    return (
        ($A -eq $B) -or
        $A.StartsWith("$B/", [StringComparison]::OrdinalIgnoreCase) -or
        $B.StartsWith("$A/", [StringComparison]::OrdinalIgnoreCase)
    )
}

try {

    # --------------------------------------------------------
    # 01 - INITIALISATION
    # --------------------------------------------------------

    Set-Location -LiteralPath $PSScriptRoot

    $ProjectRoot = (Get-Location).Path

    $LogDirectory = Join-Path $ProjectRoot "logs"

    $BackupRoot = Join-Path $ProjectRoot `
        "backups\OrchardReset_$Timestamp"

    New-Item -ItemType Directory `
        -Path $LogDirectory -Force | Out-Null

    $LogFile = Join-Path $LogDirectory `
        "Reset-Orchard_$Timestamp.log"

    Start-Transcript -Path $LogFile | Out-Null

    $TranscriptStarted = $true

    Write-Step "AKIBAQUIZZ - RESET ORCHARD CORE"

    Write-Host "Version : $Version"
    Write-Host "Projet  : $ProjectRoot"

    # --------------------------------------------------------
    # 02 - VERIFICATION DOCKER
    # --------------------------------------------------------

    Write-Step "02 - Verification Docker"

    Invoke-Docker info --format "{{.ServerVersion}}"

    $ContainerIds = @(
        Invoke-Docker compose ps -a -q $ServiceName
    )

    if ($ContainerIds.Count -ne 1) {
        throw "Un seul conteneur web est attendu."
    }

    $ContainerId = $ContainerIds[0].Trim()

    $Inspection = (
        Invoke-Docker inspect $ContainerId |
            Out-String |
            ConvertFrom-Json
    )

    Write-Host "Conteneur : $($Inspection.Name)"

    # --------------------------------------------------------
    # 03 - VERIFICATION DES MONTAGES
    # --------------------------------------------------------

    Write-Step "03 - Verification des montages"

    $Mounts = @($Inspection.Mounts)

    $Mounts |
        Format-Table Type, Name, Source, Destination -AutoSize |
        Out-String -Width 250 |
        Write-Host

    $OrchardMount = $Mounts |
        Where-Object { $_.Destination -eq $OrchardPath } |
        Select-Object -First 1

    $QuizMount = $Mounts |
        Where-Object { $_.Destination -eq $QuizPath } |
        Select-Object -First 1

    if (-not $OrchardMount) {
        throw "Montage App_Data introuvable."
    }

    if (-not $QuizMount) {
        throw "Montage QuizData introuvable."
    }

    if (Test-Overlap $OrchardMount.Source $QuizMount.Source) {
        throw "Les espaces de stockage se chevauchent."
    }

    foreach ($Mount in $Mounts) {

        if ($Mount.Destination -eq $OrchardPath) {
            continue
        }

        if (Test-Overlap $Mount.Destination $OrchardPath) {
            throw "Montage imbrique dans App_Data detecte."
        }
    }

    switch ($OrchardMount.Type) {

        "volume" {
            $MountSpec = "type=volume,source=$($OrchardMount.Name),target=/orchard"
        }

        "bind" {
            $MountSpec = "type=bind,source=$($OrchardMount.Source),target=/orchard"
        }

        default {
            throw "Type de montage Orchard non supporte."
        }
    }

    Write-Host "[OK] Stockages distincts." -ForegroundColor Green

    # --------------------------------------------------------
    # 04 - PREPARATION
    # --------------------------------------------------------

    Write-Step "04 - Preparation"

    Invoke-Docker pull alpine:3.22

    # Verification non destructive.
    # Refuse la suppression si plusieurs tenants existent.

    $CheckCommand = @'
set -eu

test -d /orchard
test ! -L /orchard/Sites
test ! -L /orchard/tenants.json

if [ -d /orchard/Sites ]; then
    ls -la /orchard/Sites
fi

if [ -f /orchard/tenants.json ]; then
    cat /orchard/tenants.json
fi

if find /orchard -type l | grep -q .; then
    echo "Lien symbolique detecte."
    exit 1
fi

if find /orchard -iname '*quizz*.db*' -o -iname '*akibaquiz*.db*' | grep -q .; then
    echo "Base Quiz detectee dans App_Data."
    exit 1
fi
'@

    Invoke-Docker run --rm `
        --mount "$MountSpec,readonly" `
        alpine:3.22 `
        sh -c ($CheckCommand -replace "`r", "")

    if ($Diagnostic) {
        Write-Host "[OK] Diagnostic termine." -ForegroundColor Green
        return
    }

    # --------------------------------------------------------
    # 05 - CONFIRMATION
    # --------------------------------------------------------

    Write-Step "05 - Confirmation"

    Write-Host "Le tenant Default sera reinitialise."
    Write-Host "Les comptes et permissions Orchard seront perdus."
    Write-Host "Les bases Quiz seront sauvegardees."
    Write-Host "Arretez les autres processus utilisant les bases Quiz."

    if (-not $Force) {

        $Confirmation = Read-Host "Saisir RESET pour continuer"

        if ($Confirmation -cne "RESET") {
            Write-Host "Operation annulee."
            return
        }
    }

    # --------------------------------------------------------
    # 06 - ARRET DU SERVICE
    # --------------------------------------------------------

    Write-Step "06 - Arret Orchard Core"

    Invoke-Docker compose stop $ServiceName

    $ServiceStopped = $true

    # --------------------------------------------------------
    # 07 - SAUVEGARDES
    # --------------------------------------------------------

    Write-Step "07 - Sauvegarde des donnees"

    $QuizBackup = Join-Path $BackupRoot "QuizData"
    $OrchardBackup = Join-Path $BackupRoot "App_Data"
    $QuizVerification = Join-Path $BackupRoot "QuizVerification"

    New-Item -ItemType Directory `
        -Path $QuizBackup, $OrchardBackup, $QuizVerification `
        -Force | Out-Null

    Invoke-Docker cp `
        "${ContainerId}:${QuizPath}/." `
        $QuizBackup

    Invoke-Docker cp `
        "${ContainerId}:${OrchardPath}/." `
        $OrchardBackup

    foreach ($Database in @("Quizz.db", "Quizz.Bench.db")) {

        $DatabasePath = Join-Path $QuizBackup $Database

        if (-not (Test-Path -LiteralPath $DatabasePath -PathType Leaf)) {
            throw "Base absente de la sauvegarde : $Database"
        }

        if ((Get-Item -LiteralPath $DatabasePath).Length -eq 0) {
            throw "Base vide : $Database"
        }

        Write-Host "[OK] Sauvegarde : $Database" -ForegroundColor Green
    }

    $HashBefore = Get-Manifest -Root $QuizBackup

    $HashBefore |
        ConvertTo-Json |
        Set-Content (Join-Path $BackupRoot "SHA256_Before.json") `
            -Encoding UTF8

    # --------------------------------------------------------
    # 08 - VERIFICATION DES TENANTS
    # --------------------------------------------------------

    Write-Step "08 - Verification des tenants"

    $TenantsBackup = Join-Path $OrchardBackup "tenants.json"

    if (Test-Path -LiteralPath $TenantsBackup) {

        $Tenants = Get-Content -LiteralPath $TenantsBackup -Raw |
            ConvertFrom-Json

        if ($null -eq $Tenants) {
            throw "Configuration tenants.json invalide."
        }

        $TenantNames = @(
            $Tenants.PSObject.Properties.Name
        )

        $OtherTenants = @(
            $TenantNames |
                Where-Object { $_ -ne "Default" }
        )

        if ($OtherTenants.Count -gt 0) {
            throw "Plusieurs tenants detectes. Reset annule."
        }

        Write-Host "Tenants : $($TenantNames -join ', ')"
    }

    $SitesBackup = Join-Path $OrchardBackup "Sites"

    if (Test-Path -LiteralPath $SitesBackup) {

        $OtherSites = @(
            Get-ChildItem -LiteralPath $SitesBackup -Force |
                Where-Object { $_.Name -ne "Default" }
        )

        if ($OtherSites.Count -gt 0) {
            throw "Autres sites detectes. Reset annule."
        }
    }

    # Verification de la sauvegarde avant suppression.

    Invoke-Docker cp `
        "${ContainerId}:${QuizPath}/." `
        $QuizVerification

    Compare-Manifest `
        -Before $HashBefore `
        -After (Get-Manifest -Root $QuizVerification)

    # --------------------------------------------------------
    # 09 - RESET ORCHARD CORE
    # --------------------------------------------------------

    Write-Step "09 - Reset Orchard Core"

    $ResetCommand = @'
set -eu

test -d /orchard
test ! -L /orchard/Sites
test ! -L /orchard/tenants.json

if find /orchard -type l | grep -q .; then
    echo "Lien symbolique detecte."
    exit 1
fi

if find /orchard -iname '*quizz*.db*' -o -iname '*akibaquiz*.db*' | grep -q .; then
    echo "Base Quiz detectee. Reset annule."
    exit 1
fi

if [ -d /orchard/Sites ]; then
    if find /orchard/Sites -mindepth 1 -maxdepth 1 ! -name Default | grep -q .; then
        echo "Autre tenant detecte."
        exit 1
    fi
fi

if [ -d /orchard/Sites/Default ]; then
    rm -rf /orchard/Sites/Default
    echo "Tenant Default supprime."
else
    echo "Tenant Default deja absent."
fi

if [ -f /orchard/tenants.json ]; then
    rm -f /orchard/tenants.json
    echo "tenants.json supprime."
else
    echo "tenants.json deja absent."
fi

test ! -e /orchard/tenants.json
test ! -e /orchard/Sites/Default

echo "Reset Orchard termine."
'@

    $ResetStarted = $true

    Invoke-Docker run --rm `
        --mount $MountSpec `
        alpine:3.22 `
        sh -c ($ResetCommand -replace "`r", "")

    # --------------------------------------------------------
    # 10 - VERIFICATION DES BASES QUIZ
    # --------------------------------------------------------

    Write-Step "10 - Verification SHA256"

    $QuizAfterReset = Join-Path $BackupRoot "QuizAfterReset"

    New-Item -ItemType Directory `
        -Path $QuizAfterReset -Force | Out-Null

    Invoke-Docker cp `
        "${ContainerId}:${QuizPath}/." `
        $QuizAfterReset

    $HashAfter = Get-Manifest -Root $QuizAfterReset

    Compare-Manifest `
        -Before $HashBefore `
        -After $HashAfter

    $HashAfter |
        ConvertTo-Json |
        Set-Content (Join-Path $BackupRoot "SHA256_After.json") `
            -Encoding UTF8

    Write-Host "[OK] Donnees Quiz identiques." -ForegroundColor Green

    # --------------------------------------------------------
    # 11 - REDEMARRAGE
    # --------------------------------------------------------

    Write-Step "11 - Redemarrage Orchard"

    Invoke-Docker compose start $ServiceName

    $ServiceStopped = $false

    Start-Sleep -Seconds 5

    Invoke-Docker compose ps -a

    Invoke-Docker compose logs --tail 40 $ServiceName

    # --------------------------------------------------------
    # 12 - RESULTAT
    # --------------------------------------------------------

    Write-Step "RESET TERMINE"

    Write-Host "[OK] Tenant Default reinitialise." -ForegroundColor Green
    Write-Host "[OK] tenants.json reinitialise." -ForegroundColor Green
    Write-Host "[OK] Bases Quiz conservees." -ForegroundColor Green

    Write-Host ""
    Write-Host "Sauvegarde : $BackupRoot"
    Write-Host "Journal    : $LogFile"
    Write-Host ""
    Write-Host "Ouvrir : http://localhost:8092/" -ForegroundColor Cyan

}
catch {

    Write-Step "ECHEC DU RESET"

    Write-Host $_.Exception.Message -ForegroundColor Red

    Write-Host "Ligne : $($_.InvocationInfo.ScriptLineNumber)"
    Write-Host "Commande : $($_.InvocationInfo.Line)"
    Write-Host $_.ScriptStackTrace

    if ($ServiceStopped) {
        Write-Host "Le service peut etre arrete." -ForegroundColor Yellow
    }

    if ($ResetStarted) {
        Write-Host "Le reset a commence." -ForegroundColor Yellow
        Write-Host "Verifier les sauvegardes avant redemarrage."
    }

    Write-Host "Sauvegarde : $BackupRoot"
    Write-Host "Journal    : $LogFile"

}
finally {

    if ($TranscriptStarted) {

        try {
            Stop-Transcript | Out-Null
        }
        catch {
            Write-Warning "Erreur de fermeture du journal."
        }
    }

    if (-not $NoPause) {
        Write-Host ""
        Read-Host "Appuyez sur ENTREE pour terminer" | Out-Null
    }
}
