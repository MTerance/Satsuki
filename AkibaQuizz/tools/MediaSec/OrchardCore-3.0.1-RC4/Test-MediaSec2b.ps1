#requires -Version 7.0
[CmdletBinding()]
param(
    [string]$CheckoutRoot = (Join-Path $PSScriptRoot 'oc'),
    [switch]$ReuseVerifiedCheckout,
    [string]$CloneFromVerifiedCheckout
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$PSNativeCommandUseErrorActionPreference = $false
$root = $PSScriptRoot
$checkout = [IO.Path]::GetFullPath($CheckoutRoot)
$rid = [System.Runtime.InteropServices.RuntimeInformation]::RuntimeIdentifier
if ($rid -notin @('win-x64','linux-x64','win-arm64','linux-arm64')) { throw "RID non couvert : $rid" }
foreach ($tool in @('git','dotnet')) {
    if (-not (Get-Command $tool -CommandType Application -ErrorAction SilentlyContinue)) { throw "$tool absent" }
}
if ($ReuseVerifiedCheckout -and $CloneFromVerifiedCheckout) { throw "Choisir une seule option de copie." }
if ($ReuseVerifiedCheckout) {
    if (-not $PSBoundParameters.ContainsKey('CheckoutRoot') -or -not (Test-Path -LiteralPath $checkout -PathType Container)) {
        throw 'Pour reutiliser une copie, fournir explicitement CheckoutRoot et ReuseVerifiedCheckout.'
    }
} elseif (Test-Path -LiteralPath $checkout) {
    throw 'Choisir un nouveau CheckoutRoot inexistant. Ne pas ecraser un depot.'
}
if (Test-Path -LiteralPath (Join-Path $checkout 'AkibaQuiz.slnx')) { throw 'Ne pas utiliser le depot AkibaQuizz.' }
$parent = [IO.DirectoryInfo]::new([IO.Path]::GetDirectoryName($checkout))
while ($null -ne $parent) {
    if (Test-Path -LiteralPath (Join-Path $parent.FullName 'AkibaQuiz.slnx')) { throw 'Ne pas utiliser le depot AkibaQuizz.' }
    $parent = $parent.Parent
}
$reportDir = Join-Path $root 'reports'
New-Item -ItemType Directory -Force -Path $reportDir | Out-Null
$stamp = (Get-Date -Format 'yyyyMMdd-HHmmss-fff') + '-' + [Guid]::NewGuid().ToString('N').Substring(0,6)
$summaryPath = Join-Path $reportDir "MEDIA-SEC2b-Qualification-$stamp.json"
$resultsPath = Join-Path $reportDir "Integration-$stamp.json"

function Run-Command([string]$Exe,[string[]]$Arguments,[string]$Label) {
    $log = Join-Path $reportDir "$Label-$stamp.log"
    Write-Host "`n===== $Label =====" -ForegroundColor Cyan
    & $Exe @Arguments 2>&1 | Tee-Object -FilePath $log | ForEach-Object { Write-Host $_ }
    if ($LASTEXITCODE -ne 0) { throw "$Label KO ($LASTEXITCODE)" }
    return $log
}

# Git may materialize CRLF on Windows according to repository attributes.
# Preserve every byte except CR immediately followed by LF (no decoding,
# whitespace stripping, BOM removal or acceptance of other changes).
function Get-LfSha256([string]$Path) {
    $bytes = [IO.File]::ReadAllBytes($Path)
    $normalized = [byte[]]::new($bytes.Length)
    $count = 0
    for ($i = 0; $i -lt $bytes.Length; $i++) {
        if ($bytes[$i] -eq 13 -and ($i + 1) -lt $bytes.Length -and $bytes[$i + 1] -eq 10) {
            continue
        }
        $normalized[$count] = $bytes[$i]
        $count++
    }
    $sha = [System.Security.Cryptography.SHA256]::Create()
    try { return [Convert]::ToHexString($sha.ComputeHash($normalized, 0, $count)).ToLowerInvariant() }
    finally { $sha.Dispose() }
}

function Forbidden([string]$name) {
    return $name -match '^(?:SixLabors\.ImageSharp(?:\.|/)|OrchardCore\.Media\.ImageSharp(?:V[0-9]+)?(?:\.|/)|OrchardCore\.Media\.(?:Azure|AmazonS3)(?:\.|/)|Azure\.Storage\.Blobs(?:\.|/)|AWSSDK\.S3(?:\.|/))'
}

function Check-Graph([string]$path, [bool]$RequireRid) {
    $a = Get-Content -Raw -LiteralPath $path | ConvertFrom-Json -AsHashtable
    $keys = @($a['libraries'].Keys | Sort-Object)
    $bad = @($keys | Where-Object { Forbidden ([string]$_) })
    if ($bad.Count -ne 0) { throw "Dependances interdites : $($bad -join ', ')" }
    $target = "net10.0/$rid"
    $targets = @($a['targets'].Keys)
    if ($targets.Count -eq 0 -or ($RequireRid -and $target -notin $targets)) { throw "Cible runtime absente : $target" }
    foreach ($tfm in $targets) {
        foreach ($key in @('NetVips/3.2.0','NetVips.Native/8.18.8','MySqlConnector/2.6.1','System.Security.Cryptography.Pkcs/10.0.13')) {
            if ($key -notin $a['targets'][$tfm].Keys) { throw "Package attendu absent : $key ($tfm)" }
        }
        foreach ($key in $a['targets'][$tfm].Keys) {
            if (Forbidden ([string]$key)) { throw "Cible avec dependance interdite : $key" }
        }
    }
    # Null/missing/empty logs are legal; never index a null item.
    $entries = $a['logs']
    if ($null -ne $entries) {
        foreach ($entry in $entries) {
            if ($null -eq $entry -or $entry -isnot [System.Collections.IDictionary]) { throw 'Diagnostic NuGet invalide.' }
            if ([string]$entry['code'] -match '^NU190[0-5]$' -or [string]$entry['level'] -eq 'Error') {
                throw "Diagnostic NuGet bloquant : $($entry['code'])."
            }
        }
    }
    return [pscustomobject]@{Targets=$targets;PackageCount=$keys.Count;Packages=$keys;Forbidden=$bad}
}

$report = [ordered]@{
    Lot='MEDIA-SEC.2b';Version='1.0.0-rc4';TimestampUtc=[DateTimeOffset]::UtcNow.ToString('o')
    RuntimeIdentifier=$rid;UpstreamCommit=$null;BaseVerified=$false;OverlayVerified=$false
    ReusedCheckout=[bool]$ReuseVerifiedCheckout;LocalClone=[bool]$CloneFromVerifiedCheckout;CheckoutClean=$false;LineEndingAdjustedPaths=@()
    RestorePassed=$false;AuditPassed=$false;AuditDiagnostics=@();Graphs=@();BuildPassed=$false;ForbiddenDlls=@();Integration=$null
    Passed=$false;Failure=$null;FailureStage=$null;FailureLine=$null
    Scope='Local source checkout and actual Media assembly; synthetic HTTP contexts; no CMS host, tenant, DB or deployment.'
}
$stage='Clone'
try {
    $manifest = Get-Content -LiteralPath (Join-Path $root 'Base-Provenance.json') -Raw | ConvertFrom-Json
    $upstream = 'https://github.com/OrchardCMS/OrchardCore.git'
    # Copy Git objects only; do not copy modified working files, ignored files or build outputs.
    if ($CloneFromVerifiedCheckout) {
        $stage='Clone local'
        $source = [IO.Path]::GetFullPath($CloneFromVerifiedCheckout).TrimEnd([char[]]@([IO.Path]::DirectorySeparatorChar, [IO.Path]::AltDirectorySeparatorChar))
        $prefix = $source + [IO.Path]::DirectorySeparatorChar
        if ($checkout -eq $source -or $checkout.StartsWith($prefix, [StringComparison]::OrdinalIgnoreCase)) {
            throw 'Le nouveau checkout doit etre hors de la copie source.'
        }
        if (-not (Test-Path -LiteralPath (Join-Path $source '.git') -PathType Container)) { throw 'Copie source Git independante requise.' }
        $sourceTop = @(& git -C $source rev-parse --show-toplevel)
        if ($LASTEXITCODE -ne 0 -or $sourceTop.Count -ne 1 -or [IO.Path]::GetFullPath([string]$sourceTop[0]) -ne $source) { throw 'Racine de copie source inattendue.' }
        $sourceOrigin = @(& git -C $source remote get-url origin)
        if ($LASTEXITCODE -ne 0 -or $sourceOrigin.Count -ne 1 -or ([string]$sourceOrigin[0]).Trim() -ne $upstream) { throw 'Origine de copie source inattendue.' }
        $sourceCommit = @(& git -C $source rev-parse HEAD)
        if ($LASTEXITCODE -ne 0 -or $sourceCommit.Count -ne 1 -or ([string]$sourceCommit[0]).Trim() -ne $manifest.commit) { throw 'Commit de copie source inattendu.' }
        $null = Run-Command 'git' @('clone','--local','--no-hardlinks','--no-checkout','--config','core.autocrlf=false','--config','core.longpaths=true','--',$source,$checkout) 'CloneLocal'
        $null = Run-Command 'git' @('-C',$checkout,'remote','set-url','origin',$upstream) 'CloneOrigin'
        $null = Run-Command 'git' @('-C',$checkout,'checkout','--detach',[string]$manifest.commit) 'CheckoutBase'
        Write-Host '[INFO] Nouveau checkout independant, sans nouveau telechargement Git.'
    } elseif (-not $ReuseVerifiedCheckout) {
        $null = Run-Command 'git' @('clone','--depth','1','--branch','v3.0.1','--config','core.autocrlf=false','--config','core.longpaths=true','https://github.com/OrchardCMS/OrchardCore.git',$checkout) 'Clone'
    } else {
        Write-Host '[INFO] Reutilisation explicite de la copie vierge, aucun nouveau clone.'
    }
    $stage='Verification checkout'
    if (-not (Test-Path -LiteralPath (Join-Path $checkout '.git') -PathType Container)) {
        throw 'Checkout doit etre une copie Git independante.'
    }
    $top = @(& git -C $checkout rev-parse --show-toplevel)
    if ($LASTEXITCODE -ne 0 -or $top.Count -ne 1 -or [IO.Path]::GetFullPath([string]$top[0]) -ne $checkout) {
        throw 'Checkout ne correspond pas a la racine Git.'
    }
    $origin = @(& git -C $checkout remote get-url origin)
    if ($LASTEXITCODE -ne 0 -or $origin.Count -ne 1 -or ([string]$origin[0]).Trim() -ne 'https://github.com/OrchardCMS/OrchardCore.git') {
        throw 'Origine Git inattendue : refuser la reutilisation.'
    }
    $commit = @(& git -C $checkout rev-parse HEAD)
    if ($LASTEXITCODE -ne 0 -or $commit.Count -ne 1) { throw 'Commit non verifie.' }
    $report.UpstreamCommit = ([string]$commit[0]).Trim()
    if ($report.UpstreamCommit -ne $manifest.commit) { throw 'Commit de base inattendu.' }
    $status = @(& git -C $checkout status --porcelain=v1 --untracked-files=all --ignore-submodules=none)
    if ($LASTEXITCODE -ne 0 -or $status.Count -ne 0) {
        throw 'Checkout non vierge : aucune modification appliquee. Choisir une nouvelle copie.'
    }
    $report.CheckoutClean = $true
    $stage='Provenance base'
    $adjusted = [System.Collections.Generic.List[string]]::new()
    foreach ($entry in $manifest.files) {
        $blob = @(& git -C $checkout rev-parse "HEAD:$($entry.path)")
        if ($LASTEXITCODE -ne 0 -or $blob.Count -ne 1 -or ([string]$blob[0]).Trim() -ne $entry.sha) {
            throw "Blob de base different : $($entry.path)"
        }
        $file = Join-Path $checkout $entry.path
        if (-not (Test-Path -LiteralPath $file -PathType Leaf)) { throw "Fichier de base absent : $($entry.path)" }
        if ((Get-Item -LiteralPath $file).Attributes -band [IO.FileAttributes]::ReparsePoint) {
            throw "Lien/reparse point refuse : $($entry.path)"
        }
        if ((Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash -ne $entry.sha256) {
            if ((Get-LfSha256 $file) -ne $entry.lfSha256) {
                throw "Contenu de base different (hors CRLF/LF) : $($entry.path)"
            }
            $adjusted.Add([string]$entry.path)
        }
    }
    $report.LineEndingAdjustedPaths = @($adjusted.ToArray())
    Write-Host "[INFO] Fichiers avec conversion de fins de ligne uniquement : $($adjusted.Count)"
    $report.BaseVerified=$true
    Write-Host '[PASS] Sources Orchard v3.0.1 verifiees' -ForegroundColor Green

    $stage='Verification overlay'
    $overlay = Get-Content -LiteralPath (Join-Path $root 'Overlay-Provenance.json') -Raw | ConvertFrom-Json
    foreach ($entry in $overlay.files) {
        $src = Join-Path (Join-Path $root 'overlay') $entry.path
        if ((Get-FileHash -LiteralPath $src -Algorithm SHA256).Hash -ne $entry.sha256) { throw "Overlay altere : $($entry.path)" }
        $target = Join-Path $checkout $entry.path
        if ($entry.action -eq 'add' -and (Test-Path -LiteralPath $target)) { throw "Nouveau chemin deja present : $($entry.path)" }
    }
    # All preconditions checked before changing the isolated source checkout.
    $stage='Application overlay'
    foreach ($entry in $overlay.files) {
        $src = Join-Path (Join-Path $root 'overlay') $entry.path
        $target = Join-Path $checkout $entry.path
        New-Item -ItemType Directory -Force -Path ([IO.Path]::GetDirectoryName($target)) | Out-Null
        [IO.File]::WriteAllBytes($target,[IO.File]::ReadAllBytes($src))
        if ((Get-FileHash -LiteralPath $target -Algorithm SHA256).Hash -ne $entry.sha256) { throw "Ecriture non verifiee : $($entry.path)" }
    }
    foreach ($entry in $manifest.files) {
        if ($entry.action -eq 'delete') { Remove-Item -LiteralPath (Join-Path $checkout $entry.path) }
    }
    $report.OverlayVerified=$true
    Write-Host '[PASS] Overlay Media local NetVips applique a la copie uniquement' -ForegroundColor Green

    $project = Join-Path $checkout 'test/AkibaQuiz.MediaSec2b.Qualification/AkibaQuiz.MediaSec2b.Qualification.csproj'
    Push-Location $checkout
    try {
        $stage='Restauration'
        $restoreLog = Join-Path $reportDir "Restore-$stamp.log"
        try {
            $null = Run-Command 'dotnet' @('restore',$project,'-r',$rid,'-p:NuGetAudit=true','-p:NuGetAuditMode=all') 'Restore'
            $report.RestorePassed=$true
        } finally {
            # Preserve the exact diagnostics in the JSON even when restore itself fails.
            if (Test-Path -LiteralPath $restoreLog -PathType Leaf) {
                $report.AuditDiagnostics=@(Select-String -LiteralPath $restoreLog -Pattern '\bNU190[0-5]\b' | ForEach-Object { $_.Line } | Sort-Object -Unique)
            }
        }
        $stage='Audit NuGet'
        if ($report.AuditDiagnostics.Count -ne 0) { throw "Audit NuGet signale $($report.AuditDiagnostics.Count) diagnostic(s). Voir AuditDiagnostics et Restore log." }
        $report.AuditPassed=$true
        $stage='Graphe restaure'
        $report.Graphs=@(
            Check-Graph (Join-Path $checkout 'src/OrchardCore.Modules/OrchardCore.Media/obj/project.assets.json') $false
            Check-Graph (Join-Path $checkout 'test/AkibaQuiz.MediaSec2b.Qualification/obj/project.assets.json') $true
        )
        Write-Host '[PASS] Aucun package ImageSharp, Azure Blob ou S3 dans les deux graphes cibles' -ForegroundColor Green
        $stage='Compilation'
        $null = Run-Command 'dotnet' @('build',$project,'--no-restore','-c','Release','-r',$rid) 'Build'
        $report.BuildPassed=$true
        $stage='DLL'
        $bin = Join-Path $checkout "test/AkibaQuiz.MediaSec2b.Qualification/bin/Release/net10.0/$rid"
        $dll = Join-Path $bin 'AkibaQuiz.MediaSec2b.Qualification.dll'
        if (-not (Test-Path -LiteralPath $dll -PathType Leaf)) { throw 'DLL qualification non trouvee.' }
        $report.ForbiddenDlls=@(Get-ChildItem -LiteralPath $bin -Recurse -File -Filter '*.dll' | Where-Object { Forbidden ($_.BaseName + '/') } | ForEach-Object Name)
        if ($report.ForbiddenDlls.Count -ne 0) { throw 'DLL interdite dans la sortie.' }
        $stage='Integration'
        try { $null = Run-Command 'dotnet' @($dll,$resultsPath) 'Run' }
        finally {
            if (Test-Path -LiteralPath $resultsPath) {
                $report.Integration = Get-Content -LiteralPath $resultsPath -Raw | ConvertFrom-Json -AsHashtable
            }
        }
        if ($null -eq $report.Integration -or $report.Integration['Count'] -ne 23 -or $report.Integration['Failed'] -ne 0 -or $report.Integration['Passed'] -ne 23) {
            throw 'Qualification integration incomplete.'
        }
        $report.Passed=$true
    }
    finally { Pop-Location }
}
catch {
    $report.Failure=$_.Exception.Message
    $report.FailureStage=$stage
    $report.FailureLine=$_.InvocationInfo.ScriptLineNumber
    Write-Host "[FAIL] $stage (ligne $($report.FailureLine)) : $($report.Failure)" -ForegroundColor Red
}
finally {
    $report | ConvertTo-Json -Depth 35 | Set-Content -LiteralPath $summaryPath -Encoding utf8
    Write-Host "Rapport : $summaryPath"
}
if (-not $report.Passed) { throw 'MEDIA-SEC.2b KO ; transmettre le rapport et le log concerne.' }
Write-Host '[PASS] QUALIFICATION MODULE MEDIA-SEC.2b' -ForegroundColor Green
Write-Host 'Aucun package publie, aucune modification du depot AkibaQuizz, aucune migration, aucun deploiement.'
