param([string] $Godot = 'Godot_v4.7-stable_mono_win64_console.exe')
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
$scratch = Join-Path ([IO.Path]::GetTempPath()) ('achievement-releases-' + [Guid]::NewGuid().ToString('N'))
$null = New-Item -ItemType Directory -Path $scratch
$null = New-Item -ItemType Directory -Path (Join-Path $scratch 'SteamLibs')
Copy-Item -LiteralPath (Join-Path $root 'SteamLibs/Steamworks.NET.dll'),(Join-Path $root 'SteamLibs/Steamworks.NET-LICENSE.txt') -Destination (Join-Path $scratch 'SteamLibs')
Copy-Item -LiteralPath (Join-Path $root 'scripts'), (Join-Path $root 'locales') -Destination $scratch -Recurse
$null = New-Item -ItemType Directory -Path (Join-Path $scratch 'dev_tests')
Copy-Item -LiteralPath $PSScriptRoot -Destination (Join-Path $scratch 'dev_tests') -Recurse
# The two synthetic fixtures never initialize a Steam client. The test project also omits the Steam native binary.
(Get-Content -LiteralPath (Join-Path $root 'GameTycoon.csproj')) | Where-Object { $_ -notmatch 'steam_api64.dll' } | Set-Content (Join-Path $scratch 'GameTycoon.csproj')
@"
config_version=5
[application]
config/name="Release smoke $([Guid]::NewGuid())"
run/main_scene="res://dev_tests/achievement_releases/ReleaseSmoke.tscn"
[dotnet]
project/assembly_name="GameTycoon"
[rendering]
renderer/rendering_method="gl_compatibility"
"@ | Set-Content (Join-Path $scratch 'project.godot')
& dotnet build (Join-Path $scratch 'GameTycoon.csproj') -c Debug -p:NuGetAudit=false -v:q -clp:ErrorsOnly
if ($LASTEXITCODE) { throw "Fixture compile failed. $scratch" }
& $Godot --headless --path $scratch --log-file (Join-Path $scratch 'release-smoke.log') --quit-after 300
if ($LASTEXITCODE -or !(Select-String -Quiet -LiteralPath (Join-Path $scratch 'release-smoke.log') -Pattern 'RELEASES PASS')) { throw "Fixture failed. $scratch" }
