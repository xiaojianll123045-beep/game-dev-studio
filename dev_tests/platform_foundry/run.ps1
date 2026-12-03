param([string]$Godot, [switch]$External, [switch]$Preview, [switch]$Franchise)
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
$fixture = if ($Franchise) { 'FranchiseSmoke' } else { 'FoundrySmoke' }
$pass = if ($Franchise) { 'FRANCHISE LEGACY PASS' } else { 'PLATFORM FOUNDRY PASS' }
$id = 'foundry-test-' + [Guid]::NewGuid().ToString('N')
$scratch = Join-Path ([IO.Path]::GetTempPath()) $id
$null = New-Item -ItemType Directory -Path $scratch, (Join-Path $scratch 'SteamLibs'), (Join-Path $scratch 'DLC'), (Join-Path $scratch 'mods')
Copy-Item -LiteralPath (Join-Path $root 'SteamLibs/Steamworks.NET.dll'), (Join-Path $root 'SteamLibs/Steamworks.NET-LICENSE.txt') -Destination (Join-Path $scratch 'SteamLibs')
foreach ($name in 'scripts','scenes','assets','minigames','achievement_icons','encyclopedia','locales','icon.svg','icon.svg.import') {
    Copy-Item -LiteralPath (Join-Path $root $name) -Destination $scratch -Recurse
}
if (!$Godot) { $Godot = (Get-Command Godot_v4.7-stable_mono_win64_console.exe).Source }
$dlcTarget = Join-Path $scratch 'DLC'
if ($External) {
    $engine = Join-Path $scratch 'engine'
    $dlcTarget = Join-Path $engine 'DLC'
    $null = New-Item -ItemType Directory -Path $engine, $dlcTarget
    $engineFiles = Split-Path -Parent $Godot
    Get-ChildItem -LiteralPath $engineFiles -Filter 'Godot*.exe' -File | Copy-Item -Destination $engine
    $null = New-Item -ItemType Junction -Path (Join-Path $engine 'GodotSharp') -Target (Join-Path $engineFiles 'GodotSharp')
    $Godot = Join-Path $engine (Split-Path -Leaf $Godot)
    # The fixture loads GDScript the same way as a DLC installed next to the exported executable.
}
Copy-Item -LiteralPath (Join-Path $root 'DLC/company_governance'), (Join-Path $root 'DLC/console_foundry'), (Join-Path $root 'DLC/franchise_legacy') -Destination $dlcTarget -Recurse
Copy-Item -LiteralPath (Join-Path $PSScriptRoot "$fixture.cs.txt") -Destination (Join-Path $scratch "$fixture.cs")
$config = [IO.File]::ReadAllText((Join-Path $root 'project.godot')) -replace '(?m)^config/name="[^"]+"', "config/name=`"$id`""
if (!$config.Contains("config/name=`"$id`"") -or $config -match '(?m)^config/use_custom_user_dir=true') { throw 'Could not isolate the test profile' }
[IO.File]::WriteAllText((Join-Path $scratch 'project.godot'), $config.Replace('SteamRuntime="*res://scripts/SteamManager.cs"', 'SteamRuntime="*res://scripts/SteamManager.cs"' + "`n$fixture=`"*res://$fixture.cs`""))
$project = Get-Content -LiteralPath (Join-Path $root 'GameTycoon.csproj') | Where-Object { $_ -notmatch 'steam_api64.dll' }
[IO.File]::WriteAllLines((Join-Path $scratch 'GameTycoon.csproj'), [string[]]$project)
Write-Host "$fixture test profile $scratch"
dotnet build (Join-Path $scratch 'GameTycoon.csproj') -p:NuGetAudit=false -v:q -clp:ErrorsOnly
if ($LASTEXITCODE) { throw 'Fixture C# build failed' }
foreach ($step in 'import','play') {
    $log = Join-Path $scratch "$step.log"
    $flags = if ($step -eq 'import') { @('--editor','--import') } else { @('--fixed-fps','60','--quit-after','2100') }
    $display = @('--headless')
    if ($Preview -and $step -eq 'play') {
        $display = @('--windowed', '--resolution', '1280x800')
        $flags += @('--', '--dlc-preview')
    }
    & $Godot --path $scratch --log-file $log @display @flags > (Join-Path $scratch "$step.stdout") 2> (Join-Path $scratch "$step.stderr")
    if ($LASTEXITCODE -or (Select-String -LiteralPath $log -Quiet -Pattern '^ERROR:|^SCRIPT ERROR:|ObjectDisposedException')) {
        Get-Content -LiteralPath $log -Tail 35
        throw "$fixture $step failed. See $scratch."
    }
}
if (!(Select-String -LiteralPath (Join-Path $scratch 'play.log') -Quiet -SimpleMatch $pass)) { throw 'Scenario did not complete' }
Write-Host $pass
