param([Parameter(Mandatory=$true)][string]$ExportFolder)
$ErrorActionPreference = 'Stop'
$manifest = Get-Content -LiteralPath (Join-Path $ExportFolder 'stage.json') -Raw | ConvertFrom-Json
function Assert-True([bool]$Condition, [string]$Message) {
    if (-not $Condition) { throw $Message }
    Write-Host "PASS - $Message"
}
Assert-True ($manifest.schemaVersion -eq 1) 'schemaVersion = 1'
Assert-True ($manifest.stageId -match '^uid://[a-z0-9]+$') 'UID de scene Godot'
Assert-True ($manifest.scenePath -match '^res://.+') 'Chemin de scene'
Assert-True ($manifest.captureRevision -cmatch '^[0-9a-f]{64}$') 'Revision de capture'
Assert-True ($manifest.map.imageFile -ceq 'stage.png') 'Nom du PNG'
$pngPath = Join-Path $ExportFolder 'stage.png'
[byte[]]$bytes = [System.IO.File]::ReadAllBytes($pngPath)
Assert-True ($bytes.Length -ge 24) 'PNG non vide'
Assert-True ([BitConverter]::ToString($bytes,0,8) -ceq '89-50-4E-47-0D-0A-1A-0A') 'Signature PNG'
Assert-True ([Text.Encoding]::ASCII.GetString($bytes,12,4) -ceq 'IHDR') 'En-tete IHDR'
function Read-UInt32BE([byte[]]$Data, [int]$Offset) {
    return [long]$Data[$Offset] * 16777216 + [long]$Data[$Offset+1] * 65536 + [long]$Data[$Offset+2] * 256 + [long]$Data[$Offset+3]
}
$w = Read-UInt32BE $bytes 16
$h = Read-UInt32BE $bytes 20
Assert-True (($w -eq $manifest.map.widthPx) -and ($h -eq $manifest.map.heightPx) -and ($w -ge 64) -and ($h -ge 64) -and ([Math]::Max($w,$h) -eq 2048)) 'Dimensions PNG/JSON et resolution'
$hash = (Get-FileHash -LiteralPath $pngPath -Algorithm SHA256).Hash.ToLowerInvariant()
Assert-True ($hash -ceq $manifest.map.imageSha256) 'SHA-256 du PNG'
$b = $manifest.map.bounds
$worldW = [double]$b.maxX - [double]$b.minX
$worldD = [double]$b.maxZ - [double]$b.minZ
Assert-True (($worldW -gt 0) -and ($worldD -gt 0)) 'Limites X/Z positives'
Assert-True ([Math]::Abs(($worldW / $worldD) / ($w / $h) - 1.0) -lt 0.0001) 'Ratio spatial et ratio image identiques'
Assert-True (($manifest.map.projection -ceq 'orthographic') -and ($manifest.map.imageXAxis -ceq '+X') -and ($manifest.map.imageYAxis -ceq '+Z')) 'Orientation orthographique'
Assert-True ([double]$manifest.map.geometryHeightRange.minY -le [double]$manifest.map.geometryHeightRange.maxY) 'Intervalle vertical'
Write-Host 'PASS - Paire JSON/PNG coherente. Verifier aussi visuellement le rendu dans Godot.'
