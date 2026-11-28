param([string]$Godot = 'Godot_v4.7-stable_mono_win64_console.exe', [switch]$Window, [switch]$AwardsOnly)
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
$id = 'news-pointer-' + [Guid]::NewGuid().ToString('N')
$fixture = Join-Path ([IO.Path]::GetTempPath()) $id
$null = New-Item -ItemType Directory -Path $fixture,(Join-Path $fixture 'SteamLibs')
foreach ($name in 'scripts','scenes','assets','achievement_icons','encyclopedia','locales','icon.svg','icon.svg.import') {
    Copy-Item -LiteralPath (Join-Path $root $name) -Destination $fixture -Recurse
}
Copy-Item -Path (Join-Path $root 'SteamLibs/Steamworks.NET*') -Destination (Join-Path $fixture 'SteamLibs')
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'NewsPointer.cs.txt') -Destination (Join-Path $fixture 'NewsPointer.cs')
$config = [IO.File]::ReadAllText((Join-Path $root 'project.godot')) -replace '(?m)^config/name="[^"]+"', ('config/name="' + $id + '"')
[IO.File]::WriteAllText((Join-Path $fixture 'project.godot'), $config)
[IO.File]::WriteAllText((Join-Path $fixture 'news.tscn'), @"
[gd_scene load_steps=2 format=3]
[ext_resource type="Script" path="res://NewsPointer.cs" id="1"]
[node name="NewsTest" type="Node"]
script = ExtResource("1")
"@)
$project = [IO.File]::ReadAllLines((Join-Path $root 'GameTycoon.csproj')) | Where-Object { $_ -notmatch 'steam_api64.dll' }
[IO.File]::WriteAllLines((Join-Path $fixture 'GameTycoon.csproj'), [string[]]$project)
$dotnet = (Get-Command dotnet -ErrorAction SilentlyContinue).Source
if (!$dotnet) { $dotnet = Join-Path $env:ProgramFiles 'dotnet/dotnet.exe' }
Write-Host "Fixture $fixture"
& $dotnet build (Join-Path $fixture 'GameTycoon.csproj') -p:NuGetAudit=false -v:q -clp:ErrorsOnly
if ($LASTEXITCODE) { throw 'Fixture build failed' }
function Run-Engine($name, $arguments, $display = '--headless') {
    $log = Join-Path $fixture "$name.log"
    $process = Start-Process -FilePath (Get-Command $Godot).Source -WindowStyle Hidden -Wait -PassThru -ArgumentList "$display --path `"$fixture`" --log-file `"$log`" $arguments"
    if ($process.ExitCode -or (Select-String -LiteralPath $log -Pattern '^ERROR:|^SCRIPT ERROR:' -Quiet)) { throw "Failed. See $log" }
}
Run-Engine 'import' '--import'
Run-Engine 'awards' '--fixed-fps 60 --quit-after 1200 res://news.tscn -- awards'
if (!(Select-String -LiteralPath (Join-Path $fixture 'awards.log') -Pattern '^NEWS AWARDS PASS$' -Quiet)) { throw 'Annual award checks incomplete' }
Write-Host 'Annual award checks passed'
if ($AwardsOnly) { return }
Run-Engine 'news' '--fixed-fps 60 --quit-after 3000 res://news.tscn -- english'
$log = Join-Path $fixture 'news.log'
if (!(Select-String -LiteralPath $log -Pattern '^NEWS POINTER PASS' -Quiet)) { throw "Incomplete. See $log" }
(Select-String -LiteralPath $log -Pattern '^NEWS ').Line
if ($Window) {
    Run-Engine 'window' '--fixed-fps 60 --quit-after 1800 res://news.tscn -- window' '--windowed --resolution 800x600 --audio-driver Dummy'
    $log = Join-Path $fixture 'window.log'
    if (!(Select-String -LiteralPath $log -Pattern '^NEWS POINTER PASS' -Quiet)) { throw "Incomplete. See $log" }
    (Select-String -LiteralPath $log -Pattern '^NEWS ').Line
}
