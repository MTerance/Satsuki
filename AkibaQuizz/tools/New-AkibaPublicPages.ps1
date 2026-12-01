
# ==================================================
# AKIBA QUIZ SHOW
# New-AkibaPublicPages.ps1
# Version : 1.0.0
# Orchard Core : 3.0.1
# ==================================================

param(
    [string]$ReferenceArchive,
    [string]$OutputArchive
)

$ErrorActionPreference = "Stop"

Add-Type -AssemblyName System.IO.Compression.FileSystem

$root = Split-Path -Parent $PSScriptRoot

if (-not $ReferenceArchive) {
    $ReferenceArchive = Join-Path $root `
        "deployments\AkibaPortal.AfterReimport.zip"
}

if (-not $OutputArchive) {
    $OutputArchive = Join-Path $root `
        "deployments\AkibaPublicPages.Remaining.zip"
}

Write-Host ""
Write-Host "========================================"
Write-Host "AKIBA PUBLIC PAGES - REMAINING"
Write-Host "Version : 1.0.0"
Write-Host "========================================"

if (-not (Test-Path -LiteralPath $ReferenceArchive -PathType Leaf)) {
    throw "Archive de reference introuvable : $ReferenceArchive"
}

# --------------------------------------------------
# 1. Lecture de la Recipe de reference
# --------------------------------------------------

$source = (Resolve-Path -LiteralPath $ReferenceArchive).Path

$zip = [System.IO.Compression.ZipFile]::OpenRead($source)

try {

    $entry = $zip.GetEntry("Recipe.json")

    if ($null -eq $entry) {
        throw "Recipe.json introuvable."
    }

    $reader = New-Object System.IO.StreamReader($entry.Open())

    try {
        $reference = $reader.ReadToEnd() | ConvertFrom-Json
    }
    finally {
        $reader.Dispose()
    }

}
finally {
    $zip.Dispose()
}

$existing = @(foreach ($step in $reference.steps) {

    if ($step.name -eq "content") {

        foreach ($item in $step.data) {

            if ($item.ContentType -eq "AkibaPage") {
                $item
            }

        }

    }

})

if ($existing.Count -ne 4) {
    throw "Quatre contenus AkibaPage attendus."
}

foreach ($key in @("home", "le-jeu", "modes", "arcade")) {

    $matches = @(
        $existing | Where-Object {
            $_.AkibaPage.PageKey.Text -ceq $key
        }
    )

    if ($matches.Count -ne 1) {
        throw "Page de reference invalide : $key"
    }

    if (-not $matches[0].Published -or
        -not $matches[0].Latest -or
        $matches[0].AutoroutePart.Disabled) {
        throw "Etat de publication invalide : $key"
    }

}

$template = $existing | Where-Object {
    $_.AkibaPage.PageKey.Text -eq "le-jeu"
}

# --------------------------------------------------
# 2. Referentiel des nouvelles pages
# --------------------------------------------------

$eAcute = [char]0x00E9
$capitalEAcute = [char]0x00C9

$pages = @(
    @{
        Title = "Sugoroku"
        Key = "sugoroku"
        Path = "modes/sugoroku"
    },
    @{
        Title = "Les mascottes"
        Key = "mascottes"
        Path = "mascottes"
    },
    @{
        Title = "${capitalEAcute}v${eAcute}nements"
        Key = "evenements"
        Path = "evenements"
    },
    @{
        Title = "Sessions"
        Key = "sessions"
        Path = "sessions"
    },
    @{
        Title = "Classements"
        Key = "classements"
        Path = "classements"
    },
    @{
        Title = "Actualit${eAcute}s"
        Key = "actualites"
        Path = "actualites"
    },
    @{
        Title = "Galerie"
        Key = "galerie"
        Path = "galerie"
    },
    @{
        Title = "Comment jouer"
        Key = "comment-jouer"
        Path = "comment-jouer"
    },
    @{
        Title = "FAQ"
        Key = "faq"
        Path = "faq"
    },
    @{
        Title = "Contact"
        Key = "contact"
        Path = "contact"
    },
    @{
        Title = "Mentions l${eAcute}gales"
        Key = "mentions-legales"
        Path = "mentions-legales"
    }
)


# --------------------------------------------------
# 3. Generation d'identifiants deterministes
# --------------------------------------------------

function New-StableContentId {

    param(
        [Parameter(Mandatory = $true)]
        [string]$Seed
    )

    $sha = [System.Security.Cryptography.SHA256]::Create()

    try {

        $bytes = [System.Text.Encoding]::UTF8.GetBytes($Seed)

        $hash = $sha.ComputeHash($bytes)

        $hex = [System.BitConverter]::ToString($hash).
            Replace("-", "").
            ToLowerInvariant()

        return $hex.Substring(0, 26)

    }
    finally {
        $sha.Dispose()
    }

}

# --------------------------------------------------
# 4. Generation des contenus
# --------------------------------------------------

$now = [DateTime]::UtcNow.ToString("o")

