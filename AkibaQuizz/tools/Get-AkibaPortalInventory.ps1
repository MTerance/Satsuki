
# ==================================================
# AKIBA QUIZ SHOW
# Get-AkibaPortalInventory.ps1
# Version : 1.0.0
# Orchard Core : 3.0.1
# ==================================================

param(
    [Parameter(Mandatory = $true)]
    [string]$ArchivePath
)

$ErrorActionPreference = "Stop"

Add-Type -AssemblyName System.IO.Compression.FileSystem

$resolvedPath = (
    Resolve-Path -LiteralPath $ArchivePath
).Path

$zip = [System.IO.Compression.ZipFile]::OpenRead(
    $resolvedPath
)

try {

    $entry = $zip.GetEntry("Recipe.json")

    if ($null -eq $entry) {
        throw "Recipe.json introuvable."
    }

    $reader = New-Object System.IO.StreamReader(
        $entry.Open()
    )

    try {
        $recipe = $reader.ReadToEnd() |
            ConvertFrom-Json
    }
    finally {
        $reader.Dispose()
    }

    $contentSteps = @(
        $recipe.steps |
            Where-Object { $_.name -eq "content" }
    )

    if ($contentSteps.Count -eq 0) {
        throw "Aucune etape content trouvee."
    }

    $items = @(foreach ($step in $contentSteps) {

        foreach ($item in $step.data) {

            if ($item.ContentType -eq "AkibaPage") {

                [PSCustomObject]@{
                    Title = $item.DisplayText
                    Id = $item.ContentItemId
                    VersionId = $item.ContentItemVersionId
                    PageKey = $item.AkibaPage.PageKey.Text
                    Alias = $item.AliasPart.Alias
                    Path = $item.AutoroutePart.Path
                    Published = $item.Published
                    Latest = $item.Latest
                    Disabled = $item.AutoroutePart.Disabled
                }

            }
        }
    })

    $items | Sort-Object PageKey

}
finally {
    $zip.Dispose()
}
