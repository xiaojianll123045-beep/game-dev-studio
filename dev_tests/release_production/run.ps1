param([string]$Godot = 'Godot_v4.7-stable_mono_win64_console.exe')
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
$id = 'release-production-' + [Guid]::NewGuid().ToString('N')
$fixture = Join-Path ([IO.Path]::GetTempPath()) $id
$null = New-Item -ItemType Directory -Path (Join-Path $fixture 'SteamLibs'),(Join-Path $fixture 'dev_tests') -Force
foreach ($name in 'scripts','scenes','assets','minigames','achievement_icons','encyclopedia','locales','icon.svg','icon.svg.import') {
    Copy-Item -LiteralPath (Join-Path $root $name) -Destination $fixture -Recurse
}
Copy-Item -LiteralPath $PSScriptRoot -Destination (Join-Path $fixture 'dev_tests') -Recurse
Copy-Item -Path (Join-Path $root 'SteamLibs/Steamworks.NET*') -Destination (Join-Path $fixture 'SteamLibs')
$config = [IO.File]::ReadAllText((Join-Path $root 'project.godot')) -replace '(?m)^config/name="[^"]+"', ('config/name="' + $id + '"')
if (!$config.Contains(('config/name="' + $id + '"')) -or $config -match 'config/use_custom_user_dir=true') { throw 'Failed to isolate player data' }
[IO.File]::WriteAllText((Join-Path $fixture 'project.godot'), $config)
$project = [IO.File]::ReadAllLines((Join-Path $root 'GameTycoon.csproj')) | Where-Object { $_ -notmatch 'steam_api64.dll' }
[IO.File]::WriteAllLines((Join-Path $fixture 'GameTycoon.csproj'), [string[]]$project)
& dotnet build (Join-Path $fixture 'GameTycoon.csproj') -p:NuGetAudit=false -v:q -clp:ErrorsOnly
if ($LASTEXITCODE) { throw "Build failed in $fixture" }
& $Godot --headless --path $fixture --import *> (Join-Path $fixture 'import.log')
if ($LASTEXITCODE) { throw "Import failed in $fixture" }
$log = Join-Path $fixture 'release-production.log'
& $Godot --headless --path $fixture --fixed-fps 60 --quit-after 1200 res://dev_tests/release_production/ReleaseProductionSmoke.tscn *> $log
Get-Content -LiteralPath $log | Select-String 'RELEASE PRODUCTION (CASE|PASS|FAIL)'
if ($LASTEXITCODE -or !(Select-String -LiteralPath $log -Pattern '^RELEASE PRODUCTION PASS$' -Quiet) -or (Select-String -LiteralPath $log -Pattern '^ERROR:|^SCRIPT ERROR:' -Quiet)) { throw "Regression failed in $log" }
