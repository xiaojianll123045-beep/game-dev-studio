param([string]$Godot = 'Godot_v4.7-stable_mono_win64_console.exe', [switch]$Pointer)
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
$id = 'lottery-' + [Guid]::NewGuid().ToString('N')
$scratch = Join-Path ([IO.Path]::GetTempPath()) $id
$null = New-Item -ItemType Directory -Path $scratch
$null = New-Item -ItemType Directory -Path (Join-Path $scratch 'SteamLibs')
Copy-Item -LiteralPath (Join-Path $root 'SteamLibs/Steamworks.NET.dll'),(Join-Path $root 'SteamLibs/Steamworks.NET-LICENSE.txt') -Destination (Join-Path $scratch 'SteamLibs')
Copy-Item -LiteralPath (Join-Path $root 'scripts'), (Join-Path $root 'locales'), (Join-Path $root 'scenes') -Destination $scratch -Recurse
$null = New-Item -ItemType Directory -Path (Join-Path $scratch 'assets')
Get-ChildItem -LiteralPath (Join-Path $root 'assets') -Filter '*.json' | Copy-Item -Destination (Join-Path $scratch 'assets')
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'LotteryRegression.cs.txt') -Destination (Join-Path $scratch 'LotteryRegression.cs')
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'LotterySmoke.cs.txt') -Destination (Join-Path $scratch 'LotterySmoke.cs')
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'LotterySmoke.tscn.txt') -Destination (Join-Path $scratch 'LotterySmoke.tscn')
(Get-Content -LiteralPath (Join-Path $root 'GameTycoon.csproj')) | Where-Object { $_ -notmatch 'steam_api64.dll' } | Set-Content (Join-Path $scratch 'GameTycoon.csproj')
@"
config_version=5
[application]
config/name="$id"
run/main_scene="res://LotterySmoke.tscn"
[dotnet]
project/assembly_name="GameTycoon"
[rendering]
renderer/rendering_method="gl_compatibility"
"@ | Set-Content (Join-Path $scratch 'project.godot')
Copy-Item -LiteralPath (Join-Path $root 'assets/sounds') -Destination (Join-Path $scratch 'assets') -Recurse
if ($Pointer) {
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'LotteryPointer.cs.txt') -Destination (Join-Path $scratch 'LotteryPointer.cs')
    $scene = [IO.File]::ReadAllText((Join-Path $scratch 'LotterySmoke.tscn')).Replace('LotterySmoke', 'LotteryPointer')
    [IO.File]::WriteAllText((Join-Path $scratch 'LotterySmoke.tscn'), $scene)
    foreach ($dir in 'assets/icons','achievement_icons','encyclopedia') {
        Copy-Item -LiteralPath (Join-Path $root $dir) -Destination (Join-Path $scratch $dir) -Recurse
    }
    @"
[display]
window/size/viewport_width=1280
window/size/viewport_height=720
window/size/window_width_override=800
window/size/window_height_override=600
window/stretch/mode="canvas_items"
"@ | Add-Content (Join-Path $scratch 'project.godot')
}
Write-Output "Isolated lottery project: $scratch"
$dotnet = (Get-Command dotnet -ErrorAction SilentlyContinue).Source
if (!$dotnet) { $dotnet = Join-Path $env:ProgramFiles 'dotnet/dotnet.exe' }
& $dotnet build (Join-Path $scratch 'GameTycoon.csproj') -p:NuGetAudit=false -v:q -clp:ErrorsOnly
if ($LASTEXITCODE) { throw "Compile failed in $scratch" }
& $Godot --headless --path $scratch --import --log-file (Join-Path $scratch 'import.log')
if ($LASTEXITCODE) { throw "Fixture import failed in $scratch" }
$log = Join-Path $scratch 'lottery.log'
if ($Pointer) {
    & $Godot --path $scratch --audio-driver Dummy --fixed-fps 60 --log-file $log --quit-after 1800
    if ($LASTEXITCODE -or !(Select-String -Quiet -LiteralPath $log -Pattern '^LOTTERY POINTER PASS$') -or
        (Select-String -Quiet -LiteralPath $log -Pattern '^ERROR:|^SCRIPT ERROR:')) { throw "Pointer test failed. See $log" }
    return
}
& $Godot --headless --path $scratch --log-file $log --quit-after 600
if ($LASTEXITCODE -or !(Select-String -Quiet -LiteralPath $log -Pattern 'LOTTERY GODOT PASS')) { throw "Fixture failed. See $log" }
