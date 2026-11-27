param([string]$Godot = 'Godot_v4.7-stable_mono_win64_console.exe')
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
$id = 'workshop-test-' + [Guid]::NewGuid().ToString('N')
$scratch = Join-Path ([IO.Path]::GetTempPath()) $id
$project = Join-Path $scratch 'game'
$library = Join-Path $scratch 'Steam Library 中文/steamapps/workshop/content/4960250'
$null = New-Item -ItemType Directory -Path $project,$library
Copy-Item -LiteralPath (Join-Path $root 'scripts'),(Join-Path $root 'locales') -Destination $project -Recurse
Copy-Item -LiteralPath (Join-Path $root 'SteamLibs/Steamworks.NET.dll') -Destination $project
$examples = '01_money_helper','02_dev_booster','03_balance_tweaker'
for ($i = 0; $i -lt $examples.Length; $i++) {
    Copy-Item -LiteralPath (Join-Path $root ('mod_examples/' + $examples[$i])) -Destination (Join-Path $library (101 + $i)) -Recurse
}
$null = New-Item -ItemType Directory -Path (Join-Path $project 'mods')
Copy-Item -LiteralPath (Join-Path $root 'mod_examples/03_balance_tweaker') -Destination (Join-Path $project 'mods/101') -Recurse
@"
<Project Sdk="Godot.NET.Sdk/4.7.0">
  <PropertyGroup><TargetFramework>net9.0</TargetFramework><EnableDynamicLoading>true</EnableDynamicLoading></PropertyGroup>
  <ItemGroup><Compile Remove="scripts/Steam*.cs"/><Using Include="Godot.FileAccess" Alias="FileAccess"/><Reference Include="Steamworks.NET"><HintPath>Steamworks.NET.dll</HintPath></Reference></ItemGroup>
</Project>
"@ | Set-Content (Join-Path $project 'GameTycoon.csproj')
@"
config_version=5
[application]
config/name="$id"
run/main_scene="res://WorkshopSmoke.tscn"
[dotnet]
project/assembly_name="GameTycoon"
[rendering]
renderer/rendering_method="gl_compatibility"
"@ | Set-Content (Join-Path $project 'project.godot')
@"
[gd_scene load_steps=2 format=3]
[ext_resource type="Script" path="res://WorkshopSmoke.cs" id="1"]
[node name="WorkshopSmoke" type="Node"]
script = ExtResource("1")
"@ | Set-Content (Join-Path $project 'WorkshopSmoke.tscn')
function Build-Fixture {
    & dotnet build (Join-Path $project 'GameTycoon.csproj') -p:NuGetAudit=false -v:q -clp:ErrorsOnly
    if ($LASTEXITCODE) { throw "Build failed in $project" }
}
'public partial class SteamManager : Godot.Node { public static bool Initialized { get; set; } public static void UnlockAchievement(string id) {} public static string GameLanguage => null; }' | Set-Content (Join-Path $project 'SteamManager.cs')
# First compile the production calls against the shipped managed binding.
Build-Fixture
# The fixture supplies a global SteamUGC read double. Production sources stay identical.
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'WorkshopSmoke.cs.txt') -Destination (Join-Path $project 'WorkshopSmoke.cs')
Build-Fixture
$log = Join-Path $scratch 'workshop.log'
$previousData = $env:APPDATA
try {
    $env:APPDATA = Join-Path $scratch 'AppData'
    $null = New-Item -ItemType Directory -Path $env:APPDATA
    & $Godot --headless --path $project --log-file $log --quit-after 600
    if ($LASTEXITCODE -or !(Select-String -Quiet -LiteralPath $log -Pattern 'WORKSHOP PASS')) { throw "Smoke failed. See $log" }
} finally { $env:APPDATA = $previousData }
Write-Output "PASS $log"
