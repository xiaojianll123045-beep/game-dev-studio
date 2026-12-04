param(
    [string]$Godot = 'Godot_v4.7-stable_mono_win64_console.exe',
    [switch]$Render,
    [switch]$Batch
)
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
$scratch = Join-Path ([IO.Path]::GetTempPath()) ('talent-reel-' + [Guid]::NewGuid().ToString('N'))
$null = New-Item -ItemType Directory -Path $scratch
Copy-Item -LiteralPath (Join-Path $root 'scripts'),(Join-Path $root 'SteamLibs') -Destination $scratch -Recurse
Copy-Item -LiteralPath (Join-Path $root 'GameTycoon.csproj') -Destination $scratch
$audio = New-Item -ItemType Directory -Force -Path (Join-Path $scratch 'assets/sounds')
Copy-Item -LiteralPath (Join-Path $root 'assets/sounds/rollover1.wav'),(Join-Path $root 'assets/sounds/switch6.wav') -Destination $audio.FullName
if (!$Batch) {
    $icons = New-Item -Type Directory -Path (Join-Path $scratch 'assets/icons')
    Copy-Item -LiteralPath (Join-Path $root 'assets/icons/matched-pay.svg') -Destination $icons.FullName
    $null = New-Item -Type Directory -Path (Join-Path $scratch 'locales/tutorial')
    Copy-Item -LiteralPath (Join-Path $root 'locales/tutorial/zh.json'),(Join-Path $root 'locales/tutorial/en.json') -Destination (Join-Path $scratch 'locales/tutorial')
}
$driver = if ($Batch) { 'TalentBatchSmoke' } else { 'TalentReelSmoke' }
Copy-Item -LiteralPath (Join-Path $PSScriptRoot "$driver.cs.txt") -Destination (Join-Path $scratch "$driver.cs")
@"
config_version=5
[application]
config/name="Talent Reel QA"
run/main_scene="res://$driver.tscn"
config/features=PackedStringArray("4.7", "C#")
[display]
window/size/viewport_width=832
window/size/viewport_height=288
[dotnet]
project/assembly_name="GameTycoon"
[rendering]
renderer/rendering_method="gl_compatibility"
environment/defaults/default_clear_color=Color(0.957, 0.945, 0.91, 1)
"@ | Set-Content (Join-Path $scratch 'project.godot') -Encoding ascii
@"
[gd_scene load_steps=2 format=3]
[ext_resource type="Script" path="res://$driver.cs" id="1"]
[node name="$driver" type="Control"]
script = ExtResource("1")
"@ | Set-Content (Join-Path $scratch "$driver.tscn") -Encoding ascii
if ($Batch) {
    foreach ($name in 'scenes','assets','locales','encyclopedia','achievement_icons','icon.svg','icon.svg.import') {
        Copy-Item -LiteralPath (Join-Path $root $name) -Destination $scratch -Recurse -Force
    }
    $config = [IO.File]::ReadAllText((Join-Path $root 'project.godot')) -replace '(?m)^config/name="[^"]+"', ('config/name="' + (Split-Path $scratch -Leaf) + '"')
    $config = $config.Replace('res://scenes/menu.tscn', "res://$driver.tscn")
    [IO.File]::WriteAllText((Join-Path $scratch 'project.godot'), $config)
}
Write-Output "Isolated reel project: $scratch"
$dotnet = (Get-Command dotnet -ErrorAction SilentlyContinue).Source
if (!$dotnet) { $dotnet = Join-Path $env:ProgramFiles 'dotnet/dotnet.exe' }
& $dotnet build (Join-Path $scratch 'GameTycoon.csproj') -p:NuGetAudit=false -v:q -clp:ErrorsOnly
if ($LASTEXITCODE) { throw 'Reel smoke project failed to compile' }
& $Godot --headless --path $scratch --import --log-file (Join-Path $scratch 'import.log')
if ($LASTEXITCODE) { throw 'Reel audio import failed' }
$log = Join-Path $scratch 'run.log'
$mode = @('--headless')
if ($Render) { $mode = @() }
$limit = if ($Batch) { 3500 } else { 1600 }
$expected = if ($Batch) { '^TALENT BATCH PASS$' } else { '^TALENT REEL PASS$' }
& $Godot @mode --path $scratch --fixed-fps 60 --audio-driver Dummy --log-file $log --quit-after $limit
if ($LASTEXITCODE -or !(Select-String -Quiet -LiteralPath $log -Pattern $expected) -or
    (Select-String -Quiet -LiteralPath $log -Pattern '^ERROR:|^SCRIPT ERROR:')) { throw "Reel test failed. See $log" }
if ($Render) {
    $files = if ($Batch) { 'batch-rolling-zh.png','batch-revealed-zh.png' } else { 'rolling-zh.png','zero-zh.png','narrow-en.png' }
    foreach ($name in $files) {
        Copy-Item -LiteralPath (Join-Path $scratch $name) -Destination (Join-Path $PSScriptRoot $name) -Force
    }
}
