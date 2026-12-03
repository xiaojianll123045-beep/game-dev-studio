param([string]$Godot = 'Godot_v4.7-stable_mono_win64_console.exe')
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
$id = 'ending-dlc-audit-' + [Guid]::NewGuid().ToString('N')
$fixture = Join-Path ([IO.Path]::GetTempPath()) $id
$null = New-Item -ItemType Directory -Path $fixture,(Join-Path $fixture 'SteamLibs'),(Join-Path $fixture 'DLC')
foreach ($item in 'scripts','scenes','assets','minigames','locales','encyclopedia','achievement_icons','icon.svg','icon.svg.import') {
    Copy-Item -LiteralPath (Join-Path $root $item) -Destination $fixture -Recurse
}
foreach ($pack in 'company_governance','console_foundry','franchise_legacy','serene_music') {
    Copy-Item -LiteralPath (Join-Path $root "DLC/$pack") -Destination (Join-Path $fixture 'DLC') -Recurse
}
Copy-Item -Path (Join-Path $root 'SteamLibs/Steamworks.NET*') -Destination (Join-Path $fixture 'SteamLibs')
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'Audit.cs.txt') -Destination (Join-Path $fixture 'Audit.cs')
$config = [IO.File]::ReadAllText((Join-Path $root 'project.godot')) -replace '(?m)^config/name="[^"]+"', ('config/name="' + $id + '"')
if (!$config.Contains(('config/name="' + $id + '"')) -or $config -match '(?m)^config/use_custom_user_dir=true') { throw 'Could not isolate user data' }
[IO.File]::WriteAllText((Join-Path $fixture 'project.godot'), $config)
[IO.File]::WriteAllText((Join-Path $fixture 'Audit.tscn'), "[gd_scene format=3]`n[ext_resource type=`"Script`" path=`"res://Audit.cs`" id=`"1`"]`n[node name=`"Audit`" type=`"Node`"]`nscript = ExtResource(`"1`")`n")
$project = [IO.File]::ReadAllLines((Join-Path $root 'GameTycoon.csproj')) | Where-Object { $_ -notmatch 'steam_api64.dll' }
[IO.File]::WriteAllLines((Join-Path $fixture 'GameTycoon.csproj'), [string[]]$project)
Write-Output "Audit fixture $fixture"
$musicFixture = Join-Path $fixture '.music-test'
$musicScripts = Join-Path $musicFixture 'DLC/serene_music/scripts/lib'
$null = New-Item -ItemType Directory -Path $musicScripts
Copy-Item -LiteralPath (Join-Path $root 'DLC/serene_music/scripts/lib/serene_manager.gd') -Destination $musicScripts
Copy-Item -LiteralPath (Join-Path $root 'dev_tests/achievements/SereneSmoke.gd') -Destination $musicFixture
[IO.File]::WriteAllText((Join-Path $musicFixture 'project.godot'), "[application]`nconfig/name=`"$id`"`n")
$musicLog = Join-Path $fixture 'serene.log'
& $Godot --headless --path $musicFixture --quit-after 180 --script res://SereneSmoke.gd *> $musicLog
if ($LASTEXITCODE -or !(Select-String -LiteralPath $musicLog -SimpleMatch 'SERENE ACHIEVEMENT PASS' -Quiet) -or (Select-String -LiteralPath $musicLog -Pattern '^ERROR:|^SCRIPT ERROR:' -Quiet)) { throw "Music continuity failed in $musicLog" }
Write-Output 'SERENE ACHIEVEMENT PASS'
dotnet build (Join-Path $fixture 'GameTycoon.csproj') -p:NuGetAudit=false -v:q -clp:ErrorsOnly
if ($LASTEXITCODE) { throw 'Audit build failed' }
& $Godot --headless --path $fixture --import *> (Join-Path $fixture 'import.log')
if ($LASTEXITCODE) { throw 'Import failed' }
$log = Join-Path $fixture 'play.log'
& $Godot --headless --path $fixture --max-fps 60 --quit-after 1200 res://Audit.tscn *> $log
(Select-String -LiteralPath $log -Pattern '^AUDIT ').Line
if ($LASTEXITCODE -or !(Select-String -LiteralPath $log -SimpleMatch 'AUDIT PASS' -Quiet) -or (Select-String -LiteralPath $log -Pattern '^ERROR:|^SCRIPT ERROR:|\[MonthPhase\] Error' -Quiet)) { throw "Audit failed in $log" }
