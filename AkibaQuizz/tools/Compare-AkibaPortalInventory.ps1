
# ==================================================
# AKIBA QUIZ SHOW
# Compare-AkibaPortalInventory.ps1
# Version : 1.0.0
# Orchard Core : 3.0.1
# ==================================================

param(
    [string]$BeforeArchive,
    [string]$AfterArchive
)

$ErrorActionPreference = "Stop"

$root = Split-Path -Parent $PSScriptRoot

if (-not $BeforeArchive) {
    $BeforeArchive = Join-Path $root `
        "deployments\AkibaPortal.BeforeReimport.zip"
}

if (-not $AfterArchive) {
    $AfterArchive = Join-Path $root `
        "deployments\AkibaPortal.AfterReimport.zip"
}

$inventoryScript = Join-Path $PSScriptRoot `
    "Get-AkibaPortalInventory.ps1"

$before = @(
    & $inventoryScript -ArchivePath $BeforeArchive
)

$after = @(
    & $inventoryScript -ArchivePath $AfterArchive
)

Write-Host ""
Write-Host "========================================"
Write-Host "AKIBA PORTAL - IDEMPOTENCE TEST"
Write-Host "Version : 1.0.0"
Write-Host "========================================"

Write-Host "Before : $($before.Count)"
Write-Host "After  : $($after.Count)"

$checks = New-Object `
    'System.Collections.Generic.List[object]'

function Add-Check {
    param(
        [string]$Page,
        [string]$Property,
        $Expected,
        $Actual
    )

    $success = $Expected -ceq $Actual

    $checks.Add([PSCustomObject]@{
        Page = $Page
        Property = $Property
        Expected = $Expected
        Actual = $Actual
        Resultat = if ($success) {
            "OK"
        } else {
            "ECHEC"
        }
    })
}

# Verification du nombre de contenus

Add-Check "GLOBAL" "BeforeCount" 4 $before.Count
Add-Check "GLOBAL" "AfterCount" 4 $after.Count

# Verification des doublons

foreach ($property in @(
    "Id",
    "PageKey",
    "Alias",
    "Path"
)) {

    $beforeDuplicates = @(
        $before |
            Group-Object -Property $property |
            Where-Object Count -gt 1
    )

    $afterDuplicates = @(
        $after |
            Group-Object -Property $property |
            Where-Object Count -gt 1
    )

    Add-Check "GLOBAL" `
        "BeforeDuplicate_$property" `
        0 $beforeDuplicates.Count

    Add-Check "GLOBAL" `
        "AfterDuplicate_$property" `
        0 $afterDuplicates.Count
}

# Proprietes fonctionnelles

$properties = @(
    "Id",
    "Title",
    "PageKey",
    "Alias",
    "Path",
    "Published",
    "Latest",
    "Disabled"
)

$versionChanges = @(
    foreach ($item in $before) {

        $matches = @(
            $after |
                Where-Object {
                    $_.PageKey -ceq $item.PageKey
                }
        )

        Add-Check $item.PageKey `
            "Occurrence" 1 $matches.Count

        if ($matches.Count -ne 1) {
            continue
        }

        $current = $matches[0]

        foreach ($property in $properties) {

            Add-Check `
                $item.PageKey `
                $property `
                $item.$property `
                $current.$property
        }

        [PSCustomObject]@{
            Page = $item.PageKey
            BeforeVersion = $item.VersionId
            AfterVersion = $current.VersionId
            Changed = (
                $item.VersionId -cne $current.VersionId
            )
        }
    }
)

# Verification des contenus inattendus

foreach ($item in $after) {

    $matches = @(
        $before |
            Where-Object {
                $_.PageKey -ceq $item.PageKey
            }
    )

    Add-Check $item.PageKey `
        "ExistsInBefore" 1 $matches.Count
}

# Affichage des resultats

Write-Host ""
Write-Host "FUNCTIONAL CHECKS"

$checks |
    Format-Table Page, Property, Expected,
        Actual, Resultat -AutoSize

Write-Host ""
Write-Host "VERSION CHECKS"

$versionChanges |
    Format-Table -AutoSize

$failed = @(
    $checks |
        Where-Object Resultat -eq "ECHEC"
)

$passed = $checks.Count - $failed.Count

$changedVersions = @(
    $versionChanges |
        Where-Object Changed -eq $true
).Count

Write-Host ""
Write-Host "========================================"
Write-Host "IDEMPOTENCE SUMMARY"
Write-Host "========================================"

Write-Host "Before          : $($before.Count)"
Write-Host "After           : $($after.Count)"
Write-Host "Checks          : $($checks.Count)"
Write-Host "Success         : $passed"
Write-Host "Failed          : $($failed.Count)"
Write-Host "ChangedVersions : $changedVersions"

if ($failed.Count -gt 0) {

    Write-Host "[ECHEC] FUNCTIONAL IDEMPOTENCE" `
        -ForegroundColor Red

    $failed | Format-List

    exit 1
}

Write-Host "[OK] FUNCTIONAL IDEMPOTENCE" `
    -ForegroundColor Green

if ($changedVersions -eq 0) {

    Write-Host "[OK] VERSION IDS UNCHANGED" `
        -ForegroundColor Green

} else {

    Write-Host "[INFO] VERSION IDS CHANGED" `
        -ForegroundColor Yellow
}

exit 0
