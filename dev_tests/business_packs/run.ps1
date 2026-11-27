param([string]$Godot = 'Godot_v4.7-stable_mono_win64_console.exe')
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
$id = 'business-packs-' + [guid]::NewGuid().ToString('N')
$fixture = Join-Path ([IO.Path]::GetTempPath()) $id
$null = New-Item -ItemType Directory -Path $fixture,(Join-Path $fixture 'SteamLibs')
Write-Host "Business packs fixture and logs: $fixture"
foreach ($name in 'scripts','scenes','assets','achievement_icons','encyclopedia','locales','icon.svg','icon.svg.import') {
    Copy-Item -LiteralPath (Join-Path $root $name) -Destination $fixture -Recurse
}
foreach ($name in 'Steamworks.NET.dll','Steamworks.NET-LICENSE.txt') {
    Copy-Item -LiteralPath (Join-Path $root "SteamLibs/$name") -Destination (Join-Path $fixture 'SteamLibs')
}
foreach ($source in Get-ChildItem -LiteralPath $PSScriptRoot -Filter '*.txt' -File) {
    if ($source.Name -match '\.(cs|tscn)\.txt$') {
        Copy-Item -LiteralPath $source.FullName -Destination (Join-Path $fixture $source.BaseName)
    }
}
$original = [IO.File]::ReadAllText((Join-Path $root 'project.godot'))
function Set-FixtureName([string]$name) {
    $config = $original -replace '(?m)^config/name="[^"]+"', ('config/name="' + $name + '"')
    if (!$config.Contains(('config/name="' + $name + '"')) -or $config -match '(?m)^config/use_custom_user_dir=true') { throw 'User data isolation failed' }
    [IO.File]::WriteAllText((Join-Path $fixture 'project.godot'), $config)
}
Set-FixtureName $id
$project = [IO.File]::ReadAllLines((Join-Path $root 'GameTycoon.csproj')) | Where-Object { $_ -notmatch 'steam_api64.dll' }
[IO.File]::WriteAllLines((Join-Path $fixture 'GameTycoon.csproj'), [string[]]$project)
$dotnet = (Get-Command dotnet -ErrorAction SilentlyContinue).Source
if (!$dotnet) { $dotnet = Join-Path $env:ProgramFiles 'dotnet/dotnet.exe' }
$engine = (Get-Command $Godot -CommandType Application).Source
& $dotnet build (Join-Path $fixture 'GameTycoon.csproj') -p:NuGetAudit=false -v:q -clp:ErrorsOnly
if ($LASTEXITCODE) { throw "Build failed in $fixture" }
function Invoke-Engine([string]$case, [string]$options) {
    $log = Join-Path $fixture "$case.log"
    $stdout = Join-Path $fixture "$case.out"
    $stderr = Join-Path $fixture "$case.err"
    $proc = Start-Process -FilePath $engine -WindowStyle Hidden -PassThru -RedirectStandardOutput $stdout -RedirectStandardError $stderr -ArgumentList "--headless --single-window --path `"$fixture`" --log-file `"$log`" $options"
    if (!$proc.WaitForExit(180000)) { $proc.Kill(); $proc.WaitForExit(); Write-Host "Timeout: $case"; return $false }
    if (!(Test-Path -LiteralPath $log)) { return $false }
    (Select-String -LiteralPath $log -Pattern '^PACKS ').Line | ForEach-Object { if ($_) { Write-Host $_ } }
    if ($proc.ExitCode -or (Select-String -LiteralPath $log,$stdout,$stderr -Pattern '^\s*(ERROR:|SCRIPT ERROR:)|ObjectDisposedException|^PACKS FAIL ' -Quiet)) { return $false }
    return ($case -eq 'import' -or (Select-String -LiteralPath $log -Pattern "^PACKS PASS $case$" -Quiet))
}
if (!(Invoke-Engine 'import' '--import')) { throw "Godot import failed in $fixture" }
$failed = @()
foreach ($lang in 'zh','en') {
    foreach ($scenario in 'capital','lottery','software','voice','exchange','slots-write','slots-read') {
        # Only these two processes share a save directory, to exercise a true cold load.
        $group = $scenario -replace '^slots-(write|read)$','slots'
        Set-FixtureName "$id-$lang-$group"
        $case = "$lang-$scenario"
        if (!(Invoke-Engine $case "--fixed-fps 60 --quit-after 2400 res://BusinessPacksSmoke.tscn -- $lang $scenario")) { $failed += $case }
    }
}
if ($failed.Count) { throw "Failed: $($failed -join ', '). Logs: $fixture" }
Write-Host "All 14 business pack cases passed. Logs: $fixture"
