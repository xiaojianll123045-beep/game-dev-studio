param([Parameter(Mandatory=$true)][string]$Godot)
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
$id = 'modkit-' + [Guid]::NewGuid().ToString('N')
$dir = Join-Path ([IO.Path]::GetTempPath()) $id
$mods = Join-Path $dir 'mods'
$null = New-Item -ItemType Directory -Path $dir,(Join-Path $dir 'SteamLibs'),$mods
foreach ($name in 'scripts','scenes','assets','minigames','locales','achievement_icons','encyclopedia','icon.svg','icon.svg.import') {
    Copy-Item -LiteralPath (Join-Path $root $name) -Destination $dir -Recurse
}
foreach ($name in '04_gameplay_toolkit','05_total_conversion') {
    Copy-Item -LiteralPath (Join-Path $root "mod_examples/$name") -Destination $mods -Recurse
}
# Keep the shipped scripts intact. The probe is a separate local mod in the fixture only.
$probe = Join-Path $mods 'kit_probe'
$null = New-Item -ItemType Directory -Path (Join-Path $probe 'scripts') -Force
[IO.File]::WriteAllText((Join-Path $probe 'mod.json'), '{"type":"script","version":"1"}')
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'KitProbe.gd.txt') -Destination (Join-Path $probe 'scripts/probe.gd')
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'KitSmoke.cs.txt') -Destination (Join-Path $dir 'KitSmoke.cs')
Copy-Item -Path (Join-Path $root 'SteamLibs/Steamworks.NET*') -Destination (Join-Path $dir 'SteamLibs')
$config = [IO.File]::ReadAllText((Join-Path $root 'project.godot')) -replace '(?m)^config/name="[^"]+"', ('config/name="'+$id+'"')
if (!$config.Contains(('config/name="'+$id+'"')) -or $config.Contains('config/use_custom_user_dir=true')) { throw 'Save isolation failed' }
$config = $config.Replace('SteamRuntime="*res://scripts/SteamManager.cs"', 'SteamRuntime="*res://scripts/SteamManager.cs"'+"`n"+'KitSmoke="*res://KitSmoke.cs"')
[IO.File]::WriteAllText((Join-Path $dir 'project.godot'), $config)
[IO.File]::WriteAllLines((Join-Path $dir 'GameTycoon.csproj'), [string[]](Get-Content (Join-Path $root 'GameTycoon.csproj') | Where-Object { $_ -notmatch 'steam_api64.dll' }))
Write-Output $dir
& dotnet build (Join-Path $dir 'GameTycoon.csproj') -p:NuGetAudit=false -v:q -clp:ErrorsOnly
if ($LASTEXITCODE) { throw 'Build failed' }
& $Godot --headless --path $dir --import *> (Join-Path $dir 'import.log')
if ($LASTEXITCODE) { throw "Import failed in $dir" }
$failures = @()
foreach ($mode in 'base','load','conversion') {
    $log = Join-Path $dir "$mode.log"
    & $Godot --headless --path $dir --max-fps 120 --quit-after 1500 res://scenes/main.tscn -- $mode *> $log
    $exitCode = $LASTEXITCODE
    Select-String -LiteralPath $log -Pattern '^MODKIT|^ERROR:|^SCRIPT ERROR:' | ForEach-Object Line
    if ($exitCode -or !(Select-String -LiteralPath $log -Pattern "^MODKIT PASS $mode " -Quiet) -or
        (Select-String -LiteralPath $log -Pattern '^SCRIPT ERROR:|^ERROR:' -Quiet)) { $failures += $log }
}
if ($failures) { throw "Test failed: $($failures -join ', ')" }
