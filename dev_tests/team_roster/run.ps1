param([string]$Godot = 'Godot_v4.7-stable_mono_win64_console.exe')
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
$id = 'team-roster-' + [guid]::NewGuid().ToString('N')
$fixture = Join-Path ([IO.Path]::GetTempPath()) $id
$null = New-Item -ItemType Directory -Path $fixture,(Join-Path $fixture 'SteamLibs')
foreach ($name in 'scripts','scenes','assets','minigames','achievement_icons','encyclopedia','locales','icon.svg','icon.svg.import') {
    Copy-Item -LiteralPath (Join-Path $root $name) -Destination $fixture -Recurse
}
Copy-Item -Path (Join-Path $root 'SteamLibs/Steamworks.NET*') -Destination (Join-Path $fixture 'SteamLibs')
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'TeamRosterSmoke.cs.txt') -Destination (Join-Path $fixture 'TeamRosterSmoke.cs')
$config = [IO.File]::ReadAllText((Join-Path $root 'project.godot')) -replace '(?m)^config/name="[^"]+"', ('config/name="' + $id + '"')
if (!$config.Contains(('config/name="' + $id + '"')) -or $config -match '(?m)^config/use_custom_user_dir=true') { throw 'Failed to isolate user data' }
[IO.File]::WriteAllText((Join-Path $fixture 'project.godot'), $config)
[IO.File]::WriteAllText((Join-Path $fixture 'TeamRosterSmoke.tscn'), "[gd_scene format=3]`n[ext_resource type=`"Script`" path=`"res://TeamRosterSmoke.cs`" id=`"1`"]`n[node name=`"TeamRosterSmoke`" type=`"Node`"]`nscript = ExtResource(`"1`")`n")
$project = [IO.File]::ReadAllLines((Join-Path $root 'GameTycoon.csproj')) | Where-Object { $_ -notmatch 'steam_api64.dll' }
[IO.File]::WriteAllLines((Join-Path $fixture 'GameTycoon.csproj'), [string[]]$project)
$dotnet = (Get-Command dotnet -ErrorAction SilentlyContinue).Source
if (!$dotnet) { $dotnet = Join-Path $env:ProgramFiles 'dotnet/dotnet.exe' }
Write-Output "Team roster fixture $fixture"
& $dotnet build (Join-Path $fixture 'GameTycoon.csproj') -p:NuGetAudit=false -v:q -clp:ErrorsOnly
if ($LASTEXITCODE) { throw "Build failed in $fixture" }
$engine = (Get-Command $Godot -CommandType Application).Source
& $engine --headless --path $fixture --import *> (Join-Path $fixture 'import.log')
if ($LASTEXITCODE) { throw "Import failed in $fixture" }
foreach ($lang in 'zh','en') {
    $log = Join-Path $fixture "roster-$lang.log"
    & $engine --headless --path $fixture --max-fps 120 --quit-after 1200 res://TeamRosterSmoke.tscn -- $lang *> $log
    $exit = $LASTEXITCODE
    (Select-String -LiteralPath $log -Pattern '^ROSTER ').Line
    if ($exit -or !(Select-String -LiteralPath $log -Pattern "^ROSTER PASS $lang$" -Quiet) -or (Select-String -LiteralPath $log -Pattern '^ERROR:|^SCRIPT ERROR:' -Quiet)) {
        throw "Roster regression failed in $log"
    }
}
