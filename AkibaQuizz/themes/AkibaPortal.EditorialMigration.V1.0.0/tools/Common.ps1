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