$generated = @(foreach ($page in $pages) {

    $item = $template |
        ConvertTo-Json -Depth 100 |
        ConvertFrom-Json

    $item.ContentItemId = New-StableContentId `
        -Seed "akibaquizshow:public:content:$($page.Key)"

    $item.ContentItemVersionId = New-StableContentId `
        -Seed "akibaquizshow:public:version:v1:$($page.Key)"

    $item.DisplayText = $page.Title
    $item.Published = $true
    $item.Latest = $true

    $item.CreatedUtc = $now
    $item.ModifiedUtc = $now
    $item.PublishedUtc = $now

    $item.TitlePart.Title = $page.Title

    $item.AkibaPage.PageKey.Text = $page.Key

    $item.AliasPart.Alias = "akiba-$($page.Key)"

    $item.AutoroutePart.Path = $page.Path
    $item.AutoroutePart.SetHomepage = $false
    $item.AutoroutePart.Disabled = $false
    $item.AutoroutePart.RouteContainedItems = $false
    $item.AutoroutePart.Absolute = $false

    $item

})

if ($generated.Count -ne 11) {
    throw "Onze nouveaux contenus attendus."
}

# --------------------------------------------------
# 5. Controle des collisions
# --------------------------------------------------

$all = @($existing) + @($generated)

$inventory = @(foreach ($item in $all) {

    [PSCustomObject]@{
        Id = $item.ContentItemId
        VersionId = $item.ContentItemVersionId
        Title = $item.DisplayText
        PageKey = $item.AkibaPage.PageKey.Text
        Alias = $item.AliasPart.Alias
        Path = $item.AutoroutePart.Path
        Published = $item.Published
    }

})

foreach ($property in @(
    "Id",
    "VersionId",
    "PageKey",
    "Alias",
    "Path"
)) {

    $empty = @(
        $inventory | Where-Object {
            [string]::IsNullOrWhiteSpace(
                [string]($_.$property)
            )
        }
    )

    if ($empty.Count -gt 0) {
        throw "Valeur manquante : $property"
    }

    $duplicates = @(
        $inventory |
            Group-Object -Property $property |
            Where-Object Count -gt 1
    )

    if ($duplicates.Count -gt 0) {
        throw "Collision detectee : $property"
    }

    Write-Host "[OK] $property : aucune collision"

}

# --------------------------------------------------
# 5.1. Verification de l'encodage des titres
# --------------------------------------------------

$invalidTitles = @(
    $inventory | Where-Object {
        $_.Title -match '[\u00C3\u00C2\uFFFD]'
    }
)

if ($invalidTitles.Count -gt 0) {

    $invalidTitles |
        Select-Object Title, PageKey |
        Format-Table -AutoSize

    throw "Invalid title encoding detected."
}

Write-Host "[OK] Title encoding"

# --------------------------------------------------
# 6. Construction de la Recipe
# --------------------------------------------------

$recipe = [ordered]@{
    name = "AkibaPublicPages.Remaining"
    displayName = "Akiba Public Pages - Remaining"
    description = "Deployment of eleven Akiba public pages"
    author = "Akiba Quiz Show"
    version = "1.0.0"
    issetuprecipe = $false
    categories = @("AkibaQuiz")
    tags = @("AkibaPage", "PublicPortal")
    steps = @(
        [ordered]@{
            name = "content"
            data = @($generated)
        }
    )
}

# --------------------------------------------------
# 7. Creation du package ZIP
# --------------------------------------------------

$outputDirectory = Split-Path -Parent $OutputArchive

if (-not $outputDirectory) {
    $outputDirectory = (Get-Location).Path
    $OutputArchive = Join-Path $outputDirectory $OutputArchive
}

New-Item -ItemType Directory `
    -Path $outputDirectory `
    -Force | Out-Null

if (Test-Path -LiteralPath $OutputArchive) {
    throw "Le package existe deja : $OutputArchive"
}

$tempDirectory = Join-Path `
    ([System.IO.Path]::GetTempPath()) `
    ("AkibaPublicPages_" + [Guid]::NewGuid().ToString("N"))

New-Item -ItemType Directory `
    -Path $tempDirectory | Out-Null

try {

    $recipePath = Join-Path $tempDirectory "Recipe.json"

    $json = $recipe | ConvertTo-Json -Depth 100

    $encoding = New-Object System.Text.UTF8Encoding($false)

    [System.IO.File]::WriteAllText(
        $recipePath,
        $json,
        $encoding
    )

    Compress-Archive `
        -LiteralPath $recipePath `
        -DestinationPath $OutputArchive

}
finally {

    Remove-Item -LiteralPath $tempDirectory `
        -Recurse -Force

}

# --------------------------------------------------
# 8. Resultats
# --------------------------------------------------

Write-Host ""
Write-Host "NEW CONTENTS"

$generated | ForEach-Object {

    [PSCustomObject]@{
        Title = $_.DisplayText
        PageKey = $_.AkibaPage.PageKey.Text
        Alias = $_.AliasPart.Alias
        Path = $_.AutoroutePart.Path
    }

} | Format-Table -AutoSize

Write-Host "Existing  : $($existing.Count)"
Write-Host "Generated : $($generated.Count)"
Write-Host "Total     : $($all.Count)"
Write-Host "Package   : $OutputArchive"

Write-Host "[OK] Package generated" -ForegroundColor Green
