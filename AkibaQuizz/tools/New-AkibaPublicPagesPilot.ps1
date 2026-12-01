
# ==================================================
# AKIBA QUIZ SHOW
# New-AkibaPublicPagesPilot.ps1
# Version : 1.0.0
# Orchard Core : 3.0.1
# ==================================================

$ErrorActionPreference = "Stop"

$root = Split-Path $PSScriptRoot -Parent

$source = Join-Path $root "AkibaPortalReference.zip"

$outputDirectory = Join-Path $root "deployments"

$outputZip = Join-Path $outputDirectory `
    "AkibaPublicPages.Pilot.zip"

$temp = Join-Path ([System.IO.Path]::GetTempPath()) `
    ("AkibaPilot-" + [Guid]::NewGuid().ToString("N"))

if (-not (Test-Path -LiteralPath $source)) {
    throw "Archive de reference introuvable : $source"
}

New-Item -ItemType Directory `
    -Path $outputDirectory -Force | Out-Null

try {

    $referenceDirectory = Join-Path $temp "reference"
    $packageDirectory = Join-Path $temp "package"

    Expand-Archive `
        -LiteralPath $source `
        -DestinationPath $referenceDirectory

    New-Item -ItemType Directory `
        -Path $packageDirectory -Force | Out-Null

    $referencePath = Join-Path `
        $referenceDirectory "Recipe.json"

    $reference = Get-Content `
        -LiteralPath $referencePath `
        -Raw -Encoding UTF8 | ConvertFrom-Json

    $contentStep = $reference.steps |
        Where-Object { $_.name -eq "content" } |
        Select-Object -First 1

    if ($null -eq $contentStep) {
        throw "Etape content introuvable."
    }

    $template = $contentStep.data |
        Where-Object {
            $_.ContentType -eq "AkibaPage" -and
            $_.AkibaPage.PageKey.Text -eq "le-jeu"
        } |
        Select-Object -First 1

    if ($null -eq $template) {
        throw "Content Item de reference introuvable."
    }

    $pages = @(
        @{
            Title = "Modes de jeu"
            Key = "modes"
            Alias = "akiba-modes"
            Path = "modes"
            Id = "7m4d2s8k5w3h9n6x2c8q4r5tz"
            VersionId = "8n5e3t9m6x4j2p7y3d9r5s6vw"
        },
        @{
            Title = "Arcade"
            Key = "arcade"
            Alias = "akiba-arcade"
            Path = "modes/arcade"
            Id = "7a4c2d8k5w3h9n6x2c8q4r5tz"
            VersionId = "8b5d3e9m6x4j2p7y3d9r5s6vw"
        }
    )

    $timestamp = [DateTime]::UtcNow.ToString("o")

    $items = @(foreach ($page in $pages) {

        $item = $template |
            ConvertTo-Json -Depth 100 |
            ConvertFrom-Json

        $item.ContentItemId = $page.Id
        $item.ContentItemVersionId = $page.VersionId

        $item.DisplayText = $page.Title
        $item.ContentType = "AkibaPage"

        $item.Latest = $true
        $item.Published = $true

        $item.CreatedUtc = $timestamp
        $item.ModifiedUtc = $timestamp
        $item.PublishedUtc = $timestamp

        $item.TitlePart.Title = $page.Title
        $item.AkibaPage.PageKey.Text = $page.Key
        $item.AliasPart.Alias = $page.Alias

        $item.AutoroutePart.Path = $page.Path
        $item.AutoroutePart.SetHomepage = $false
        $item.AutoroutePart.Disabled = $false
        $item.AutoroutePart.Absolute = $false
        $item.AutoroutePart.RouteContainedItems = $false

        $item
    })

    $recipe = [ordered]@{
        name = "AkibaPublicPages.Pilot"
        displayName = "Akiba Public Pages - Pilot"
        description = "Pilot deployment of public pages"
        author = "Akiba Quiz Show"
        website = ""
        version = "1.0.0"
        issetuprecipe = $false
        categories = @("AkibaQuiz")
        tags = @("AkibaPage", "Pilot")
        steps = @(
            [ordered]@{
                name = "content"
                data = $items
            }
        )
    }

    $recipePath = Join-Path `
        $packageDirectory "Recipe.json"

    $json = $recipe | ConvertTo-Json -Depth 100

    $utf8 = New-Object System.Text.UTF8Encoding($false)

    [System.IO.File]::WriteAllText(
        $recipePath,
        $json,
        $utf8
    )

    if (Test-Path -LiteralPath $outputZip) {
        Remove-Item -LiteralPath $outputZip -Force
    }

    Compress-Archive `
        -LiteralPath $recipePath `
        -DestinationPath $outputZip

    Write-Host ""
    Write-Host "========================================"
    Write-Host "AKIBA PUBLIC PAGES - PILOT"
    Write-Host "Version : 1.0.0"
    Write-Host "========================================"

    $items | ForEach-Object {
        [PSCustomObject]@{
            Title = $_.DisplayText
            PageKey = $_.AkibaPage.PageKey.Text
            Alias = $_.AliasPart.Alias
            Path = $_.AutoroutePart.Path
        }
    } | Format-Table -AutoSize

    Write-Host "Contents : $($items.Count)"
    Write-Host "Package  : $outputZip"
    Write-Host "[OK] Package generated"

}
finally {

    if (Test-Path -LiteralPath $temp) {
        Remove-Item -LiteralPath $temp `
            -Recurse -Force
    }
}
