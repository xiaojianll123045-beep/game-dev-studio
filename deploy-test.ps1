$ErrorActionPreference = "Stop"
$bin = Join-Path $PSScriptRoot ".godot/mono/temp/bin/Debug"
$dest = Join-Path $PSScriptRoot "build/data/data_GameTycoon_windows_x86_64"
if (!(Test-Path "$dest/GameTycoon.dll") -or !(Test-Path "$PSScriptRoot/build/GameTycoon.exe")) { throw "Missing base build" }
if (Get-Process GameTycoon -ErrorAction SilentlyContinue) { throw "Exit GameTycoon before deploying" }
$names = @("DmAllocation.dll", "DmAllocationAvx2.dll", "GameTycoon.dll")
foreach ($name in $names) { if (!(Test-Path "$bin/$name" -PathType Leaf)) { throw "Missing $name" } }
foreach ($name in $names) {
    Copy-Item -LiteralPath "$bin/$name" -Destination "$dest/$name" -Force
    $hash = (Get-FileHash "$dest/$name").Hash
    if ($hash -ne (Get-FileHash "$bin/$name").Hash) { throw "Mismatch: $name" }
    Write-Host "$name $hash"
}