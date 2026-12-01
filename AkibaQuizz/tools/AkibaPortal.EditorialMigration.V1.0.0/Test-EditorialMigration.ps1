# Version 1.0.0 - PowerShell 5.1 / 7. HTTP checks against the initial migrated state.
[CmdletBinding()]
param([string]$BaseUrl='http://localhost:8092',[int]$TimeoutSeconds=15,[string]$AfterExport,[string]$ReportPath)
. "$PSScriptRoot\tools\Common.ps1"
$BaseUrl=$BaseUrl.TrimEnd('/')
$parsedManifest = Get-Content `
    -LiteralPath "$PSScriptRoot\reference\inventory.json" `
    -Raw `
    -Encoding UTF8 |
    ConvertFrom-Json

$manifest = @(
    foreach ($item in $parsedManifest) {
        $item
    }
)

if ($manifest.Count -ne 15) {
    throw "Invalid manifest: expected 15 items, found $($manifest.Count)."
}
$results=New-Object 'System.Collections.Generic.List[object]'
function Add-Result([string]$Target,[string]$Check,[bool]$Pass,[string]$Detail='') {
    $results.Add([PSCustomObject]@{Target=$Target; Check=$Check; Result=if($Pass){'OK'}else{'FAIL'}; Detail=$Detail})
}
function Get-Response([string]$Url) {
    Invoke-WebRequest -Uri $Url -UseBasicParsing -MaximumRedirection 0 -TimeoutSec $TimeoutSeconds -ErrorAction Stop
}
function Get-Utf8($Response) {
    $stream=$Response.RawContentStream
    $stream.Position=0
    $reader=[IO.StreamReader]::new($stream,[Text.Encoding]::UTF8,$true,1024,$true)
    try { return $reader.ReadToEnd() } finally { $reader.Dispose() }
}
function Get-HtmlText([string]$Markup) {
    [Net.WebUtility]::HtmlDecode(($Markup -replace '<[^>]*>','')).Trim()
}
# Navigation paths remain the same as the source template. Account links are excluded.
$header=@('/','/le-jeu','/modes','/mascottes','/evenements','/sessions','/classements','/actualites')
$footer=@('/comment-jouer','/faq','/contact','/mentions-legales')
foreach($m in $manifest) {
    $route=$m.Route; $sw=[Diagnostics.Stopwatch]::StartNew()
    try { $r=Get-Response ($BaseUrl+$route); $sw.Stop() }
    catch { $sw.Stop(); Add-Result $route 'HTTP' $false $_.Exception.Message; continue }
    $html=Get-Utf8 $r
    Add-Result $route 'HTTP' ($r.StatusCode -eq 200) ("{0:N1} ms" -f $sw.Elapsed.TotalMilliseconds)
    Add-Result $route 'MIME' ([string]$r.Headers['Content-Type'] -match '^text/html\b')
    Add-Result $route 'EditorialRenderer' ($html -match 'data-akiba-editorial="v1"')
    $h=[regex]::Match($html,'(?is)<h1\b[^>]*>(.*?)</h1>')
    $heading=if($h.Success){Get-HtmlText $h.Groups[1].Value}else{''}
    Add-Result $route 'H1' ($heading -ceq $m.Heading) $heading
    Add-Result $route 'CSS' ($html -match 'akiba-multipage\.css')
    Add-Result $route 'NoVisibleLiquidError' ($html -notmatch '(?i)Liquid error|Liquid syntax error|Page indisponible')
    Add-Result $route 'NoMojibakeInHeading' ($heading -notmatch '[\u00C3\u00C2\uFFFD]')
    $nav=[regex]::Match($html,'(?is)<nav\b[^>]*aria-label="Navigation publique"[^>]*>(.*?)</nav>')
    $foot=[regex]::Match($html,'(?is)<footer\b[^>]*class="foot"[^>]*>(.*?)</footer>')
    foreach($group in @(@{Name='header';Markup=$nav.Groups[1].Value;Paths=$header},@{Name='footer';Markup=$foot.Groups[1].Value;Paths=$footer})) {
        $links=@([regex]::Matches($group.Markup,'(?is)href\s*=\s*["'']([^"'']+)["'']') | ForEach-Object {[Net.WebUtility]::HtmlDecode($_.Groups[1].Value)})
        $missing=@($group.Paths | Where-Object {$_ -cnotin $links})
        $dynamic=$group.Markup.Contains('akiba-editorial-nav-'+$group.Name)
        Add-Result $route ('Navigation-'+$group.Name) ($dynamic -and $missing.Count -eq 0) ($missing -join ', ')
    }
    $main=[regex]::Match($html,'(?is)<main\b[^>]*data-akiba-editorial="v1"[^>]*>(.*?)</main>')
    $mainText=Get-HtmlText $main.Groups[1].Value
    foreach($marker in $m.TextMarkers) { Add-Result $route ('Text:'+ $marker) ($mainText.Contains($marker)) }
    $pageLinks=@([regex]::Matches($main.Groups[1].Value,'(?is)href\s*=\s*["'']([^"'']+)["'']') | ForEach-Object {[Net.WebUtility]::HtmlDecode($_.Groups[1].Value)})
    foreach($link in $m.Links) { Add-Result $route ('PageLink:'+ $link) ($link -cin $pageLinks) }
    foreach($media in $m.Media) {
        Add-Result $route ('MediaReference:'+ $media) ($html -match [regex]::Escape($media))
    }
}
foreach($asset in @(@{Path='/Vanilla.OrchardCore/css/akiba-multipage.css';Mime='^text/css\b'},@{Path='/media/akiba-portal/editorial-v1/trio.jpg';Mime='^image/jpeg\b'},@{Path='/media/akiba-portal/editorial-v1/mascots.jpg';Mime='^image/jpeg\b'})) {
    try { $r=Get-Response ($BaseUrl+$asset.Path); Add-Result $asset.Path 'Asset' ($r.StatusCode -eq 200 -and $r.RawContentLength -gt 0 -and [string]$r.Headers['Content-Type'] -match $asset.Mime) ([string]$r.Headers['Content-Type']) }
    catch { Add-Result $asset.Path 'Asset' $false $_.Exception.Message }
}
foreach($route in @('/api/health','/api/health/live','/api/health/ready')) {
    try { $r=Get-Response ($BaseUrl+$route); $body=Get-Utf8 $r; $null=$body | ConvertFrom-Json; Add-Result $route 'Health' ($r.StatusCode -eq 200 -and $body -match '(?i)Healthy') }
    catch { Add-Result $route 'Health' $false $_.Exception.Message }
}
if($AfterExport) {
    $recipe=Read-Recipe $AfterExport
    $pages=@(Get-Pages $recipe)
    Add-Result 'Export' 'PageCount' ($pages.Count -eq 15)
    foreach($m in $manifest) {
        $p=@($pages | Where-Object ContentItemId -ceq $m.Id)
        $pass=$false
        if($p.Count -eq 1 -and $null -ne $p[0].PSObject.Properties['BagPart']) { $x=$p[0]; $pass=($x.AliasPart.Alias -ceq $m.Alias -and $x.AutoroutePart.Path -ceq $m.Path -and $x.DisplayText -ceq $m.Title -and $x.Published -and $x.Latest -and @($x.BagPart.ContentItems).Count -eq $m.Blocks) }
        Add-Result $m.Key 'ExportIdentityAndBlocks' $pass
    }
    $nav=@(foreach($s in @($recipe.steps | Where-Object name -eq 'content')) { $s.data | Where-Object ContentType -eq 'AkibaPortalNavigation' })
    Add-Result 'Export' 'NavigationCount' ($nav.Count -eq 2)
}
$results | Format-Table -AutoSize
$failed=@($results | Where-Object Result -eq 'FAIL')
Write-Host ('Checks: {0}; Passed: {1}; Failed: {2}' -f $results.Count,($results.Count-$failed.Count),$failed.Count)
if($ReportPath) { $results | ConvertTo-Json -Depth 10 | Set-Content -LiteralPath $ReportPath -Encoding UTF8 }
if($failed.Count -gt 0){exit 1}; exit 0
