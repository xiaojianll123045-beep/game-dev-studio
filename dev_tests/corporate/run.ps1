param([string]$Godot = 'Godot_v4.7-stable_mono_win64_console.exe')
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
$id = 'corporate-' + [Guid]::NewGuid().ToString('N')
$scratch = Join-Path ([IO.Path]::GetTempPath()) $id
$null = New-Item -ItemType Directory -Path $scratch
$null = New-Item -ItemType Directory -Path (Join-Path $scratch 'SteamLibs')
Copy-Item -LiteralPath (Join-Path $root 'SteamLibs/Steamworks.NET.dll'),(Join-Path $root 'SteamLibs/Steamworks.NET-LICENSE.txt') -Destination (Join-Path $scratch 'SteamLibs')
Copy-Item -LiteralPath (Join-Path $root 'scripts'), (Join-Path $root 'locales'), (Join-Path $root 'scenes') -Destination $scratch -Recurse
$null = New-Item -ItemType Directory -Path (Join-Path $scratch 'assets')
Get-ChildItem -LiteralPath (Join-Path $root 'assets') -Filter '*.json' | Copy-Item -Destination (Join-Path $scratch 'assets')
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'CorporateSmoke.cs.txt') -Destination (Join-Path $scratch 'CorporateSmoke.cs')
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'StudioMarketRiskSmoke.cs.txt') -Destination (Join-Path $scratch 'StudioMarketRiskSmoke.cs')
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'StaffingAndCrisis.cs.txt') -Destination (Join-Path $scratch 'StaffingAndCrisis.cs')
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'CorporateSmoke.tscn.txt') -Destination (Join-Path $scratch 'CorporateSmoke.tscn')
(Get-Content -LiteralPath (Join-Path $root 'GameTycoon.csproj')) | Where-Object { $_ -notmatch 'steam_api64.dll' } | Set-Content (Join-Path $scratch 'GameTycoon.csproj')
@"
config_version=5
[application]
config/name="$id"
run/main_scene="res://CorporateSmoke.tscn"
[display]
window/size/viewport_width=1280
window/size/viewport_height=720
window/stretch/mode="canvas_items"
[dotnet]
project/assembly_name="GameTycoon"
[rendering]
renderer/rendering_method="gl_compatibility"
"@ | Set-Content (Join-Path $scratch 'project.godot')
Copy-Item -LiteralPath (Join-Path $root 'assets/sounds'),(Join-Path $root 'assets/icons') -Destination (Join-Path $scratch 'assets') -Recurse
& dotnet build (Join-Path $scratch 'GameTycoon.csproj') -p:NuGetAudit=false -v:q -clp:ErrorsOnly
if ($LASTEXITCODE) { throw "Compile failed in $scratch" }
& $Godot --headless --path $scratch --import --log-file (Join-Path $scratch 'import.log')
if ($LASTEXITCODE) { throw "Fixture import failed in $scratch" }
$log = Join-Path $scratch 'corporate.log'
& $Godot --headless --path $scratch --log-file $log --quit-after 600
if ($LASTEXITCODE -or (Select-String -Quiet -LiteralPath $log -Pattern '^ERROR:|^SCRIPT ERROR:') -or !(Select-String -Quiet -LiteralPath $log -Pattern 'CORPORATE GODOT PASS')) { throw "Fixture failed. See $log" }
