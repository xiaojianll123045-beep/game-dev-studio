param([string]$Godot = 'Godot_v4.7-stable_mono_win64_console.exe')
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
$id = 'workshop-test-' + [Guid]::NewGuid().ToString('N')
$scratch = Join-Path ([IO.Path]::GetTempPath()) $id
$project = Join-Path $scratch 'game'
$versionSetting = (Select-String -LiteralPath (Join-Path $root 'project.godot') -Pattern '^config/version=').Line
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
$versionSetting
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
'public partial class SteamManager : Godot.Node { public static bool Initialized { get; set; } = System.Environment.GetEnvironmentVariable("WORKSHOP_FIXTURE_CLI") != null; public static void UnlockAchievement(string id) {} public static string GameLanguage => "english"; internal static bool RequireGameLicense(Godot.Node n) => throw new System.Exception("Upload reached normal menu boot"); }' | Set-Content (Join-Path $project 'SteamManager.cs')
# First compile the production calls against the shipped managed binding.
Build-Fixture
# The fixture supplies read/write doubles. No native Steam library or Steam autoload is installed.
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'WorkshopSmoke.cs.txt') -Destination (Join-Path $project 'WorkshopSmoke.cs')
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'WorkshopUploadCases.cs.txt') -Destination (Join-Path $project 'WorkshopUploadCases.cs')
Copy-Item -LiteralPath (Join-Path $root 'scenes/menu.tscn') -Destination $project
Build-Fixture
$log = Join-Path $scratch 'workshop.log'
$previousData = $env:APPDATA
$previousCli = $env:WORKSHOP_FIXTURE_CLI
try {
    $env:WORKSHOP_FIXTURE_CLI = $null
    $env:APPDATA = Join-Path $scratch 'AppData'
    $null = New-Item -ItemType Directory -Path $env:APPDATA
    & $Godot --headless --path $project --log-file $log --quit-after 600
    if ($LASTEXITCODE -or !(Select-String -Quiet -LiteralPath $log -Pattern 'WORKSHOP PASS')) { throw "Smoke failed. See $log" }
    $folder = Join-Path $project 'mods/101'
    function Test-Command([string]$name, [string]$mode, [string[]]$options, [int]$code, [string]$expected, [bool]$create = $false) {
        $env:WORKSHOP_FIXTURE_CLI = $mode
        $output = Join-Path $scratch "$name.log"
        & $Godot --headless --path $project --log-file $output --quit-after 600 res://menu.tscn -- @options
        if ($LASTEXITCODE -ne $code -or !(Select-String -Quiet -LiteralPath $output -Pattern $expected) -or
            [bool](Select-String -Quiet -LiteralPath $output -Pattern 'MOCK CreateItem') -ne $create -or
            (Select-String -Quiet -LiteralPath $output -Pattern 'SCRIPT ERROR|Upload reached normal menu boot')) { throw "Command $name failed. See $output" }
    }
    $batchFolder = Join-Path $scratch 'CLI Mod 中文'
    Copy-Item -LiteralPath $folder -Destination $batchFolder -Recurse
    Test-Command 'bad-id' 'ok' @('--upload-mod', $batchFolder, '--published-id=oops') 2 'Invalid or duplicate'
    Test-Command 'missing-folder' 'ok' @('--upload-mod') 2 'Headless upload requires'
    Test-Command 'create-agreement' 'agreement' @('--upload-mod', $batchFolder) 3 'workshoplegalagreement' $true
    Test-Command 'resume' 'ok' @('--upload-mod', '--mod-dir', $batchFolder) 0 'MOCK SubmitItemUpdate 7001'
    Test-Command 'failure' 'fail' @('--upload-mod', $batchFolder, '--published-id', '8800') 1 'AccessDenied'
    Test-Command 'update' 'ok' @('--upload-mod', $batchFolder, '--published-file-id=8800') 0 'MOCK SubmitItemUpdate 8800'
} finally { $env:APPDATA = $previousData; $env:WORKSHOP_FIXTURE_CLI = $previousCli }
Write-Output "PASS $log"
